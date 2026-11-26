using System.Net.Http;
using System.Collections.ObjectModel;
using System.Globalization;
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
/// </summary>
public sealed class AgentMachinesViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _save;
    private bool _switching;

    public AgentMachinesViewModel(AppSettings settings, Action save)
    {
        _settings = settings;
        _save = save;
        This = new AgentMachineRow(this, "", null, enabled: settings.AgentsUseThisComputer, isThisComputer: true);
        Rows.Add(This);
        AddCommand = new RelayCommand(() => Rows.Add(new AgentMachineRow(this, "", null, enabled: true)));
        foreach (var machine in settings.AgentMachines)
        {
            Rows.Add(new AgentMachineRow(this, machine.Address, machine.Name, machine.Enabled));
        }

        // Ustawienia sprzed jednej listy: komputer z „Na innym komputerze w sieci” staje się wierszem (i zostaje głównym).
        if (settings.ComputeOn is { Length: > 0 } main && FindByUrl(main) is null)
        {
            var address = settings.RemoteAddress is { Length: > 0 } typed && TryNormalize(typed) == TryNormalize(main) ? typed : AddressOf(main);
            Rows.Add(new AgentMachineRow(this, address, settings.ComputeOnName, enabled: true));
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
            var spare = Rows.Count(r => r.Enabled && !r.IsMain && (r.IsThisComputer || !string.IsNullOrWhiteSpace(r.Address)));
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

    /// <summary>Dodaje komputer znaleziony w sieci („Szukaj w sieci” → „Dodaj”) i od razu go sprawdza.</summary>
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
            row = new AgentMachineRow(this, address, peer.Computer, enabled: true);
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

    /// <summary>Kliknięcie kółka „główny”: przełącza liczenie; po niepowodzeniu wraca na poprzedni komputer.</summary>
    internal async Task MakeMainAsync(AgentMachineRow row)
    {
        if (_switching || (!row.IsThisComputer && string.IsNullOrWhiteSpace(row.Address)))
        {
            Resync();
            return;
        }

        var previous = Rows.FirstOrDefault(r => r.IsMain) ?? This;
        if (ReferenceEquals(previous, row))
        {
            Resync();
            return;
        }

        _switching = true;
        try
        {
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
            .Select(r => new AgentMachineSetting { Address = r.Address.Trim(), Name = r.Name, Enabled = r.Enabled })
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
    /// Pyta bramę komputera: czy jest, czy udostępnia, jaka karta, model domyślny, kontekst, czy zajęty i co ma w pamięci.
    /// Zwraca opis do wiersza (✓/✗) i nazwę komputera.
    /// </summary>
    internal static async Task<(bool Ok, string Text, string? Name)> ProbeAsync(string address)
    {
        string url;
        try
        {
            url = GatewayServer.NormalizeUrl(address);
        }
        catch (ArgumentException e)
        {
            return (false, "✗ " + e.Message, null);
        }

        var probe = await GatewayServer.ProbeAsync(url, TimeSpan.FromSeconds(4), RemoteGateways.Trust, checkPassword: true);
        if (probe.Info is null)
        {
            return (false, "✗ " + probe.Error, null);
        }

        RemoteGateways.Remember(new Uri(url).Host, probe.Info.Computer);
        if (probe.PasswordRejected)
        {
            return (false, "✗ " + probe.Error, probe.Info.Computer); // brama tamtego komputera mówi, gdzie wpisać hasło
        }

        if (probe.Info.Computer == Environment.MachineName)
        {
            return (false, "✗ To ten komputer — jest już w pierwszym wierszu listy.", probe.Info.Computer);
        }

        if (!probe.Info.Sharing)
        {
            return (false, $"✗ {probe.Info.Computer} ma LokalneAI, ale nie udostępnia modelu innym (przełącznik w jego Ustawieniach).", probe.Info.Computer);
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

        var first = probe.FirstContact && probe.Fingerprint is { Length: >= 16 } fingerprint
            ? " · pierwsze połączenie, odcisk " + GatewayCertificate.Describe(fingerprint[..16]) + "…"
            : "";
        return (true, "✓ " + Describe(probe.Info) + models + " · szyfrowane" + first, probe.Info.Computer);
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

/// <summary>Wiersz listy komputerów w „Gdzie liczyć”.</summary>
public sealed class AgentMachineRow : ObservableObject
{
    private readonly AgentMachinesViewModel _owner;
    private string _address;
    private string? _name;
    private string _state = "";
    private bool _stateIsError;
    private bool _busy;
    private bool _enabled;
    private bool _isMain;

    public AgentMachineRow(AgentMachinesViewModel owner, string address, string? name, bool enabled, bool isThisComputer = false)
    {
        _owner = owner;
        _address = address;
        _name = name;
        _enabled = enabled;
        IsThisComputer = isThisComputer;
        CheckCommand = new RelayCommand(CheckAsync, () => !_busy && !IsThisComputer && Address.Trim().Length > 0);
        RemoveCommand = new RelayCommand(() => _owner.Remove(this), () => !IsThisComputer);
        MakeMainCommand = new RelayCommand(() => _owner.MakeMainAsync(this));
    }

    /// <summary>Pierwszy wiersz: ten komputer (bez adresu, nie do usunięcia).</summary>
    public bool IsThisComputer { get; }

    /// <summary>Inny komputer (pole adresu, „Sprawdź”, ×).</summary>
    public bool IsOther => !IsThisComputer;

    /// <summary>Pole wyboru z lewej: wolno na nim liczyć. Komputer główny jest zaznaczony zawsze.</summary>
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

            _enabled = value;
            OnPropertyChanged();
            _owner.Commit();
        }
    }

    /// <summary>Pole wyboru da się zmienić (komputera głównego nie da się odznaczyć).</summary>
    public bool CanToggle => !_isMain;

    /// <summary>Kółko „główny”: tu idą zapytania w pierwszej kolejności. Zmienia je <see cref="MakeMainCommand"/>.</summary>
    public bool IsMain => _isMain;

    /// <summary>Nazwa komputera (np. PC-ODS12) albo IP, port tylko gdy inny niż 11435. Zapis po wyjściu z pola.</summary>
    public string Address
    {
        get => _address;
        set
        {
            if (SetProperty(ref _address, value ?? ""))
            {
                _name = null;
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

    public RelayCommand CheckCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand MakeMainCommand { get; }

    internal void SetState(string text, bool isError)
    {
        _state = text ?? "";
        _stateIsError = isError;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateIsError));
    }

    internal void SetMain(bool value)
    {
        _isMain = value;
        RaiseMain();
    }

    internal void SetEnabled(bool value)
    {
        _enabled = value;
        OnPropertyChanged(nameof(Enabled));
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
        SetState("Sprawdzam…", isError: false);
        try
        {
            var (ok, text, name) = await AgentMachinesViewModel.ProbeAsync(Address);
            SetState(text, !ok);
            if (ok && name is not null && name != _name)
            {
                _name = name;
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
