using System.Net.Http;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using LokalneAI.Core;
using LokalneAI.Core.Ollama;
using LokalneAI.Core.Storage;
using LokalneAI.Gateway;

namespace LokalneAI.App;

/// <summary>
/// Ustawienia → Gdzie liczyć: jedna lista komputerów. Pierwszy wiersz to ten komputer, dalej inne (adres bramy; „+” dodaje,
/// × usuwa, „Sprawdź” pyta bramę o kartę, model domyślny, kontekst i stan). Pole wyboru z lewej = wolno na nim liczyć,
/// kółko „główny” = tam idą zapytania w pierwszej kolejności. Gdy główny jest zajęty długim zadaniem, brama bierze wolny
/// zaznaczony komputer, który zapytanie obsłuży (<see cref="GatewayOptions.Targets"/>); z zaznaczonych korzystają też podagenci
/// zakładki Code (<see cref="SubAgentHost"/>).
/// <para>
/// Potwierdzenie (decyzja z 2026-11-27): nowy wiersz jest odznaczony. Zaznaczenie „licz” albo wybór na głównego komputera bez
/// potwierdzonego odcisku najpierw pokazuje pełny odcisk jego certyfikatu (<see cref="ConfirmMachineAsync"/>); dopiero „Tak”
/// zaznacza wiersz i zapisuje odcisk przy nim (<see cref="AgentMachineSetting.ConfirmedFingerprint"/>). Zmiana certyfikatu
/// odznacza wiersz i kasuje potwierdzenie.
/// </para>
/// </summary>
public sealed class AgentMachinesViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _save;
    private bool _switching;
    private bool _confirming;

    public AgentMachinesViewModel(AppSettings settings, Action save)
    {
        _settings = settings;
        _save = save;
        This = new AgentMachineRow(this, "", null, enabled: settings.AgentsUseThisComputer, confirmedFingerprint: null, isThisComputer: true);
        Rows.Add(This);
        AddCommand = new RelayCommand(() => Rows.Add(new AgentMachineRow(this, "", null, enabled: false, confirmedFingerprint: null)));
        foreach (var machine in settings.AgentMachines)
        {
            Rows.Add(new AgentMachineRow(this, machine.Address, machine.Name, machine.Enabled, machine.ConfirmedFingerprint));
        }

        // Ustawienia sprzed jednej listy: komputer z „Na innym komputerze w sieci” staje się wierszem (i zostaje głównym). Potwierdzony,
        // gdy jego odcisk był już zapamiętany (połączenie w 0.9.0) — jak przy przeniesieniu w AppSettings.Normalize.
        if (settings.ComputeOn is { Length: > 0 } main && FindByUrl(main) is null)
        {
            var address = settings.RemoteAddress is { Length: > 0 } typed && TryNormalize(typed) == TryNormalize(main) ? typed : AddressOf(main);
            var pin = AgentMachineSetting.PinKey(address) is { } key && settings.GatewayPins.TryGetValue(key, out var found) ? found : null;
            Rows.Add(new AgentMachineRow(this, address, settings.ComputeOnName, enabled: pin is not null, confirmedFingerprint: pin));
            _settings.AgentMachines = Others();
        }

        SyncMain(settings.ComputeOn);
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Wiersze listy: ten komputer, potem inne (zapisane i nowe, jeszcze bez adresu).</summary>
    public ObservableCollection<AgentMachineRow> Rows { get; } = [];

    /// <summary>Wiersz „Ten komputer”.</summary>
    public AgentMachineRow This { get; }

    public RelayCommand AddCommand { get; }

    /// <summary>
    /// Przełącza komputer główny (adres z wiersza; null = ten komputer): sprawdza tamtą bramę, pyta o hasło gościa i ustawia
    /// bramę okna. Zwraca false, gdy się nie udało — kółko wraca wtedy na poprzedni komputer. Podłącza okno główne.
    /// </summary>
    public Func<string?, Task<bool>>? SelectMain { get; set; }

    /// <summary>Zmieniła się lista albo zaznaczenia (brama dostaje nowe komputery, zakładka Code przebudowuje sesję).</summary>
    public event EventHandler? Changed;

    /// <summary>Opis tego komputera w jego wierszu: „NVIDIA GeForce RTX 4060 (8 GB) · model domyślny …” — ustawia okno.</summary>
    public string ThisComputerText
    {
        get => This.State;
        set => This.SetState(value, isError: false);
    }

    /// <summary>Do nagłówka sekcji: „zapasowe: 2”.</summary>
    public string Summary
    {
        get
        {
            var spare = Rows.Count(r => r.Enabled && !r.IsMain && (r.IsThisComputer || (!string.IsNullOrWhiteSpace(r.Address) && r.IsConfirmed)));
            return spare == 0 ? "bez komputerów zapasowych" : "zapasowe: " + spare.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Zaznacza kółko „główny” według adresu bramy komputera, który liczy (null = ten komputer).</summary>
    public void SyncMain(string? remoteUrl)
    {
        var main = remoteUrl is null ? This : FindByUrl(remoteUrl) ?? This;
        foreach (var row in Rows)
        {
            row.SetMain(ReferenceEquals(row, main));
        }

        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>
    /// Dodaje komputer znaleziony w sieci („Szukaj w sieci” → „Dodaj”) — odznaczony i niepotwierdzony (nazwę i kartę podaje on sam,
    /// a odpowiedzieć mógł każdy w sieci) — i od razu go sprawdza bez hasła gościa. Liczyć zacznie dopiero po „licz” i porównaniu odcisku.
    /// </summary>
    public void AddPeer(PeerInfo peer)
    {
        if (peer is null || string.IsNullOrWhiteSpace(peer.Address ?? peer.Computer))
        {
            return;
        }

        var address = (peer.Address ?? peer.Computer) + (peer.Port == GatewayOptions.DefaultPort ? "" : ":" + peer.Port.ToString(CultureInfo.InvariantCulture));
        var row = TryNormalize(address) is { } url ? FindByUrl(url) : null;
        if (row is null)
        {
            row = new AgentMachineRow(this, address, peer.Computer, enabled: false, confirmedFingerprint: null);
            Rows.Add(row);
            Commit();
        }

        _ = row.CheckAsync();
    }

    /// <summary>Zapisuje listę z wierszy (puste adresy pomijane) i powiadamia bramę oraz zakładkę Code.</summary>
    internal void Commit()
    {
        _settings.AgentsUseThisComputer = This.Enabled;
        _settings.AgentMachines = Others();
        _settings.Normalize();
        OnPropertyChanged(nameof(Summary));
        _save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void Remove(AgentMachineRow row)
    {
        if (row.IsThisComputer)
        {
            return;
        }

        var wasMain = row.IsMain;
        Rows.Remove(row);
        if (wasMain)
        {
            _ = MakeMainAsync(This);
        }

        Commit();
    }

    /// <summary>
    /// Zaznaczenie „licz” przy niepotwierdzonym komputerze: najpierw okno z pełnym odciskiem certyfikatu (domyślnie „Nie”);
    /// dopiero „Tak” zaznacza wiersz i zapisuje odcisk.
    /// </summary>
    internal async Task ConfirmAndEnableAsync(AgentMachineRow row)
    {
        if (_confirming || row.IsThisComputer || TryNormalize(row.Address) is not { } url)
        {
            if (!row.IsThisComputer && TryNormalize(row.Address) is null)
            {
                row.SetState("✗ Najpierw wpisz poprawny adres komputera (nazwa albo IP).", isError: true);
            }

            return;
        }

        _confirming = true;
        try
        {
            row.SetState("Sprawdzam odcisk certyfikatu…", isError: false, isPending: true);
            var (fingerprint, error) = await ConfirmMachineAsync(url);
            if (fingerprint is null)
            {
                row.SetState(error is null ? "Niepotwierdzony — nie zaznaczono. Liczyć zacznie dopiero po porównaniu odcisku." : "✗ " + error,
                    isError: error is not null, isPending: error is null);
                return;
            }

            row.SetConfirmed(fingerprint);
            row.SetEnabled(true);
            Commit();
            await row.CheckAsync();
        }
        finally
        {
            _confirming = false;
        }
    }

    /// <summary>Kliknięcie kółka „główny”: przełącza liczenie; po niepowodzeniu wraca na poprzedni komputer.</summary>
    internal async Task MakeMainAsync(AgentMachineRow row)
    {
        if (_switching || _confirming || (!row.IsThisComputer && string.IsNullOrWhiteSpace(row.Address)))
        {
            Resync();
            return;
        }

        var previous = Rows.FirstOrDefault(r => r.IsMain) ?? This;
        // Ten sam główny jeszcze raz: nic do zrobienia — chyba że stracił potwierdzenie (zmiana certyfikatu), wtedy porównanie od nowa.
        if (ReferenceEquals(previous, row) && (row.IsThisComputer || row.IsConfirmed))
        {
            Resync();
            return;
        }

        _switching = true;
        try
        {
            if (!row.IsThisComputer && !row.IsConfirmed)
            {
                // Pierwszy kontakt z nowym głównym: zanim pójdzie tam hasło i rozmowa, użytkownik porównuje odcisk (domyślnie „Nie”).
                foreach (var other in Rows)
                {
                    other.SetMain(ReferenceEquals(other, previous));
                }

                if (TryNormalize(row.Address) is not { } url)
                {
                    row.SetState("✗ Niepoprawny adres komputera.", isError: true);
                    return;
                }

                var (fingerprint, error) = await ConfirmMachineAsync(url);
                if (fingerprint is null)
                {
                    row.SetState(error is null ? "Niepotwierdzony — nie został głównym." : "✗ " + error, isError: error is not null, isPending: error is null);
                    return;
                }

                row.SetConfirmed(fingerprint);
                Commit();
            }

            foreach (var other in Rows)
            {
                other.SetMain(ReferenceEquals(other, row));
            }

            var ok = SelectMain is null || await SelectMain(row.IsThisComputer ? null : row.Address);
            if (!ok)
            {
                foreach (var other in Rows)
                {
                    other.SetMain(ReferenceEquals(other, previous));
                }

                return;
            }

            if (!row.IsThisComputer && TryNormalize(row.Address) is { } mainUrl && RemoteGateways.Trust.PinFor(GatewayTrust.Key(new Uri(mainUrl))) is { } pin)
            {
                row.SetConfirmed(pin); // także nowy odcisk zatwierdzony przy wyborze (zmieniony certyfikat)
            }

            if (!row.Enabled)
            {
                row.SetEnabled(true);
            }

            Commit();
            if (!row.IsThisComputer)
            {
                _ = row.CheckAsync();
            }
        }
        finally
        {
            _switching = false;
            Resync();
        }
    }

    /// <summary>Kółka w oknie wracają do stanu z modelu (kliknięte kółko zaznacza się samo, zanim przełączenie się uda).</summary>
    private void Resync()
    {
        foreach (var row in Rows)
        {
            row.RaiseMain();
        }
    }

    /// <summary>Sprawdza wszystkie wpisane komputery (po starcie okna, w tle).</summary>
    public async Task CheckAllAsync()
    {
        foreach (var row in Rows.Where(r => !r.IsThisComputer && !string.IsNullOrWhiteSpace(r.Address)).ToList())
        {
            await row.CheckAsync();
        }
    }

    private List<AgentMachineSetting> Others()
        => Rows.Where(r => !r.IsThisComputer && !string.IsNullOrWhiteSpace(r.Address))
            .Select(r => new AgentMachineSetting
            {
                Address = r.Address.Trim(),
                Name = r.Name,
                Enabled = r.Enabled && r.IsConfirmed,
                ConfirmedFingerprint = r.ConfirmedFingerprint,
            })
            .ToList();

    private AgentMachineRow? FindByUrl(string url)
    {
        var wanted = TryNormalize(url);
        return wanted is null ? null : Rows.FirstOrDefault(r => !r.IsThisComputer && string.Equals(TryNormalize(r.Address), wanted, StringComparison.OrdinalIgnoreCase));
    }

    internal static string? TryNormalize(string? address)
    {
        try
        {
            return string.IsNullOrWhiteSpace(address) ? null : GatewayServer.NormalizeUrl(address);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Adres do pola z adresu bramy: sam host, port tylko gdy inny niż 11435.</summary>
    private static string AddressOf(string url)
    {
        var uri = new Uri(GatewayServer.NormalizeUrl(url));
        return uri.Port == GatewayOptions.DefaultPort ? uri.Host : uri.Authority;
    }

    /// <summary>
    /// Potwierdzenie innego komputera przed pierwszym użyciem (decyzja z 2026-11-27). Sprawdza jego bramę osobnym połączeniem bez
    /// hasła gościa (odcisk tylko w pamięci — nic nie zostaje zapamiętane) i pokazuje okno z nazwą, którą komputer podał, adresem
    /// i pełnym odciskiem certyfikatu do porównania z Ustawieniami → Udostępnianie tamtego komputera (domyślnie „Nie”). Dopiero „Tak”
    /// zapisuje odcisk w <see cref="RemoteGateways.Trust"/> — od tej chwili połączenia z tym adresem przechodzą tylko z tym
    /// certyfikatem. Adres z zapamiętanym tym samym odciskiem (potwierdzony wcześniej, także w 0.9.0) przechodzi bez okna.
    /// Zwraca potwierdzony odcisk; null i null = użytkownik wybrał „Nie”; null i opis = błąd.
    /// </summary>
    internal static async Task<(string? Fingerprint, string? Error)> ConfirmMachineAsync(string url)
    {
        var uri = new Uri(url);
        var key = GatewayTrust.Key(uri);
        var previous = RemoteGateways.Trust.PinFor(key);
        var look = new GatewayTrust();
        ProbeResult probe;
        try
        {
            probe = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), look, checkPassword: false);
        }
        finally
        {
            look.SharedHandler.Dispose();
        }

        if (probe.Info is null || string.IsNullOrEmpty(probe.Fingerprint))
        {
            return (null, probe.Error ?? $"{uri.Authority} nie pokazał certyfikatu.");
        }

        if (probe.Info.Computer == Environment.MachineName)
        {
            return (null, "To ten komputer — jest już w pierwszym wierszu listy.");
        }

        if (probe.Info.Fingerprint is { Length: > 0 } described && !string.Equals(described, probe.Fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            // Opis bramy podaje inny odcisk niż certyfikat połączenia: coś pośredniczy w połączeniu (albo podszywa się pod komputer).
            return (null, $"{uri.Authority} pokazuje w opisie inny odcisk certyfikatu niż w połączeniu — coś pośredniczy w połączeniu. "
                + "Nie potwierdzam; sprawdź sieć i porównaj odcisk na tamtym komputerze.");
        }

        if (previous is not null && string.Equals(previous, probe.Fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            return (previous, null);
        }

        var owner = Application.Current?.MainWindow;
        if (!TextPrompt.ConfirmFingerprint(owner, probe.Info.Computer, uri.Authority, probe.Fingerprint, previous))
        {
            return (null, null);
        }

        RemoteGateways.Trust.Accept(key, probe.Fingerprint);
        RemoteGateways.Remember(uri.Host, probe.Info.Computer);
        return (probe.Fingerprint, null);
    }

    /// <summary>
    /// Pyta bramę komputera: czy jest, czy udostępnia, jaka karta, model domyślny, kontekst, czy zajęty i co ma w pamięci.
    /// Niepotwierdzony (<paramref name="confirmed"/> = false) — tylko opis podstawowy, bez hasła gościa i bez zapamiętywania odcisku.
    /// Zwraca opis do wiersza (✓/✗) i nazwę komputera.
    /// </summary>
    internal static async Task<MachineProbe> ProbeAsync(string address, bool confirmed)
    {
        string url;
        try
        {
            url = GatewayServer.NormalizeUrl(address);
        }
        catch (ArgumentException e)
        {
            return new MachineProbe(false, "✗ " + e.Message, null);
        }

        if (!confirmed)
        {
            var look = new GatewayTrust();
            ProbeResult basic;
            try
            {
                basic = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), look, checkPassword: false);
            }
            finally
            {
                look.SharedHandler.Dispose();
            }

            if (basic.Info is null)
            {
                return new MachineProbe(false, "✗ " + basic.Error, null);
            }

            if (basic.Info.Computer == Environment.MachineName)
            {
                return new MachineProbe(false, "✗ To ten komputer — jest już w pierwszym wierszu listy.", basic.Info.Computer);
            }

            var gpu = string.IsNullOrWhiteSpace(basic.Info.Gpu) ? "karta nieznana" : basic.Info.Gpu;
            var shortPrint = basic.Fingerprint is { Length: >= 16 } seen ? " " + GatewayCertificate.Describe(seen[..16]) + "…" : "";
            return new MachineProbe(true, $"{basic.Info.Computer} (tak się przedstawia) · {gpu} · niepotwierdzony: zaznacz „licz”, "
                + $"żeby porównać odcisk certyfikatu{shortPrint} z tamtym komputerem", basic.Info.Computer) { Pending = true };
        }

        var probe = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), RemoteGateways.Trust, checkPassword: true);
        if (probe.Info is null)
        {
            return new MachineProbe(false, "✗ " + probe.Error, null) { CertificateChanged = probe.CertificateChanged, Unconfirmed = probe.Unconfirmed };
        }

        RemoteGateways.Remember(new Uri(url).Host, probe.Info.Computer);
        if (probe.PasswordRejected)
        {
            return new MachineProbe(false, "✗ " + probe.Error, probe.Info.Computer); // brama tamtego komputera mówi, gdzie wpisać hasło
        }

        if (probe.Info.Computer == Environment.MachineName)
        {
            return new MachineProbe(false, "✗ To ten komputer — jest już w pierwszym wierszu listy.", probe.Info.Computer);
        }

        if (!probe.Info.Sharing)
        {
            return new MachineProbe(false, $"✗ {probe.Info.Computer} ma LokalneAI, ale nie udostępnia modelu innym (przełącznik w jego Ustawieniach).", probe.Info.Computer);
        }

        var models = "";
        try
        {
            using var ollama = new OllamaClient(url, RemoteGateways.Handler) { ClientName = "Gdzie liczyć", MetadataTimeout = TimeSpan.FromSeconds(5) };
            var list = (await ollama.ListModelsAsync()).Where(ModelChooser.IsChatModel).ToList();
            models = list.Count == 0 ? " · brak modeli do rozmowy" : " · modeli: " + list.Count.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is OllamaException or HttpRequestException or TaskCanceledException)
        {
            models = " · lista modeli: " + e.Message;
        }

        return new MachineProbe(true, "✓ " + Describe(probe.Info) + models + " · szyfrowane, odcisk potwierdzony", probe.Info.Computer);
    }

    /// <summary>„PC-ODS12 · RTX 4090 (24 GB) · domyślny qwen3.5:9b (wczytany) · kontekst 16384 · wolny · 62 tok/s”.</summary>
    internal static string Describe(PeerInfo info)
    {
        var gpu = string.IsNullOrWhiteSpace(info.Gpu) ? "karta nieznana" : info.Gpu;
        var loaded = info.Loaded ?? [];
        var model = info.DefaultModel is { Length: > 0 } wanted
            ? "domyślny " + ModelItem.ShortName(wanted) + (info.Loaded is null ? "" : loaded.Any(l => GatewayModels.Same(l, wanted)) ? " (wczytany)" : " (niewczytany)")
            : info.Loaded is null ? "model domyślny: z listy pytającego"
            : loaded.Count == 0 ? "model domyślny: z listy pytającego (nic niewczytane)"
            : "wczytany " + string.Join(", ", loaded.Select(ModelItem.ShortName));
        var speed = info.Speed is double s ? string.Format(CultureInfo.GetCultureInfo("pl-PL"), " · {0:0} tok/s", s) : "";
        var slots = info.Slots > 1 ? $" · gniazda {info.Slots}" : "";
        return $"{info.Computer} · {gpu} · {model} · kontekst {info.MaxContext} · {info.BusyText}{slots}{speed}";
    }
}

/// <summary>Wynik „Sprawdź” dla wiersza listy komputerów.</summary>
/// <param name="Ok">Komputer odpowiada jak brama, która udostępnia.</param>
/// <param name="Text">Opis do wiersza (✓/✗ …).</param>
/// <param name="Name">Nazwa, którą komputer podał; null = bez odpowiedzi.</param>
internal sealed record MachineProbe(bool Ok, string Text, string? Name)
{
    /// <summary>Certyfikat inny niż potwierdzony — połączenie przerwane przed wysłaniem hasła.</summary>
    public bool CertificateChanged { get; init; }

    /// <summary>Brak zapamiętanego odcisku dla potwierdzonego wiersza (np. ręcznie poprawione ustawienia).</summary>
    public bool Unconfirmed { get; init; }

    /// <summary>Odpowiada, ale jeszcze niepotwierdzony (opis bez szczegółów, kolor neutralny).</summary>
    public bool Pending { get; init; }
}

/// <summary>Wiersz listy komputerów w „Gdzie liczyć”.</summary>
public sealed class AgentMachineRow : ObservableObject
{
    private readonly AgentMachinesViewModel _owner;
    private string _address;
    private string? _name;
    private string? _confirmedFingerprint;
    private string _state = "";
    private bool _stateIsError;
    private bool _stateIsPending;
    private bool _busy;
    private bool _enabled;
    private bool _isMain;

    public AgentMachineRow(AgentMachinesViewModel owner, string address, string? name, bool enabled, string? confirmedFingerprint, bool isThisComputer = false)
    {
        _owner = owner;
        _address = address;
        _name = name;
        _confirmedFingerprint = string.IsNullOrWhiteSpace(confirmedFingerprint) ? null : confirmedFingerprint;
        _enabled = enabled && (isThisComputer || _confirmedFingerprint is not null);
        IsThisComputer = isThisComputer;
        CheckCommand = new RelayCommand(CheckAsync, () => !_busy && !IsThisComputer && Address.Trim().Length > 0);
        RemoveCommand = new RelayCommand(() => _owner.Remove(this), () => !IsThisComputer);
        MakeMainCommand = new RelayCommand(() => _owner.MakeMainAsync(this));
    }

    /// <summary>Pierwszy wiersz: ten komputer (bez adresu, nie do usunięcia).</summary>
    public bool IsThisComputer { get; }

    /// <summary>Inny komputer (pole adresu, „Sprawdź”, ×).</summary>
    public bool IsOther => !IsThisComputer;

    /// <summary>
    /// Pole wyboru z lewej: wolno na nim liczyć. Komputer główny jest zaznaczony zawsze. Zaznaczenie niepotwierdzonego komputera
    /// najpierw pokazuje okno z odciskiem certyfikatu (<see cref="AgentMachinesViewModel.ConfirmAndEnableAsync"/>).
    /// </summary>
    public bool Enabled
    {
        get => _enabled || _isMain;
        set
        {
            if (_isMain || _enabled == value)
            {
                OnPropertyChanged();
                return;
            }

            if (value && !IsThisComputer && !IsConfirmed)
            {
                // Pole wraca do „odznaczone” (po zakończeniu bieżącej zmiany wiązania); zaznaczy je dopiero „Tak” w oknie z odciskiem.
                Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(Enabled)));
                _ = _owner.ConfirmAndEnableAsync(this);
                return;
            }

            _enabled = value;
            OnPropertyChanged();
            _owner.Commit();
        }
    }

    /// <summary>Pole wyboru da się zmienić (komputera głównego nie da się odznaczyć).</summary>
    public bool CanToggle => !_isMain;

    /// <summary>Kółko „główny”: tu idą zapytania w pierwszej kolejności. Zmienia je <see cref="MakeMainCommand"/>.</summary>
    public bool IsMain => _isMain;

    /// <summary>Odcisk certyfikatu potwierdzony przez użytkownika; null = niepotwierdzony (nie liczy, nic do niego nie idzie).</summary>
    public string? ConfirmedFingerprint => _confirmedFingerprint;

    /// <summary>Potwierdzony (ten komputer — zawsze).</summary>
    public bool IsConfirmed => IsThisComputer || _confirmedFingerprint is not null;

    /// <summary>Nazwa komputera (np. PC-ODS12) albo IP, port tylko gdy inny niż 11435. Zapis po wyjściu z pola.</summary>
    public string Address
    {
        get => _address;
        set
        {
            if (SetProperty(ref _address, value ?? ""))
            {
                // Inny adres = inny komputer: potwierdzenie i zaznaczenie nie przechodzą na nowy adres.
                _name = null;
                _confirmedFingerprint = null;
                _enabled = false;
                OnPropertyChanged(nameof(Enabled));
                SetState("", isError: false);
                _owner.Commit();
            }
        }
    }

    /// <summary>Nazwa komputera z jego odpowiedzi; null przed sprawdzeniem.</summary>
    public string? Name => _name;

    /// <summary>Wynik sprawdzenia: „✓ PC-ODS12 · RTX 4090 (24 GB) · domyślny … · kontekst 16384 · wolny” albo „✗ …”.</summary>
    public string State => _state;

    public bool StateIsError => _stateIsError;

    /// <summary>Stan neutralny (niepotwierdzony, czeka na decyzję) — ani ✓, ani ✗.</summary>
    public bool StateIsPending => _stateIsPending;

    public RelayCommand CheckCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand MakeMainCommand { get; }

    internal void SetState(string text, bool isError, bool isPending = false)
    {
        _state = text ?? "";
        _stateIsError = isError;
        _stateIsPending = isPending && !isError;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateIsError));
        OnPropertyChanged(nameof(StateIsPending));
    }

    internal void SetMain(bool value)
    {
        _isMain = value;
        RaiseMain();
    }

    internal void SetEnabled(bool value)
    {
        _enabled = value && IsConfirmed;
        OnPropertyChanged(nameof(Enabled));
    }

    /// <summary>Użytkownik potwierdził odcisk (okno z odciskiem albo wybór na głównego).</summary>
    internal void SetConfirmed(string fingerprint)
    {
        _confirmedFingerprint = fingerprint.Trim().ToUpperInvariant();
        OnPropertyChanged(nameof(IsConfirmed));
    }

    /// <summary>Certyfikat się zmienił: potwierdzenie znika, a wiersz przestaje liczyć (główny zostaje główny, ale nic tam nie pójdzie).</summary>
    private void Unconfirm()
    {
        _confirmedFingerprint = null;
        _enabled = false;
        OnPropertyChanged(nameof(IsConfirmed));
        OnPropertyChanged(nameof(Enabled));
        _owner.Commit();
    }

    internal void RaiseMain()
    {
        OnPropertyChanged(nameof(IsMain));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(Enabled));
    }

    /// <summary>Pyta bramę komputera o kartę, model, kontekst i stan; nazwę zapisuje w ustawieniach.</summary>
    public async Task CheckAsync()
    {
        if (IsThisComputer || string.IsNullOrWhiteSpace(Address))
        {
            return;
        }

        _busy = true;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        SetState("Sprawdzam…", isError: false, isPending: true);
        try
        {
            var result = await AgentMachinesViewModel.ProbeAsync(Address, IsConfirmed);
            if (result.Unconfirmed && _confirmedFingerprint is { } confirmed && AgentMachinesViewModel.TryNormalize(Address) is { } url)
            {
                // Potwierdzony wiersz bez odcisku w połączeniach (np. ręcznie poprawione ustawienia): przywróć potwierdzony odcisk.
                RemoteGateways.Trust.Accept(GatewayTrust.Key(new Uri(url)), confirmed);
                result = await AgentMachinesViewModel.ProbeAsync(Address, confirmed: true);
            }

            if (result.CertificateChanged && _confirmedFingerprint is not null)
            {
                Unconfirm();
                SetState(result.Text + " Wiersz odznaczony: zaznacz „licz”" + (IsMain ? " albo kliknij „główny”" : "")
                    + ", żeby porównać nowy odcisk z tamtym komputerem.", isError: true);
                return;
            }

            SetState(result.Text, !result.Ok, result.Pending);
            if (result.Name is not null && result.Name != _name && (result.Ok || result.Pending))
            {
                _name = result.Name;
                _owner.Commit();
            }
        }
        finally
        {
            _busy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
