using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using LokalneAI.Core.Storage;
using LokalneAI.Gateway;

namespace LokalneAI.App;

/// <summary>Pozycja listy „Model do obsługi CDE”: pusta wartość = ten sam model co w oknie.</summary>
public sealed record CdeModelChoice(string Value, string Label);

/// <summary>
/// Ustawienia → „Obsługa CDE”: wejście HTTP tylko na 127.0.0.1, przez które strona CDE na tym komputerze zadaje pytania
/// harnessowi z profilem cde (<see cref="CdeServer"/>). Domyślnie wyłączone. Okno pokazuje tylko stan i liczniki — bez treści
/// pytań, odpowiedzi i haseł.
/// </summary>
public sealed class CdeServiceViewModel : ObservableObject
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly Func<CdeServiceOptions, CdeServiceOptions> _complete;
    private readonly ICdeBackend _backend;
    private readonly SemaphoreSlim _apply = new(1, 1);
    private readonly int? _portOverride;
    private CdeServer? _server;
    private bool _enabled;
    private string _portText;
    private string _model;
    private string _statusText = "Wyłączona.";
    private bool _statusIsError;
    private bool _closed;

    /// <summary>
    /// Tworzy sekcję. <paramref name="complete"/> uzupełnia ustawienia wejścia o to, co wie okno (model okna, komputer,
    /// folder profili); <paramref name="backend"/> łączy z bramą okna i bazą. <paramref name="enabledOverride"/> i
    /// <paramref name="portOverride"/> — kontrola bez klikania (bez zapisu ustawień).
    /// </summary>
    public CdeServiceViewModel(AppSettings settings, Action save, Func<CdeServiceOptions, CdeServiceOptions> complete, ICdeBackend backend,
        bool? enabledOverride = null, int? portOverride = null)
    {
        _settings = settings;
        _save = save;
        _complete = complete;
        _backend = backend;
        _portOverride = portOverride;
        _enabled = enabledOverride ?? settings.CdeServiceEnabled;
        _portText = (portOverride ?? settings.CdeServicePort).ToString(CultureInfo.InvariantCulture);
        _model = settings.CdeServiceModel ?? "";
        ModelChoices.Add(new CdeModelChoice("", "ten sam co w oknie"));
        if (_model.Length > 0)
        {
            ModelChoices.Add(new CdeModelChoice(_model, _model));
        }
    }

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

    /// <summary>Port wejścia (domyślnie 11437, tylko 127.0.0.1).</summary>
    public string PortText
    {
        get => _portText;
        set
        {
            if (SetProperty(ref _portText, value) && TryPort(value, out var port) && port != _settings.CdeServicePort)
            {
                _settings.CdeServicePort = port;
                _save();
                _ = ApplyAsync();
            }
        }
    }

    /// <summary>Model do obsługi CDE; pusty = ten sam co w oknie (jeśli w oknie jest model w chmurze — model zapasowy).</summary>
    public string SelectedModel
    {
        get => _model;
        set
        {
            if (SetProperty(ref _model, value ?? ""))
            {
                _settings.CdeServiceModel = _model.Length == 0 ? null : _model;
                _save();
                _ = ApplyAsync();
            }
        }
    }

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

    /// <summary>Nagłówek zwiniętej sekcji.</summary>
    public string Summary => _server?.IsRunning == true ? "działa, port " + _server.Port.ToString(CultureInfo.InvariantCulture)
        : StatusIsError ? "błąd — szczegóły po rozwinięciu"
        : "wyłączona";

    /// <summary>Adres wejścia, gdy działa (do kontroli bez klikania); inaczej null.</summary>
    public string? Url => _server?.IsRunning == true ? _server.LocalUrl : null;

    /// <summary>Wejście (do kontroli bez klikania i testów okna).</summary>
    internal CdeServer? Server => _server;

    /// <summary>Uzupełnia listę modeli po odświeżeniu modeli okna (wątek okna).</summary>
    public void SetLocalModels(IEnumerable<string> names)
    {
        var keep = _model;
        var wanted = names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (keep.Length > 0 && !wanted.Contains(keep, StringComparer.OrdinalIgnoreCase))
        {
            wanted.Insert(0, keep); // wybrany model zostaje na liście, nawet gdy tamten komputer go teraz nie ma
        }

        for (var i = ModelChoices.Count - 1; i >= 1; i--)
        {
            ModelChoices.RemoveAt(i);
        }

        foreach (var name in wanted)
        {
            ModelChoices.Add(new CdeModelChoice(name, name));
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

            if (!_enabled)
            {
                if (_server is not null)
                {
                    await _server.DisposeAsync();
                    _server = null;
                }

                StatusIsError = false;
                StatusText = "Wyłączona. Strona CDE nie może pytać Amadeusza.";
                return;
            }

            if (!TryPort(PortText, out var port))
            {
                StatusIsError = true;
                StatusText = "Port musi być liczbą 1024–65535.";
                return;
            }

            var options = _complete(new CdeServiceOptions { Port = _portOverride ?? port });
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
                    StatusIsError = true;
                    StatusText = e.Message + " Zmień port (i adres w ustawieniu CDE_AMADEUSZ_URL strony CDE).";
                    return;
                }

                server.Activity += (_, activity) => Application.Current?.Dispatcher.InvokeAsync(() => OnActivity(activity));
                _server = server;
            }
            else
            {
                await _server.ApplyAsync(options);
            }

            StatusIsError = false;
            Describe();
        }
        catch (GatewayException e)
        {
            StatusIsError = true;
            StatusText = e.Message;
            _server = null;
        }
        finally
        {
            _apply.Release();
            OnPropertyChanged(nameof(Summary));
        }
    }

    /// <summary>Zamyka port (zamknięcie okna).</summary>
    public async Task StopAsync()
    {
        await _apply.WaitAsync();
        try
        {
            _closed = true;
            if (_server is not null)
            {
                await _server.DisposeAsync();
                _server = null;
            }
        }
        finally
        {
            _apply.Release();
        }
    }

    private void OnActivity(CdeActivity activity)
    {
        Activity.Insert(0, activity.ToString());
        while (Activity.Count > 20)
        {
            Activity.RemoveAt(Activity.Count - 1);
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
        StatusText = $"Działa na 127.0.0.1:{server.Port} (tylko ten komputer). Obsłużone pytania: {server.Handled}{last}.";
        OnPropertyChanged(nameof(Summary));
    }

    private static bool TryPort(string? text, out int port)
        => int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;
}
