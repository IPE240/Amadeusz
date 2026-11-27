using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using LokalneAI.Core.Storage;
using LokalneAI.Gateway;

namespace LokalneAI.App;

/// <summary>
/// Ustawienia → „Gdzie liczyć”, „Udostępnianie tego komputera” i kolejka bramy. Brama (<see cref="GatewayServer"/>)
/// działa w tle; ten model tylko ją ustawia i pokazuje jej stan.
/// </summary>
public sealed class NetworkViewModel : ObservableObject
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly AppSettings _settings;
    private readonly StartupOptions _startup;
    private readonly Func<Task> _onTargetChanged;
    private readonly Action _save;
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer _tokenSave;
    private GatewayServer? _gateway;
    private string? _gpuDescription;
    private bool _computeElsewhere;
    private string _remoteAddress;
    private string _remoteDescription = "";
    private bool _remoteOk;
    private bool _isSearching;
    private string _searchText = "";
    private bool _shareOnLan;
    private string _portText;
    private int _maxContextForOthers;
    private string _gatewayText = "Brama startuje…";
    private string _firewallText = "";
    private string _queueText = "";
    private string _shareNotice = "";
    private string? _guestPassword;
    private System.Security.Cryptography.X509Certificates.X509Certificate2? _certificate;
    private bool _busy;
    private IReadOnlyList<string> _trialTargets = [];
    private string _slotsNotice = "";
    private string _ollamaUrl = LokalneAI.Core.Ollama.OllamaClient.DefaultUrl;
    private string _ollamaExposure = "";
    private bool _checkingOllama;
    private readonly Dictionary<string, ComputedRequest> _lastComputed = new(StringComparer.OrdinalIgnoreCase);

    public NetworkViewModel(AppSettings settings, StartupOptions startup, Func<Task> onTargetChanged, Action save)
    {
        _settings = settings;
        _startup = startup;
        _onTargetChanged = onTargetChanged;
        _save = save;

        // Kontrola bez klikania nie czyta prawdziwego hasła gości: --haslo albo losowe (nikt go nie zna, ale widać stan udostępniania).
        _guestPassword = startup.IsAutoTest
            ? startup.GuestPassword ?? (startup.Share ? Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)) : null)
            : RemoteGateways.ReadGuestPassword();
        _computeElsewhere = settings.ComputeOn is not null;
        _remoteAddress = settings.ComputeOn ?? "";
        _shareOnLan = settings.ShareOnLan;
        _portText = settings.GatewayPort.ToString(CultureInfo.InvariantCulture);
        _maxContextForOthers = settings.MaxContextForOthers;
        if (startup.ComputeOn is not null)
        {
            // --cel a,b,c: pierwszy to komputer główny, pozostałe — zapasowe (tylko w tym uruchomieniu kontroli).
            var targets = startup.ComputeOn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (targets.Length > 0)
            {
                _computeElsewhere = true;
                _remoteAddress = targets[0];
                _trialTargets = targets.Skip(1).ToList();
            }
        }

        if (startup.Share)
        {
            _shareOnLan = true;
        }

        FindCommand = new RelayCommand(FindAsync, () => !IsSearching);
        AddPeerCommand = new RelayCommand<PeerInfo>(peer =>
        {
            if (peer is not null)
            {
                Peers.Remove(peer);
                PeerChosen?.Invoke(this, peer);
            }
        });
        RejectCommand = new RelayCommand<QueueRow>(row => _gateway?.Queue.Reject(row.Id));
        FirewallCommand = new RelayCommand(SetupFirewallAsync, () => !_busy);
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => RefreshQueue();
        ResetTokensCommand = new RelayCommand(() => _gateway?.Tokens.Reset());
        RecheckOllamaCommand = new RelayCommand(RecheckOllamaAsync, () => !_checkingOllama);
        _tokenSave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _tokenSave.Tick += (_, _) => SaveTokens();
        RemoteGateways.Changed += (_, _) => _gateway?.RecheckTargets();
    }

    /// <summary>Plik liczników tokenów bramy (<c>%APPDATA%\LokalneAI\tokeny.json</c>) — sumy przetrwają zamknięcie okna.</summary>
    public static string TokensPath => Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "tokeny.json");

    public RelayCommand FindCommand { get; }

    /// <summary>„Dodaj” przy komputerze znalezionym w sieci: dopisuje go do listy „Gdzie liczyć” (<see cref="PeerChosen"/>).</summary>
    public RelayCommand<PeerInfo> AddPeerCommand { get; }

    /// <summary>Użytkownik wybrał komputer z wyników „Szukaj w sieci” — okno dopisuje go do listy komputerów.</summary>
    public event EventHandler<PeerInfo>? PeerChosen;

    public RelayCommand<QueueRow> RejectCommand { get; }

    public RelayCommand FirewallCommand { get; }

    /// <summary>Zeruje liczniki tokenów (Ustawienia → Kolejka → „Resetuj”).</summary>
    public RelayCommand ResetTokensCommand { get; }

    /// <summary>„Sprawdź ponownie” przy ostrzeżeniu o Ollamie widocznej w sieci (po usunięciu OLLAMA_HOST i ponownym uruchomieniu Ollamy).</summary>
    public RelayCommand RecheckOllamaCommand { get; }

    /// <summary>
    /// Ostrzeżenie: Ollama tego komputera jest dostępna w sieci z pominięciem Amadeusza (<see cref="OllamaExposure"/>) — bez hasła
    /// i szyfrowania; udostępnianie się wtedy nie włącza. Pusty = w porządku.
    /// </summary>
    public string OllamaExposureText
    {
        get => _ollamaExposure;
        private set
        {
            if (SetProperty(ref _ollamaExposure, value ?? ""))
            {
                OnPropertyChanged(nameof(HasOllamaExposure));
            }
        }
    }

    /// <summary>Jest ostrzeżenie o Ollamie widocznej w sieci.</summary>
    public bool HasOllamaExposure => _ollamaExposure.Length > 0;

    /// <summary>
    /// „Ostatnio liczył: PC-B — Code: tekla, 14:05 · ten komputer — Czat, 14:03”: gdzie policzono ostatnie zapytania z tego PC,
    /// osobno dla każdego programu (z nagłówka <c>X-LokalneAI-Liczyl</c> bramy, zdarzenie <see cref="GatewayServer.Computed"/>).
    /// Pusty = nic jeszcze nie policzono w tym uruchomieniu.
    /// </summary>
    public string LastComputedText
    {
        get
        {
            var recent = _lastComputed.Values.OrderByDescending(r => r.At).Take(4).ToList();
            return recent.Count == 0 ? "" : "Ostatnio liczył: " + string.Join(" · ", recent.Select(r =>
                ComputedWhere(r) + " — " + r.Program + ", " + r.At.ToLocalTime().ToString("HH:mm", Pl)));
        }
    }

    /// <summary>Gdzie policzono: „ten komputer”, „PC-B” albo „PC-B (10.0.0.5)”, gdy adres z listy nie jest nazwą komputera.</summary>
    internal static string ComputedWhere(ComputedRequest request)
    {
        if (request.ThisComputer)
        {
            return "ten komputer";
        }

        var address = request.Address ?? "";
        var port = ":" + GatewayOptions.DefaultPort.ToString(CultureInfo.InvariantCulture);
        if (address.EndsWith(port, StringComparison.Ordinal))
        {
            address = address[..^port.Length];
        }

        return address.Length == 0 || address.Equals(request.Computer, StringComparison.OrdinalIgnoreCase)
            ? request.Computer
            : request.Computer + " (" + address + ")";
    }

    /// <summary>Tokeny policzone na tym PC, według komputera, który pytał; ostatni wiersz to suma.</summary>
    public ObservableCollection<TokenRow> Tokens { get; } = [];

    /// <summary>„od 18.11.2026 14:05” — od kiedy liczą liczniki.</summary>
    public string TokensSince => _gateway is null ? "" : "od " + _gateway.Tokens.Since.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Pl);

    /// <summary>Jeszcze nic nie policzono.</summary>
    public bool HasNoTokens => Tokens.Count == 0;

    public ObservableCollection<PeerInfo> Peers { get; } = [];

    public ObservableCollection<QueueRow> Queue { get; } = [];

    /// <summary>Ostatnie zdarzenia bramy (kto policzył, kogo odrzucono), najnowsze na górze.</summary>
    public ObservableCollection<string> Activity { get; } = [];

    public IReadOnlyList<int> ContextChoices => AppSettings.ContextChoices;

    /// <summary>Adres bramy dla czatu i zakładki Code (null = brama nie działa, czat idzie prosto do Ollamy).</summary>
    public string? GatewayUrl { get; private set; }

    /// <summary>Liczy inny komputer (i jest ustawiony w bramie).</summary>
    public bool IsRemote => _gateway?.Options.IsRemote == true;

    /// <summary>Adres bramy komputera, który liczy (null = ten komputer).</summary>
    public string? RemoteUrl => IsRemote ? _gateway?.Options.RemoteUrl : null;

    /// <summary>Nazwa komputera, który liczy, do komunikatów.</summary>
    public string ComputerName => IsRemote ? _settings.ComputeOnName ?? _remoteAddress : Environment.MachineName;

    /// <summary>Karta komputera, który liczy (do statystyk „gdzie liczył”). Null = karta tego PC.</summary>
    public string? RemoteGpu { get; private set; }

    /// <summary>Największy kontekst, jaki przyjmuje od innych komputer, który liczy (null = ten komputer albo nie wiadomo).</summary>
    public int? RemoteMaxContext { get; private set; }

    /// <summary>To okno ma własną, działającą bramę (wie, kto liczy). False: brak bramy albo brama innego okna.</summary>
    public bool OwnsGateway => _gateway is not null;

    /// <summary>Port, na którym słucha brama tego okna; null = nie słucha.</summary>
    public int? GatewayPortInUse => _gateway?.Port;

    public string RemoteDescription
    {
        get => _remoteDescription;
        private set => SetProperty(ref _remoteDescription, value);
    }

    public bool RemoteOk
    {
        get => _remoteOk;
        private set => SetProperty(ref _remoteOk, value);
    }

    public bool IsSearching
    {
        get => _isSearching;
        private set
        {
            if (SetProperty(ref _isSearching, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        private set => SetProperty(ref _searchText, value);
    }

    /// <summary>
    /// „Pozwalaj na przeliczanie zapytań z innych komputerów”. Włączenie wymaga hasła gości i sieci lokalnej; program zapisuje
    /// wtedy adresy tego komputera — po ich zmianie udostępnianie samo się wyłącza.
    /// </summary>
    public bool ShareOnLan
    {
        get => _shareOnLan;
        set
        {
            if (value == _shareOnLan)
            {
                return;
            }

            if (value && !_startup.IsAutoTest)
            {
                var problem = string.IsNullOrEmpty(_guestPassword)
                    ? "Najpierw ustaw hasło dla gości (pole niżej) — bez niego brama nie wpuszcza innych komputerów."
                    : null;
                var networks = LanAccess.SharingNetworks();
                if (problem is null && networks.Count == 0)
                {
                    problem = "Ten komputer nie jest teraz w sieci lokalnej (brak prywatnego adresu IPv4 na zwykłej karcie). "
                        + "Przez VPN i poza siecią lokalną Amadeusz nie udostępnia.";
                }

                if (problem is not null)
                {
                    ShareNotice = problem;
                    // Pole wyboru wraca do „wyłączone” (po zakończeniu bieżącej zmiany wiązania).
                    Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(ShareOnLan)));
                    return;
                }

                _settings.ShareOnLanAddresses = LanAccess.Addresses(networks);
            }

            _shareOnLan = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShareSummary));
            ShareNotice = "";
            _settings.ShareOnLan = value;
            _save();
            _ = ApplySharingAsync();
        }
    }

    /// <summary>Ostrzeżenie przy udostępnianiu (brak hasła, wyłączone po zmianie adresu); pusty = nic.</summary>
    public string ShareNotice
    {
        get => _shareNotice;
        private set => SetProperty(ref _shareNotice, value);
    }

    /// <summary>Jest hasło, na które ten komputer wpuszcza gości.</summary>
    public bool HasGuestPassword => !string.IsNullOrEmpty(_guestPassword);

    /// <summary>Stan hasła gości do okna.</summary>
    public string GuestPasswordState => HasGuestPassword && _startup.IsAutoTest
        ? "✓ ustawione na czas kontroli (" + (_startup.GuestPassword is null ? "losowe" : "--haslo") + ", tylko w pamięci, bez Menedżera poświadczeń)."
        : HasGuestPassword
        ? "✓ ustawione (w Menedżerze poświadczeń Windows). Goście wpisują je u siebie: Ustawienia → Menedżer poświadczeń → typ „Amadeusz”, adres = " + Environment.MachineName + "."
        : "✗ brak — bez hasła brama nie wpuszcza innych komputerów. Co najmniej 8 znaków i inne niż hasło do Windows i pulpitu zdalnego — "
            + "to hasło dostają koledzy. Najprościej: „Wylosuj hasło”.";

    /// <summary>
    /// „Wylosuj hasło”: mocne, czytelne hasło gościa (20 znaków bez łatwych do pomylenia, w grupach po 4 —
    /// <see cref="GuestPasswordGenerator"/>). Okno wpisuje je w pole i pokazuje raz do skopiowania; zapis — „Zapisz hasło”.
    /// </summary>
    public static string GenerateGuestPassword() => GuestPasswordGenerator.Generate();

    /// <summary>Odcisk certyfikatu tej bramy (do porównania u gości przy pierwszym połączeniu); pusty, gdy jeszcze nie udostępniała.</summary>
    public string CertificateText
    {
        get
        {
            var fingerprint = _gateway?.CertificateFingerprint ?? (_certificate is null ? null : GatewayCertificate.Fingerprint(_certificate));
            return fingerprint is null ? "" : "Odcisk certyfikatu tego komputera (goście porównują go z oknem potwierdzenia, zanim zaczną tu liczyć): "
                + GatewayCertificate.Describe(fingerprint);
        }
    }

    /// <summary>Zdarzenie: udostępnianie wyłączyło się samo (zmiana adresu sieciowego). Argument: opis do pokazania.</summary>
    public event EventHandler<string>? SharingStopped;

    /// <summary>Zapisuje hasło gości z pola w Ustawieniach (puste = usuń; wtedy też wyłącza udostępnianie). Zwraca błąd albo null.</summary>
    public async Task<string?> SaveGuestPasswordAsync(string password)
    {
        password ??= "";
        if (password.Length is > 0 and < 8)
        {
            return "Hasło gości musi mieć co najmniej 8 znaków.";
        }

        if (!_startup.IsAutoTest && RemoteGateways.SaveGuestPassword(password) is { } error)
        {
            return error;
        }

        _guestPassword = password.Length == 0 ? null : password;
        OnPropertyChanged(nameof(HasGuestPassword));
        OnPropertyChanged(nameof(GuestPasswordState));
        if (_guestPassword is null && _shareOnLan)
        {
            _shareOnLan = false;
            _settings.ShareOnLan = false;
            _save();
            OnPropertyChanged(nameof(ShareOnLan));
        }

        ShareNotice = "";
        await ApplySharingAsync();
        return null;
    }

    public string PortText
    {
        get => _portText;
        set
        {
            if (SetProperty(ref _portText, value) && int.TryParse(value, out var port) && port is >= 1024 and <= 65535 && port != _settings.GatewayPort)
            {
                _settings.GatewayPort = port;
                _ = ApplySharingAsync();
            }
        }
    }

    public int MaxContextForOthers
    {
        get => _maxContextForOthers;
        set
        {
            if (SetProperty(ref _maxContextForOthers, value))
            {
                _settings.MaxContextForOthers = value;
                OnPropertyChanged(nameof(ThisComputerModelText));
                _ = ApplySharingAsync();
                ModelSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Pierwsza pozycja listy „Model domyślny”: komputer nie ma własnego, dobiera z listy umiejętności pytającego.</summary>
    public const string NoPreferredModel = "z listy umiejętności";

    /// <summary>Lista „Model domyślny” w Udostępnianiu: <see cref="NoPreferredModel"/> i modele Ollamy tego komputera.</summary>
    public ObservableCollection<string> PreferredModelChoices { get; } = [NoPreferredModel];

    /// <summary>Modele Ollamy tego komputera z polami „wolno liczyć innym”.</summary>
    public ObservableCollection<AllowedModelRow> AllowedModels { get; } = [];

    /// <summary>
    /// Model domyślny tego komputera: nim brama liczy zapytania z modelem „domyślny” (własne i gości), zawsze z kontekstem
    /// <see cref="MaxContextForOthers"/> — jeden model i jeden rozmiar, żeby Ollama niczego nie przeładowywała.
    /// </summary>
    public string PreferredModelChoice
    {
        get => _settings.PreferredModel is { Length: > 0 } model
            ? PreferredModelChoices.FirstOrDefault(c => string.Equals(c, model, StringComparison.OrdinalIgnoreCase)) ?? model
            : NoPreferredModel;
        set
        {
            var model = string.IsNullOrWhiteSpace(value) || value == NoPreferredModel ? null : value.Trim();
            if (string.Equals(model, _settings.PreferredModel, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _settings.PreferredModel = model;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThisComputerModelText));
            _save();
            _ = ApplySharingAsync();
            ModelSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Zmienił się model domyślny albo kontekst tego komputera (okno odświeża opis w liście komputerów i pozycję „domyślny”).</summary>
    public event EventHandler? ModelSettingsChanged;

    /// <summary>„model domyślny qwen3.5:9b · kontekst 16384 · gniazda 1” — do wiersza „Ten komputer”.</summary>
    public string ThisComputerModelText
        => "model domyślny: " + (_settings.PreferredModel is { Length: > 0 } model ? ModelItem.ShortName(model) : NoPreferredModel)
            + " · kontekst " + _maxContextForOthers.ToString(CultureInfo.InvariantCulture)
            + (EffectiveSlots > 1 ? " · gniazda " + EffectiveSlots.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>Modele Ollamy tego komputera (po sprawdzeniu Ollamy): do listy modelu domyślnego i pól „wolno liczyć innym”.</summary>
    public void SetLocalModels(IEnumerable<string> names)
    {
        var models = names.Where(n => !string.IsNullOrWhiteSpace(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        PreferredModelChoices.Clear();
        PreferredModelChoices.Add(NoPreferredModel);
        foreach (var model in models)
        {
            PreferredModelChoices.Add(model);
        }

        if (_settings.PreferredModel is { Length: > 0 } preferred && !models.Contains(preferred, StringComparer.OrdinalIgnoreCase))
        {
            PreferredModelChoices.Add(preferred); // ustawiony, ale już nie ma go w Ollamie — widać, co poprawić
        }

        AllowedModels.Clear();
        var all = _settings.AllowedModels.Count == 0;
        foreach (var model in models)
        {
            AllowedModels.Add(new AllowedModelRow(this, model, all || _settings.AllowedModels.Contains(model, StringComparer.OrdinalIgnoreCase)));
        }

        OnPropertyChanged(nameof(PreferredModelChoice));
        OnPropertyChanged(nameof(AllowedSummary));
    }

    /// <summary>„wszystkie” albo „3 z 11”.</summary>
    public string AllowedSummary => _settings.AllowedModels.Count == 0 ? "wszystkie modele tego komputera"
        : $"{AllowedModels.Count(r => r.IsAllowed)} z {AllowedModels.Count}";

    /// <summary>Zaznaczenia „wolno liczyć innym” → ustawienia. Wszystkie zaznaczone = pusta lista (także przyszłe modele).</summary>
    internal void CommitAllowedModels()
    {
        var allowed = AllowedModels.Where(r => r.IsAllowed).Select(r => r.Name).ToList();
        _settings.AllowedModels = allowed.Count == AllowedModels.Count ? [] : allowed;
        OnPropertyChanged(nameof(AllowedSummary));
        _save();
        _ = ApplySharingAsync();
    }

    /// <summary>Wybór liczby gniazd: „auto” (po pamięci karty) albo 1–4.</summary>
    public IReadOnlyList<string> SlotChoices { get; } = ["auto", "1", "2", "3", "4"];

    /// <summary>
    /// Gniazda Ollamy tego komputera: ile zapytań liczy naraz. Zmiana zapisuje zmienną <c>OLLAMA_NUM_PARALLEL</c> użytkownika Windows;
    /// Ollama czyta ją przy starcie, więc trzeba ją uruchomić ponownie.
    /// </summary>
    public string SlotsChoice
    {
        get => _settings.GatewaySlots == 0 ? "auto" : _settings.GatewaySlots.ToString(CultureInfo.InvariantCulture);
        set
        {
            var slots = int.TryParse(value, out var number) ? Math.Clamp(number, 1, 4) : 0;
            if (slots == _settings.GatewaySlots)
            {
                return;
            }

            _settings.GatewaySlots = slots;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThisComputerModelText));
            _save();
            _ = ApplySlotsAsync();
            ModelSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Co program zrobił z gniazdami Ollamy i czy trzeba ją uruchomić ponownie.</summary>
    public string SlotsNotice
    {
        get => _slotsNotice;
        private set => SetProperty(ref _slotsNotice, value);
    }

    /// <summary>
    /// Uzgadnia gniazda bramy z Ollamą: gdy zmienna <c>OLLAMA_NUM_PARALLEL</c> użytkownika mówi co innego niż ustawienie, zapisuje ją
    /// (tylko konto użytkownika, bez administratora). Jednego gniazda bez ustawionej zmiennej nie rusza — to wartość domyślna Ollamy.
    /// </summary>
    private async Task ApplySlotsAsync()
    {
        var slots = EffectiveSlots;
        if (!_startup.IsAutoTest)
        {
            const string Variable = "OLLAMA_NUM_PARALLEL";
            var wanted = slots.ToString(CultureInfo.InvariantCulture);
            var source = _settings.GatewaySlots == 0 ? "dobrane do pamięci karty" : "z ustawienia";
            try
            {
                var current = await Task.Run(() => Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.User));
                if ((current is null && slots == 1) || current == wanted)
                {
                    SlotsNotice = $"Gniazda: {wanted} ({source}).";
                }
                else
                {
                    await Task.Run(() => Environment.SetEnvironmentVariable(Variable, wanted, EnvironmentVariableTarget.User));
                    SlotsNotice = $"Gniazda: {wanted} ({source}). Zapisałem {Variable}={wanted} dla Twojego konta Windows (było: {current ?? "brak"}). "
                        + "Ollama czyta to przy starcie: zamknij ją (ikona lamy w zasobniku → Quit Ollama) i uruchom ponownie.";
                    AddActivity(SlotsNotice);
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or ArgumentException)
            {
                SlotsNotice = $"Nie zapisałem {Variable}: {e.Message}";
            }
        }

        await ApplySharingAsync();
    }

    /// <summary>Stan bramy: port, podsieć, nazwa tego komputera.</summary>
    public string GatewayText
    {
        get => _gatewayText;
        private set => SetProperty(ref _gatewayText, value);
    }

    public string FirewallText
    {
        get => _firewallText;
        private set => SetProperty(ref _firewallText, value);
    }

    /// <summary>Kolejka pusta (napis „Nic nie czeka”).</summary>
    public bool IsQueueEmpty => Queue.Count == 0;

    /// <summary>Do nagłówka okna: „Liczy: ten komputer” albo „Liczy: PC-ODS12”.</summary>
    public string ComputeWhereText => IsRemote ? "Liczy: " + ComputerName : "Liczy: ten komputer";

    /// <summary>Do paska stanu: „Kolejka: liczy 1, czeka 2 · Udostępniam w sieci”.</summary>
    public string QueueText
    {
        get => _queueText;
        private set => SetProperty(ref _queueText, value);
    }

    /// <summary>Nagłówek zwiniętej sekcji „Kolejka” w Ustawieniach.</summary>
    public string QueueSummary => _gateway is null ? "brak bramy"
        : $"liczy {Queue.Count(r => r.State != QueueState.Waiting)}, czeka {Queue.Count(r => r.State == QueueState.Waiting)}";

    /// <summary>Nagłówek zwiniętej sekcji „Udostępnianie” w Ustawieniach.</summary>
    public string ShareSummary => _gateway?.IsListeningOnLan == true ? $"włączone, port {_gateway.LanPort}, z hasłem"
        : ShareOnLan ? "włączone, brama nie słucha w sieci (szczegóły po rozwinięciu)"
        : "wyłączone";

    /// <summary>Uruchamia bramę. Gdy port jest zajęty przez inne okno LokalneAI na tym PC, czat używa jego bramy.</summary>
    public async Task StartAsync(string ollamaUrl, string? gpuDescription)
    {
        _gpuDescription = gpuDescription;
        _ollamaUrl = ollamaUrl;
        CheckAddressesAtStart();
        var options = BuildOptions(ollamaUrl);
        var gateway = new GatewayServer(options);
        try
        {
            await gateway.StartAsync();
        }
        catch (GatewayException e)
        {
            await gateway.DisposeAsync();
            var shared = "http://127.0.0.1:" + options.Port.ToString(CultureInfo.InvariantCulture);
            var probe = await GatewayServer.ProbeAsync(shared, TimeSpan.FromSeconds(2));
            if (probe.Info?.Computer == Environment.MachineName)
            {
                GatewayUrl = shared;
                GatewayText = "Brama działa w innym oknie LokalneAI na tym komputerze — kolejkę i udostępnianie ustawia tamto okno.";
            }
            else
            {
                GatewayUrl = null;
                GatewayText = e.Message + " Czat liczy bezpośrednio w Ollamie, bez kolejki.";
            }

            Notify();
            return;
        }

        _gateway = gateway;
        GatewayUrl = gateway.LocalUrl;
        gateway.Queue.Changed += (_, _) => Application.Current?.Dispatcher.InvokeAsync(RefreshQueue);
        LoadTokens(gateway.Tokens);
        gateway.Tokens.Changed += (_, _) => Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            RefreshTokens();
            _tokenSave.Stop();
            _tokenSave.Start();
        });
        RefreshTokens();
        gateway.Activity += (_, text) => Application.Current?.Dispatcher.InvokeAsync(() => AddActivity(text));
        gateway.SharingStopped += (_, reason) => Application.Current?.Dispatcher.InvokeAsync(() => OnSharingStopped(reason));
        gateway.Computed += (_, computed) => Application.Current?.Dispatcher.InvokeAsync(() => OnComputed(computed));
        if (options.IsRemote && await CheckRemoteAsync(options.RemoteUrl!, interactive: false) is { } remote)
        {
            // Nazwa z odpowiedzi tamtego komputera (adres w ustawieniach bywa samym IP).
            _settings.ComputeOnName = remote.Computer;
            await gateway.ApplyAsync(gateway.Options with { RemoteName = remote.Computer });
        }

        DescribeGateway();
        Notify();
        _ = UpdateFirewallTextAsync();
        _ = ApplySlotsAsync();
        _ = CheckOllamaExposureAsync();
    }

    /// <summary>Zmiana adresu Ollamy na tym PC (pole w Ustawieniach).</summary>
    public Task SetOllamaUrlAsync(string url)
    {
        _ollamaUrl = url;
        return _gateway is null ? Task.CompletedTask : _gateway.ApplyAsync(_gateway.Options with { OllamaUrl = url });
    }

    /// <summary>Zapytanie z tego PC policzone: zapamiętuje, kto liczył, osobno dla każdego programu.</summary>
    private void OnComputed(ComputedRequest computed)
    {
        _lastComputed[computed.Program] = computed;
        if (_lastComputed.Count > 20)
        {
            foreach (var old in _lastComputed.Values.OrderByDescending(r => r.At).Skip(20).ToList())
            {
                _lastComputed.Remove(old.Program);
            }
        }

        OnPropertyChanged(nameof(LastComputedText));
    }

    /// <summary>
    /// Czy Ollama tego komputera jest widoczna w sieci z pominięciem Amadeusza (<see cref="OllamaExposure.CheckAsync(string?, CancellationToken)"/>):
    /// przy starcie i po „Sprawdź ponownie”. Wynik trafia do ostrzeżenia w Udostępnianiu, do zdarzeń i na pasek stanu.
    /// </summary>
    private async Task CheckOllamaExposureAsync()
    {
        _checkingOllama = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            UpdateOllamaExposure(await OllamaExposure.CheckAsync(_ollamaUrl));
        }
        finally
        {
            _checkingOllama = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void UpdateOllamaExposure(string? problem)
    {
        if (problem is not null && problem != _ollamaExposure)
        {
            AddActivity(problem);
        }

        OllamaExposureText = problem ?? "";
        Notify();
    }

    /// <summary>
    /// „Sprawdź ponownie”: po usunięciu <c>OLLAMA_HOST</c> i ponownym uruchomieniu Ollamy sprawdza jeszcze raz, a gdy jest w porządku,
    /// a udostępnianie jest włączone i brama go nie otworzyła — uruchamia bramę od nowa (sama sprawdza Ollamę przed udostępnianiem).
    /// </summary>
    private async Task RecheckOllamaAsync()
    {
        await CheckOllamaExposureAsync();
        if (HasOllamaExposure || _gateway is null || !_shareOnLan || _gateway.IsListeningOnLan)
        {
            return;
        }

        try
        {
            await _gateway.StopAsync();
            await _gateway.StartAsync();
        }
        catch (GatewayException e)
        {
            AddActivity(e.Message);
        }

        if (_gateway.OllamaExposureProblem is { } problem)
        {
            UpdateOllamaExposure(problem);
        }

        DescribeGateway();
        Notify();
        if (_gateway.IsRunning && _gateway.LocalUrl != GatewayUrl)
        {
            GatewayUrl = _gateway.LocalUrl;
            await _onTargetChanged();
        }
    }

    public async Task StopAsync()
    {
        _clock.Stop();
        if (_gateway is not null)
        {
            SaveTokens();
            await _gateway.DisposeAsync();
            _gateway = null;
        }
    }

    /// <summary>
    /// Udostępnianie zapisane jako włączone, a adresy sieci lokalnej są inne niż przy włączaniu (albo nieznane, np. po
    /// aktualizacji z wersji bez tej kontroli) — wyłącza je; trzeba je świadomie włączyć ponownie.
    /// </summary>
    private void CheckAddressesAtStart()
    {
        if (!_shareOnLan || _startup.IsAutoTest)
        {
            return;
        }

        var now = LanAccess.Addresses(LanAccess.SharingNetworks());
        var saved = _settings.ShareOnLanAddresses ?? [];
        if (string.IsNullOrEmpty(_guestPassword) || saved.Count == 0 || !saved.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(now))
        {
            var reason = string.IsNullOrEmpty(_guestPassword)
                ? "Udostępnianie wyłączone: brama wpuszcza teraz innych tylko z hasłem gościa i szyfrowaniem. Ustaw hasło dla gości i włącz udostępnianie ponownie."
                : $"Udostępnianie wyłączone: adres sieciowy tego komputera jest inny niż przy włączaniu ({(saved.Count == 0 ? "nieznany" : string.Join(", ", saved))} → "
                    + $"{(now.Count == 0 ? "brak sieci lokalnej" : string.Join(", ", now))}). Włącz je ponownie świadomie.";
            _shareOnLan = false;
            _settings.ShareOnLan = false;
            _save();
            ShareNotice = reason;
            AddActivity(reason);
            Application.Current?.Dispatcher.BeginInvoke(() => SharingStopped?.Invoke(this, reason));
        }
    }

    /// <summary>Brama sama wyłączyła udostępnianie po zmianie adresu: zapisuje to w ustawieniach i pokazuje powód.</summary>
    private void OnSharingStopped(string reason)
    {
        _shareOnLan = false;
        _settings.ShareOnLan = false;
        _save();
        OnPropertyChanged(nameof(ShareOnLan));
        ShareNotice = reason;
        DescribeGateway();
        Notify();
        SharingStopped?.Invoke(this, reason);
    }

    /// <summary>Certyfikat do szyfrowania (z magazynu użytkownika Windows, tworzony przy pierwszym udostępnianiu); kontrola — tymczasowy.</summary>
    private System.Security.Cryptography.X509Certificates.X509Certificate2? SharingCertificate()
    {
        if (_startup.IsAutoTest || (!_shareOnLan && _certificate is null))
        {
            return _certificate;
        }

        try
        {
            _certificate ??= GatewayCertificate.LoadOrCreate(Environment.MachineName);
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AddActivity("Nie odczytałem certyfikatu bramy z magazynu Windows (" + e.Message + ") — do końca uruchomienia szyfruję certyfikatem tymczasowym; goście zobaczą jego zmianę.");
        }

        return _certificate;
    }

    private GatewayOptions BuildOptions(string ollamaUrl)
    {
        var remote = _computeElsewhere ? TryNormalize(_remoteAddress) : null;
        return new GatewayOptions
        {
            GuestPassword = _guestPassword,
            Certificate = SharingCertificate(),
            Trust = RemoteGateways.Trust,
            // Kontrola bez klikania nie zajmuje portu użytkownika: dowolny wolny port, chyba że podano --port.
            Port = _startup.IsAutoTest ? _startup.Port ?? 0 : _settings.GatewayPort,
            DiscoveryPort = _startup.IsAutoTest ? 0 : GatewayOptions.DefaultDiscoveryPort,
            OllamaUrl = ollamaUrl,
            RemoteUrl = remote,
            RemoteName = remote is null ? null : _settings.ComputeOnName,
            ShareOnLan = _shareOnLan,
            MaxContextForOthers = _maxContextForOthers,
            PreferredModel = _settings.PreferredModel,
            AllowedModels = _settings.AllowedModels.ToList(),
            Targets = SpareTargets(),
            UseThisComputer = UseThisComputer,
            Parallel = EffectiveSlots,
            GpuDescription = _gpuDescription,
            ReadTemperature = LokalneAI.Core.Hardware.GpuTemperature.Read,
            Version = typeof(NetworkViewModel).Assembly.GetName().Version?.ToString(3) ?? "?",
            LoopbackCountsAsLan = _startup.IsAutoTest && _startup.Share,
        };
    }

    /// <summary>
    /// Ustawia komputer główny z listy „Gdzie liczyć” (<paramref name="address"/>: nazwa albo IP; null = ten komputer). Inny komputer
    /// najpierw sprawdza (szyfrowanie, hasło gościa — z pytaniem o nie) i dopiero potem przełącza bramę. Zwraca, czy się udało;
    /// powód niepowodzenia jest w <see cref="RemoteDescription"/>.
    /// </summary>
    public async Task<bool> SetMainAsync(string? address)
    {
        if (_busy)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            _computeElsewhere = false;
            RemoteOk = true;
            RemoteDescription = "";
            await ApplyTargetAsync(null, null);
            return true;
        }

        string url;
        try
        {
            url = GatewayServer.NormalizeUrl(address);
        }
        catch (ArgumentException e)
        {
            RemoteOk = false;
            RemoteDescription = e.Message;
            return false;
        }

        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            RemoteDescription = "Sprawdzam " + new Uri(url).Authority + "…";
            var info = await CheckRemoteAsync(url, interactive: true);
            if (info is null)
            {
                return false;
            }

            _computeElsewhere = true;
            _remoteAddress = address.Trim();
            await ApplyTargetAsync(url, info.Computer);
            return true;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Lista komputerów albo zaznaczenia się zmieniły: brama dostaje nowe komputery zapasowe.</summary>
    public async Task ApplyMachinesAsync()
    {
        if (_gateway is not null)
        {
            await _gateway.ApplyAsync(_gateway.Options with { Targets = SpareTargets(), UseThisComputer = UseThisComputer });
        }
    }

    /// <summary>
    /// Inne zaznaczone komputery z listy (bez głównego — bramie to nie przeszkadza), tylko potwierdzone (odcisk certyfikatu porównany
    /// przez użytkownika — <see cref="LokalneAI.Core.AgentMachineSetting.ConfirmedFingerprint"/>). Kontrola bez klikania nie sięga do
    /// komputerów z ustawień użytkownika: bierze tylko dalsze adresy z <c>--cel a,b</c>.
    /// </summary>
    private IReadOnlyList<ComputeTarget> SpareTargets()
    {
        var addresses = _startup.IsAutoTest
            ? _trialTargets.Select(a => (Address: a, Name: (string?)null))
            : _settings.AgentMachines.Where(m => m.Enabled && m.IsConfirmed).Select(m => (m.Address, m.Name));
        var list = new List<ComputeTarget>();
        foreach (var (address, name) in addresses)
        {
            if (TryNormalize(address) is { } url)
            {
                list.Add(new ComputeTarget(url, name));
            }
        }

        return list;
    }

    /// <summary>Nazwy (albo adresy) zapasowych komputerów, na których brama może liczyć zamiast zajętego głównego — do opisu w „Obsłudze CDE”.</summary>
    public IReadOnlyList<string> SpareComputerNames => SpareTargets().Select(t => t.Name is { Length: > 0 } name ? name : t.Url).ToList();

    /// <summary>Ten komputer liczy zamiast zajętego głównego (w kontroli bez klikania — nie, żeby wynik zależał tylko od <c>--cel</c>).</summary>
    private bool UseThisComputer => !_startup.IsAutoTest && _settings.AgentsUseThisComputer;

    /// <summary>Gniazda bramy: z ustawień albo dobrane do pamięci karty; w kontroli zawsze 1.</summary>
    private int EffectiveSlots => _startup.IsAutoTest ? 1
        : _settings.GatewaySlots > 0 ? _settings.GatewaySlots
        : AppSettings.SlotsFor(LokalneAI.Core.ModelChooser.ParseGpuGb(_gpuDescription));

    /// <summary>
    /// Sprawdza bramę innego komputera: szyfrowanie z przypiętym certyfikatem i hasło gościa. Z <paramref name="interactive"/>
    /// (kliknięcie „główny”) przy pierwszym kontakcie i przy zmienionym certyfikacie pokazuje pełny odcisk do porównania
    /// (<see cref="AgentMachinesViewModel.ConfirmMachineAsync"/>, domyślnie „Nie”) i pyta o brakujące albo złe hasło (zapis
    /// w Menedżerze poświadczeń). Bez potwierdzenia nic — ani hasło, ani zapytanie — nie idzie do tamtego komputera.
    /// </summary>
    private async Task<PeerInfo?> CheckRemoteAsync(string url, bool interactive)
    {
        interactive &= !_startup.IsAutoTest;
        var uri = new Uri(url);
        var probe = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), RemoteGateways.Trust, checkPassword: true);
        var owner = Application.Current?.MainWindow;
        if (interactive && (probe.CertificateChanged || probe.Unconfirmed))
        {
            var (fingerprint, error) = await AgentMachinesViewModel.ConfirmMachineAsync(url);
            if (fingerprint is null)
            {
                RemoteOk = false;
                RemoteDescription = "✗ " + (error ?? $"Odcisk certyfikatu {uri.Authority} nie został potwierdzony — komputer główny się nie zmienia.");
                return null;
            }

            probe = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), RemoteGateways.Trust, checkPassword: true);
        }

        if (probe.Info is { } peer)
        {
            RemoteGateways.Remember(uri.Host, peer.Computer);
        }

        if (interactive && probe.PasswordRejected && probe.Info is { } asking)
        {
            var label = (RemoteGateways.HasPassword(uri) ? $"{asking.Computer} nie przyjął zapisanego hasła gościa. " : $"{asking.Computer} wpuszcza inne komputery tylko z hasłem gościa. ")
                + $"Wpisz hasło ustawione na {asking.Computer} (Ustawienia → Udostępnianie). Zapiszę je w Menedżerze poświadczeń Windows (typ „Amadeusz”).";
            if (TextPrompt.AskPassword(owner, "Hasło gościa — " + asking.Computer, label) is { } password)
            {
                var error = RemoteGateways.SavePassword(uri, password);
                if (error is not null)
                {
                    RemoteOk = false;
                    RemoteDescription = "✗ " + error;
                    return null;
                }

                probe = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), RemoteGateways.Trust, checkPassword: true);
            }
        }

        if (probe.Info is null || probe.PasswordRejected)
        {
            RemoteOk = false;
            RemoteDescription = "✗ " + probe.Error
                + (probe.PasswordRejected && probe.Error?.Contains("Menedżer", StringComparison.Ordinal) != true
                    ? " Hasło: Ustawienia → Menedżer poświadczeń, typ „Amadeusz”, adres " + uri.Host + "."
                    : "");
            return null;
        }

        if (probe.Info.Computer == Environment.MachineName && !_startup.IsAutoTest)
        {
            RemoteOk = false;
            RemoteDescription = "✗ To ten komputer — jest już w pierwszym wierszu listy.";
            return null;
        }

        if (!probe.Info.Sharing)
        {
            RemoteOk = false;
            RemoteDescription = $"✗ {probe.Info.Computer} ma LokalneAI, ale nie udostępnia modelu innym (przełącznik w jego Ustawieniach).";
            return null;
        }

        RemoteOk = true;
        RemoteGpu = probe.Info.Gpu;
        RemoteMaxContext = probe.Info.MaxContext > 0 ? probe.Info.MaxContext : null;
        RemoteDescription = "✓ główny: " + AgentMachinesViewModel.Describe(probe.Info) + " · połączenie szyfrowane"
            + (probe.FirstContact && probe.Fingerprint is { Length: >= 16 } first
                ? " · pierwsze połączenie (kontrola bez klikania) — odcisk " + GatewayCertificate.Describe(first[..16]) + "… tylko w pamięci"
                : " · odcisk certyfikatu potwierdzony");
        return probe.Info;
    }

    private async Task ApplyTargetAsync(string? url, string? name)
    {
        _settings.ComputeOn = url;
        _settings.ComputeOnName = name;
        if (url is not null)
        {
            _settings.RemoteAddress = _remoteAddress.Trim();
        }
        else
        {
            RemoteGpu = null;
            RemoteMaxContext = null;
        }

        if (_gateway is not null)
        {
            await _gateway.ApplyAsync(_gateway.Options with { RemoteUrl = url, RemoteName = name, Targets = SpareTargets(), UseThisComputer = UseThisComputer });
        }

        Notify();
        await _onTargetChanged();
    }

    private async Task FindAsync()
    {
        IsSearching = true;
        SearchText = "Szukam w sieci…";
        Peers.Clear();
        try
        {
            var found = await PeerDiscovery.FindAsync(TimeSpan.FromSeconds(1.5));
            foreach (var peer in found.Where(p => p.Computer != Environment.MachineName))
            {
                Peers.Add(peer);
            }

            SearchText = Peers.Count == 0
                ? "Nie znalazłem komputerów, które udostępniają model w tej podsieci. Adres możesz też wpisać ręcznie."
                : $"Znalezione: {Peers.Count}. „Dodaj” dopisuje komputer do listy odznaczony — nazwę i kartę podaje on sam; liczyć zacznie po zaznaczeniu „licz” i porównaniu odcisku certyfikatu.";
        }
        catch (System.Net.Sockets.SocketException e)
        {
            SearchText = "Wyszukiwanie nie zadziałało: " + e.Message;
        }
        finally
        {
            IsSearching = false;
        }
    }

    private async Task ApplySharingAsync()
    {
        if (_gateway is null)
        {
            return;
        }

        try
        {
            await _gateway.ApplyAsync(_gateway.Options with
            {
                ShareOnLan = _shareOnLan,
                GuestPassword = _guestPassword,
                Certificate = SharingCertificate(),
                Port = _startup.IsAutoTest ? _gateway.Options.Port : _settings.GatewayPort,
                MaxContextForOthers = _maxContextForOthers,
                PreferredModel = _settings.PreferredModel,
                AllowedModels = _settings.AllowedModels.ToList(),
                Parallel = EffectiveSlots,
            });
        }
        catch (GatewayException e)
        {
            AddActivity(e.Message);
        }

        if (_gateway.OllamaExposureProblem is { } exposed)
        {
            UpdateOllamaExposure(exposed); // brama nie udostępnia, dopóki Ollama jest widoczna w sieci
        }

        DescribeGateway();
        Notify();
        _ = UpdateFirewallTextAsync();
        if (_gateway.IsRunning && _gateway.LocalUrl != GatewayUrl)
        {
            // Nowy port: czat i zakładka Code muszą łączyć się pod nowy adres.
            GatewayUrl = _gateway.LocalUrl;
            await _onTargetChanged();
        }
    }

    private async Task UpdateFirewallTextAsync()
    {
        if (!_startup.IsAutoTest)
        {
            FirewallText = await FirewallSetup.DescribeAsync(_settings.GatewayPort, GatewayOptions.DefaultDiscoveryPort);
        }
    }

    private async Task SetupFirewallAsync()
    {
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            FirewallText = "Czekam na zgodę administratora…";
            var error = await FirewallSetup.SetupAsync(_settings.GatewayPort, GatewayOptions.DefaultDiscoveryPort);
            FirewallText = (error is null ? "" : error + " ") + await FirewallSetup.DescribeAsync(_settings.GatewayPort, GatewayOptions.DefaultDiscoveryPort);
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void DescribeGateway()
    {
        if (_gateway is null)
        {
            return;
        }

        var subnet = LanAccess.Describe(_gateway.Networks);
        GatewayText = _gateway.IsListeningOnLan && _gateway.Options.LoopbackCountsAsLan
            ? $"Próba udostępniania (kontrola bez klikania): „inne komputery” tylko z tego PC przez {_gateway.LanUrl} (HTTPS, z hasłem gościa); w sieci nic nie jest otwarte."
            : _gateway.IsListeningOnLan
            ? $"Udostępniam (szyfrowane, z hasłem gościa): inne komputery z podsieci {subnet} mogą liczyć na tym PC. Adres dla nich: "
                + $"{Environment.MachineName} (port {_gateway.LanPort}). Słucham tylko na: {string.Join(", ", LanAccess.Addresses(_gateway.Networks))} — "
                + "zmiana adresu wyłączy udostępnianie."
            : _gateway.LanError ?? $"Nie udostępniam. Brama działa tylko dla programów na tym komputerze (port {_gateway.Port}).";
        OnPropertyChanged(nameof(ShareSummary));
        OnPropertyChanged(nameof(CertificateText));
    }

    private void RefreshQueue()
    {
        if (_gateway is null)
        {
            return;
        }

        var items = _gateway.Queue.Snapshot();
        var now = DateTimeOffset.Now;
        Queue.Clear();
        foreach (var item in items)
        {
            Queue.Add(new QueueRow(item, now));
        }

        if (items.Count > 0)
        {
            _clock.Start();
        }
        else
        {
            _clock.Stop();
        }

        Notify();
    }

    private void RefreshTokens()
    {
        Tokens.Clear();
        var totals = _gateway?.Tokens.Snapshot() ?? [];
        foreach (var total in totals)
        {
            Tokens.Add(new TokenRow(total));
        }

        if (totals.Count > 1)
        {
            Tokens.Add(TokenRow.Sum(totals));
        }

        OnPropertyChanged(nameof(TokensSince));
        OnPropertyChanged(nameof(HasNoTokens));
    }

    private void LoadTokens(TokenTally tally)
    {
        if (_startup.IsAutoTest || !File.Exists(TokensPath))
        {
            return;
        }

        try
        {
            var saved = JsonSerializer.Deserialize<SavedTokens>(File.ReadAllText(TokensPath));
            if (saved?.Totals is not null)
            {
                tally.Load(saved.Totals.Where(t => t is not null), saved.Since);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            AddActivity("Nie wczytałem liczników tokenów: " + e.Message);
        }
    }

    private void SaveTokens()
    {
        _tokenSave.Stop();
        if (_gateway is null || _startup.IsAutoTest)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TokensPath)!);
            var temporary = TokensPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(
                new SavedTokens(_gateway.Tokens.Since, _gateway.Tokens.Snapshot().ToList()), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, TokensPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AddActivity("Nie zapisałem liczników tokenów: " + e.Message);
        }
    }

    private sealed record SavedTokens(DateTimeOffset Since, List<TokenTotal> Totals);

    private void AddActivity(string text)
    {
        Activity.Insert(0, DateTime.Now.ToString("HH:mm:ss", Pl) + "  " + text);
        while (Activity.Count > 30)
        {
            Activity.RemoveAt(Activity.Count - 1);
        }
    }

    /// <summary>Ile zapytań w kolejce bramy właśnie liczy (do ikony w zasobniku).</summary>
    public int QueueRunning { get; private set; }

    /// <summary>Ile zapytań czeka w kolejce bramy (liczba na ikonie w zasobniku).</summary>
    public int QueueWaiting { get; private set; }

    private void Notify()
    {
        var running = Queue.Count(r => r.State != QueueState.Waiting);
        var waiting = Queue.Count(r => r.State == QueueState.Waiting);
        QueueRunning = running;
        QueueWaiting = waiting;
        var served = _gateway?.Queue.ServedForOthers ?? 0;
        var queue = _gateway is null ? "Kolejka: brak bramy" : $"Kolejka: liczy {running}, czeka {waiting}";
        var sharing = _gateway?.IsListeningOnLan == true ? $" · Udostępniam w sieci (policzone dla innych: {served})" : "";
        var exposed = HasOllamaExposure ? "⚠ Ollama widoczna w sieci z pominięciem Amadeusza (Ustawienia → Udostępnianie) · " : "";
        QueueText = exposed + queue + sharing;
        OnPropertyChanged(nameof(QueueSummary));
        OnPropertyChanged(nameof(ShareSummary));
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(IsRemote));
        OnPropertyChanged(nameof(ComputerName));
        OnPropertyChanged(nameof(ComputeWhereText));
    }

    private static string? TryNormalize(string text)
    {
        try
        {
            return GatewayServer.NormalizeUrl(text);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>Model Ollamy tego komputera z polem „wolno liczyć innym komputerom” (Ustawienia → Udostępnianie).</summary>
public sealed class AllowedModelRow(NetworkViewModel owner, string name, bool isAllowed) : ObservableObject
{
    private bool _isAllowed = isAllowed;

    public string Name { get; } = name;

    public string Display => ModelItem.ShortName(Name);

    public bool IsAllowed
    {
        get => _isAllowed;
        set
        {
            if (SetProperty(ref _isAllowed, value))
            {
                owner.CommitAllowedModels();
            }
        }
    }
}

/// <summary>Wiersz liczników tokenów w Ustawieniach → Kolejka.</summary>
public sealed class TokenRow
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    public TokenRow(TokenTotal total)
    {
        Who = total.IsThisComputer ? "ten komputer"
            : string.IsNullOrEmpty(total.Address) || total.Address == total.Computer ? total.Computer
            : $"{total.Computer} ({total.Address})";
        RequestsText = Count(total.Requests, "zapytanie", "zapytania", "zapytań");
        PromptText = total.PromptTokens.ToString("N0", Pl);
        OutputText = total.OutputTokens.ToString("N0", Pl);
        TotalText = (total.PromptTokens + total.OutputTokens).ToString("N0", Pl) + " tok.";
        LastText = total.LastUsed == default ? "" : "ostatnio " + total.LastUsed.ToLocalTime().ToString("dd.MM HH:mm", Pl);
    }

    private TokenRow()
    {
    }

    public string Who { get; private init; } = "";

    public string RequestsText { get; private init; } = "";

    /// <summary>Tokeny przeczytane przez model (prompt).</summary>
    public string PromptText { get; private init; } = "";

    /// <summary>Tokeny napisane przez model.</summary>
    public string OutputText { get; private init; } = "";

    public string TotalText { get; private init; } = "";

    public string LastText { get; private init; } = "";

    /// <summary>Wiersz „Razem” (pogrubiony).</summary>
    public bool IsSum { get; private init; }

    public static TokenRow Sum(IReadOnlyList<TokenTotal> totals)
    {
        var prompt = totals.Sum(t => t.PromptTokens);
        var output = totals.Sum(t => t.OutputTokens);
        return new TokenRow
        {
            Who = "Razem",
            RequestsText = Count(totals.Sum(t => t.Requests), "zapytanie", "zapytania", "zapytań"),
            PromptText = prompt.ToString("N0", Pl),
            OutputText = output.ToString("N0", Pl),
            TotalText = (prompt + output).ToString("N0", Pl) + " tok.",
            IsSum = true,
        };
    }

    private static string Count(long n, string one, string few, string many)
    {
        var word = n == 1 ? one : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? few : many;
        return n.ToString("N0", Pl) + " " + word;
    }
}

/// <summary>Wiersz kolejki w oknie.</summary>
public sealed class QueueRow(QueueItem item, DateTimeOffset now)
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    public long Id { get; } = item.Id;

    public QueueState State { get; } = item.State;

    public string Who { get; } = item.Origin == RequestOrigin.ThisComputer ? "ten komputer" : $"{item.Computer} ({item.Address})";

    public string Program { get; } = item.Program;

    public string Model { get; } = item.Model is null ? "" : ModelItem.ShortName(item.Model);

    public string StateText { get; } = item.State switch
    {
        QueueState.Waiting => string.Format(Pl, "czeka {0:0} s", (now - item.Arrived).TotalSeconds),
        QueueState.Running => string.Format(Pl, "liczy {0:0} s", (now - (item.Started ?? now)).TotalSeconds),
        _ => string.Format(Pl, "na {0}, {1:0} s", item.RemoteComputer, (now - (item.Started ?? now)).TotalSeconds),
    };

    /// <summary>Odrzucić można tylko zapytanie innego komputera.</summary>
    public bool CanReject { get; } = item.Origin == RequestOrigin.OtherComputer;
}
