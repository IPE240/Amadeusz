using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using LokalneAI.Core.Storage;
using LokalneAI.Gateway;

namespace LokalneAI.App;

/// <summary>Pozycja listy „Model do obsługi CDE”: pusta wartość = ten sam model co w oknie.</summary>
public sealed record CdeModelChoice(string Value, string Label);

/// <summary>Skąd sekcja „Obsługa CDE” bierze i gdzie zapisuje klucz parowania (zwykle <see cref="CloudKeyStore"/>, DPAPI).</summary>
/// <param name="Load">Odczyt zapisanego klucza (tekst base64url); null = brak.</param>
/// <param name="Save">Zapis nowego klucza; null = nie wolno zapisywać (kontrola bez klikania).</param>
public sealed record CdeKeyStorage(Func<string?> Load, Action<string>? Save);

/// <summary>
/// Ustawienia → „Obsługa CDE”: wejście HTTP tylko na 127.0.0.1, przez które strona CDE na tym komputerze zadaje pytania
/// harnessowi z profilem cde (<see cref="CdeServer"/>, kontrakt wersja 2 z kluczem parowania). Domyślnie wyłączone.
/// Okno pokazuje stan, liczniki i ostatni błąd modelu — bez treści pytań, odpowiedzi i haseł.
/// </summary>
public sealed class CdeServiceViewModel : ObservableObject
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly Func<CdeServiceOptions, CdeServiceOptions> _complete;
    private readonly ICdeBackend _backend;
    private readonly CdeKeyStorage _keys;
    private readonly Func<int?> _gatewayPort;
    private readonly Func<string?> _computeNote;
    private readonly SemaphoreSlim _apply = new(1, 1);
    private readonly int? _portOverride;
    private CdeServer? _server;
    private bool _enabled;
    private string _portText;
    private string _model;
    private string? _key;
    private bool _showKey;
    private bool _refreshingModels;
    private string _statusText = "Wyłączona.";
    private bool _statusIsError;
    private string _lastError = "";
    private string _computeText = "";
    private bool _closed;

    /// <summary>
    /// Tworzy sekcję. <paramref name="complete"/> uzupełnia ustawienia wejścia o to, co wie okno (model okna, komputer,
    /// folder profilu); <paramref name="backend"/> łączy z bramą okna i bazą; <paramref name="keys"/> — klucz parowania;
    /// <paramref name="gatewayPort"/> — port bramy (wejście CDE nie może go zająć); <paramref name="computeNote"/> — zdanie
    /// o komputerze liczącym. <paramref name="enabledOverride"/> i <paramref name="portOverride"/> — kontrola bez klikania.
    /// </summary>
    public CdeServiceViewModel(AppSettings settings, Action save, Func<CdeServiceOptions, CdeServiceOptions> complete, ICdeBackend backend,
        CdeKeyStorage keys, Func<int?> gatewayPort, Func<string?> computeNote, bool? enabledOverride = null, int? portOverride = null)
    {
        _settings = settings;
        _save = save;
        _complete = complete;
        _backend = backend;
        _keys = keys;
        _gatewayPort = gatewayPort;
        _computeNote = computeNote;
        _portOverride = portOverride;
        _enabled = enabledOverride ?? settings.CdeServiceEnabled;
        _portText = (portOverride ?? settings.CdeServicePort).ToString(CultureInfo.InvariantCulture);
        _model = settings.CdeServiceModel ?? "";
        var stored = keys.Load()?.Trim();
        _key = CdePairing.DecodeKey(stored) is null ? null : stored;
        ModelChoices.Add(new CdeModelChoice("", "ten sam co w oknie"));
        if (_model.Length > 0)
        {
            ModelChoices.Add(new CdeModelChoice(_model, _model));
        }

        CopyKeyCommand = new RelayCommand(CopyKey, () => _key is not null);
        RegenerateKeyCommand = new RelayCommand(RegenerateKey, () => _keys.Save is not null);
        ToggleKeyCommand = new RelayCommand(() => ShowKey = !ShowKey, () => _key is not null);
    }

    /// <summary>„Kopiuj” klucz parowania do schowka.</summary>
    public RelayCommand CopyKeyCommand { get; }

    /// <summary>„Wygeneruj nowy” klucz (z potwierdzeniem; stary przestaje działać).</summary>
    public RelayCommand RegenerateKeyCommand { get; }

    /// <summary>„Pokaż” / „Ukryj” klucz.</summary>
    public RelayCommand ToggleKeyCommand { get; }

    /// <summary>Ostatnie obsłużone pytania (czas, pytający, model, wynik, czas trwania), najnowsze na górze.</summary>
    public ObservableCollection<string> Activity { get; } = [];

    /// <summary>Modele do wyboru: „ten sam co w oknie” i modele lokalne komputera, który liczy.</summary>
    public ObservableCollection<CdeModelChoice> ModelChoices { get; } = [];

    /// <summary>Przełącznik „Przyjmuj pytania ze strony CDE na tym komputerze”.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                _settings.CdeServiceEnabled = value;
                _save();
                _ = ApplyAsync();
            }
        }
    }

    /// <summary>Port wejścia (domyślnie 11437, tylko 127.0.0.1). Błędny port zatrzymuje wejście, a stan mówi dlaczego.</summary>
    public string PortText
    {
        get => _portText;
        set
        {
            if (!SetProperty(ref _portText, value))
            {
                return;
            }

            if (TryPort(value, out var port) && port != _settings.CdeServicePort && port != _settings.GatewayPort)
            {
                _settings.CdeServicePort = port;
                _save();
            }

            _ = ApplyAsync();
        }
    }

    /// <summary>Model do obsługi CDE; pusty = ten sam co w oknie (jeśli w oknie jest model w chmurze — model zapasowy).</summary>
    public string SelectedModel
    {
        get => _model;
        set
        {
            if (_refreshingModels)
            {
                return; // lista modeli się przebudowuje — ComboBox chwilowo „gubi” wybór; to nie wybór użytkownika
            }

            if (SetProperty(ref _model, value ?? ""))
            {
                _settings.CdeServiceModel = _model.Length == 0 ? null : _model;
                _save();
                _ = ApplyAsync();
            }
        }
    }

    /// <summary>Klucz w polu: zakryty kropkami albo jawny (po „Pokaż”); pusty, gdy klucza jeszcze nie ma.</summary>
    public string KeyDisplay => _key is null ? "" : ShowKey ? _key : new string('•', 24);

    /// <summary>Klucz jest widoczny.</summary>
    public bool ShowKey
    {
        get => _showKey;
        private set
        {
            if (SetProperty(ref _showKey, value))
            {
                OnPropertyChanged(nameof(KeyDisplay));
                OnPropertyChanged(nameof(ShowKeyLabel));
            }
        }
    }

    /// <summary>Napis przycisku „Pokaż” / „Ukryj”.</summary>
    public string ShowKeyLabel => ShowKey ? "Ukryj" : "Pokaż";

    /// <summary>Stan: działa na 127.0.0.1:port / wyłączona / błąd portu; liczba obsłużonych pytań i czas ostatniego.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Stan jest błędem (czerwony napis).</summary>
    public bool StatusIsError
    {
        get => _statusIsError;
        private set => SetProperty(ref _statusIsError, value);
    }

    /// <summary>Ostatni błąd modelu, bramy albo limitu czasu (przyczyna, bez treści pytania); pusty = nie było.</summary>
    public string LastError
    {
        get => _lastError;
        private set => SetProperty(ref _lastError, value);
    }

    /// <summary>Zdanie o komputerze, który liczy (inny komputer = dane z bazy idą po sieci; limit kontekstu).</summary>
    public string ComputeText
    {
        get => _computeText;
        private set => SetProperty(ref _computeText, value);
    }

    /// <summary>Nagłówek zwiniętej sekcji.</summary>
    public string Summary => _server?.IsRunning == true ? "działa, port " + _server.Port.ToString(CultureInfo.InvariantCulture)
        : StatusIsError ? "błąd — szczegóły po rozwinięciu"
        : "wyłączona";

    /// <summary>Adres wejścia, gdy działa (do kontroli bez klikania); inaczej null.</summary>
    public string? Url => _server?.IsRunning == true ? _server.LocalUrl : null;

    /// <summary>Wejście (do kontroli bez klikania i testów okna).</summary>
    internal CdeServer? Server => _server;

    /// <summary>Odświeża zdanie o komputerze liczącym (po zmianie „Gdzie liczyć”).</summary>
    public void RefreshComputeNote() => ComputeText = _computeNote() ?? "";

    /// <summary>Uzupełnia listę modeli po odświeżeniu modeli okna (wątek okna). Wybór zostaje, także gdy modelu chwilowo nie ma.</summary>
    public void SetLocalModels(IEnumerable<string> names)
    {
        var wanted = names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var exact = wanted.FirstOrDefault(n => n.Equals(_model, StringComparison.OrdinalIgnoreCase));
        _refreshingModels = true;
        try
        {
            if (_model.Length > 0 && exact is null)
            {
                wanted.Insert(0, _model); // wybrany model zostaje na liście, nawet gdy tamten komputer go teraz nie ma
            }

            for (var i = ModelChoices.Count - 1; i >= 1; i--)
            {
                ModelChoices.RemoveAt(i);
            }

            foreach (var name in wanted)
            {
                ModelChoices.Add(new CdeModelChoice(name, name));
            }
        }
        finally
        {
            _refreshingModels = false;
        }

        if (exact is not null && !exact.Equals(_model, StringComparison.Ordinal))
        {
            _model = exact; // ta sama pisownia co wartość na liście (SelectedValue porównuje dokładnie)
            _settings.CdeServiceModel = exact;
        }

        OnPropertyChanged(nameof(SelectedModel));
    }

    /// <summary>Włącza albo wyłącza wejście według ustawień (bez restartu okna). Wołane przy starcie i po każdej zmianie.</summary>
    public async Task ApplyAsync()
    {
        await _apply.WaitAsync();
        try
        {
            if (_closed)
            {
                return;
            }

            RefreshComputeNote();
            if (!_enabled)
            {
                await StopServerAsync();
                ShowStatus("Wyłączona. Strona CDE nie może pytać Amadeusza.", false);
                return;
            }

            var port = _portOverride ?? (TryPort(PortText, out var p) ? p : -1);
            var problem = port is < 0 or > 65535 || (_portOverride is null && port < 1024) ? "Port musi być liczbą 1024–65535."
                : port != 0 && (port == _settings.GatewayPort || port == _gatewayPort()) ? $"Port {port} zajmuje brama okna (kolejka modeli). Wybierz inny, np. {CdeServiceOptions.DefaultPort}."
                : null;
            if (problem is not null)
            {
                await StopServerAsync();
                ShowStatus("Zatrzymana: " + problem, true);
                return;
            }

            if (!EnsureKey())
            {
                await StopServerAsync();
                ShowStatus("Zatrzymana: brak klucza parowania (w kontroli bez klikania podaj --klucz-cde).", true);
                return;
            }

            var options = _complete(new CdeServiceOptions { Port = port, PairingKey = () => CdePairing.DecodeKey(_key) });
            if (_server is null)
            {
                var server = new CdeServer(options, _backend);
                try
                {
                    await server.StartAsync();
                }
                catch (GatewayException e)
                {
                    await server.DisposeAsync();
                    ShowStatus(e.Message + " Zmień port (i adres w ustawieniu CDE_AMADEUSZ_URL strony CDE).", true);
                    return;
                }

                server.Activity += (_, activity) => Application.Current?.Dispatcher.InvokeAsync(() => OnActivity(activity));
                _server = server;
            }
            else
            {
                try
                {
                    await _server.ApplyAsync(options);
                }
                catch (GatewayException e)
                {
                    await StopServerAsync();
                    ShowStatus(e.Message, true);
                    return;
                }
            }

            StatusIsError = false;
            Describe();
        }
        catch (Exception e)
        {
            // Nic nie znika po cichu: każdy inny błąd trafia do stanu sekcji (bez treści pytań — tu ich nie ma).
            await StopServerAsync();
            ShowStatus("Zatrzymana przez błąd: " + e.Message, true);
        }
        finally
        {
            _apply.Release();
            OnPropertyChanged(nameof(Summary));
        }
    }

    /// <summary>Zamyka port (zamknięcie okna); trwające pytania są przerywane od razu.</summary>
    public async Task StopAsync()
    {
        await _apply.WaitAsync();
        try
        {
            _closed = true;
            await StopServerAsync();
        }
        finally
        {
            _apply.Release();
        }
    }

    private async Task StopServerAsync()
    {
        var server = _server;
        _server = null;
        if (server is not null)
        {
            await server.DisposeAsync();
        }
    }

    /// <summary>Klucz parowania: zapisany albo — przy pierwszym włączeniu — nowy (zapisany zaszyfrowany kontem Windows).</summary>
    private bool EnsureKey()
    {
        if (_key is not null)
        {
            return true;
        }

        if (_keys.Save is null)
        {
            return false;
        }

        var key = CdePairing.EncodeKey(CdePairing.GenerateKey());
        _keys.Save(key);
        _key = key;
        OnPropertyChanged(nameof(KeyDisplay));
        return true;
    }

    private void CopyKey()
    {
        if (_key is not null)
        {
            Clipboard.SetText(_key);
        }
    }

    private void RegenerateKey()
    {
        if (_keys.Save is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            "Wygenerować nowy klucz parowania?\n\nStary przestanie działać od razu: strona CDE nie zapyta Amadeusza, dopóki na serwerze CDE nie wkleisz nowego klucza do CDE_AMADEUSZ_KLUCZ.",
            "Obsługa CDE", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        var key = CdePairing.EncodeKey(CdePairing.GenerateKey());
        _keys.Save(key);
        _key = key; // wejście czyta klucz przy każdym zapytaniu — działa od razu, bez restartu
        OnPropertyChanged(nameof(KeyDisplay));
    }

    private void ShowStatus(string text, bool isError)
    {
        StatusIsError = isError;
        StatusText = text;
        OnPropertyChanged(nameof(Summary));
    }

    private void OnActivity(CdeActivity activity)
    {
        Activity.Insert(0, activity.ToString());
        while (Activity.Count > 20)
        {
            Activity.RemoveAt(Activity.Count - 1);
        }

        if (activity.Error is { } error)
        {
            LastError = "Ostatni błąd (" + activity.At.ToLocalTime().ToString("HH:mm:ss", Pl) + ", HTTP " + activity.Status + "): " + error;
        }

        Describe();
    }

    private void Describe()
    {
        if (_server is not { IsRunning: true } server)
        {
            return;
        }

        var last = server.LastHandled is { } at ? ", ostatnie o " + at.ToLocalTime().ToString("HH:mm:ss", Pl) : "";
        StatusText = $"Działa na 127.0.0.1:{server.Port}; pytać może tylko program ze znanym kluczem parowania. Obsłużone pytania: {server.Handled}{last}.";
        OnPropertyChanged(nameof(Summary));
    }

    private static bool TryPort(string? text, out int port)
        => int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;
}
