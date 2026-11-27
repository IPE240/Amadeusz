namespace LokalneAI.Gateway;

/// <summary>
/// Ustawienia bramy. Brama czyta je przy każdym zapytaniu, więc zmiana celu albo limitów działa od razu.
/// Port i udostępnianie w sieci zmienia <see cref="GatewayServer.ApplyAsync"/> (ponowne otwarcie portu).
/// </summary>
public sealed record GatewayOptions
{
    /// <summary>Port bramy, ten sam na każdym komputerze biura.</summary>
    public const int DefaultPort = 11435;

    /// <summary>Port UDP, na którym brama odpowiada na „kto udostępnia model?”.</summary>
    public const int DefaultDiscoveryPort = 11436;

    /// <summary>Port bramy. 0 = dowolny wolny (kontrola bez klikania).</summary>
    public int Port { get; init; } = DefaultPort;

    /// <summary>Port UDP do wyszukiwania komputerów. 0 = bez odpowiadania.</summary>
    public int DiscoveryPort { get; init; } = DefaultDiscoveryPort;

    /// <summary>Ollama na tym komputerze.</summary>
    public string OllamaUrl { get; init; } = "http://127.0.0.1:11434";

    /// <summary>
    /// Brama innego komputera, na którym mają liczyć programy z tego PC, np. <c>https://PC-ODS12:11435</c>.
    /// Null albo pusty = liczy ten komputer.
    /// </summary>
    public string? RemoteUrl { get; init; }

    /// <summary>Nazwa komputera z <see cref="RemoteUrl"/> do komunikatów (z jego <c>/lokalneai/info</c>).</summary>
    public string? RemoteName { get; init; }

    /// <summary>
    /// Przyjmuj zapytania z innych komputerów z tej samej podsieci (HTTPS na adresach sieci lokalnej, z hasłem gościa).
    /// Wyłączone: port słucha tylko na 127.0.0.1.
    /// </summary>
    public bool ShareOnLan { get; init; }

    /// <summary>Ile zapytań naraz idzie do Ollamy tego PC. Powinno odpowiadać <c>OLLAMA_NUM_PARALLEL</c> (domyślnie 1).</summary>
    public int Parallel { get; init; } = 1;

    /// <summary>
    /// Kontekst tego komputera (<c>num_ctx</c>): największy, jaki mogą zamówić inne komputery (większy dostaje błąd, nie obcięcie),
    /// i stały kontekst zapytań z modelem domyślnym (<see cref="GatewayModels.DefaultAlias"/>) — jeden rozmiar, żeby Ollama nie
    /// przeładowywała modelu.
    /// </summary>
    public int MaxContextForOthers { get; init; } = 16384;

    /// <summary>
    /// Model domyślny tego komputera: liczy zapytania z modelem <see cref="GatewayModels.DefaultAlias"/>. Null = pierwszy z modeli,
    /// które woli pytający (nagłówek <see cref="GatewayModels.PreferredHeader"/>), jaki jest w Ollamie; bez nich model już wczytany.
    /// </summary>
    public string? PreferredModel { get; init; }

    /// <summary>
    /// Modele, które wolno liczyć innym komputerom: dokładne nazwy z Ollamy (<see cref="GatewayModels.Exact"/> — <c>bielik</c> to
    /// <c>bielik:latest</c>, ale nie <c>bielik:11b</c>). Pusta = wszystkie. Model domyślny jest dozwolony zawsze. Z niepustą listą
    /// goście widzą na listach modeli (<c>/api/tags</c>, <c>/api/ps</c>, <c>/v1/models</c>) i w <c>/api/show</c> tylko te modele.
    /// </summary>
    public IReadOnlyList<string> AllowedModels { get; init; } = [];

    /// <summary>
    /// Inne komputery zaznaczone na liście „Gdzie liczyć” (poza <see cref="RemoteUrl"/>): gdy komputer główny jest zajęty, zapytanie
    /// z tego PC idzie do wolnego z nich, który je obsłuży (model, pamięć karty, kontekst). Pusta = tylko komputer główny.
    /// </summary>
    public IReadOnlyList<ComputeTarget> Targets { get; init; } = [];

    /// <summary>Gdy liczy inny komputer (<see cref="RemoteUrl"/>): ten PC też może liczyć zamiast zajętego głównego.</summary>
    public bool UseThisComputer { get; init; } = true;

    /// <summary>
    /// Po ilu sekundach liczenia komputer główny uchodzi za zajęty długim zadaniem: krócej — zapytanie czeka na niego (model jest
    /// tam w pamięci), dłużej — idzie do wolnego komputera, choćby musiał dopiero wczytać model.
    /// </summary>
    public int BusyAfterSeconds { get; init; } = 5;

    /// <summary>Jak długo model zostaje w pamięci karty po zapytaniu z innego komputera (zamiast wartości od klienta).</summary>
    public string KeepAliveForOthers { get; init; } = "5m";

    /// <summary>Ile zapytań z innych komputerów może czekać naraz. Następne dostają „kolejka pełna”.</summary>
    public int MaxWaitingFromOthers { get; init; } = 8;

    /// <summary>Po ilu sekundach czekania zapytanie z innego komputera przestaje ustępować zapytaniom z tego PC.</summary>
    public int OthersYieldSeconds { get; init; } = 60;

    /// <summary>Największe zapytanie (bajty). Zwykły prompt to kilkadziesiąt kB.</summary>
    public int MaxRequestBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// Najdłuższa odpowiedź (tokeny) dla zapytań z innych komputerów: <c>options.num_predict</c> w <c>/api/chat</c>
    /// i <c>/api/generate</c>, <c>max_tokens</c> (i <c>max_completion_tokens</c>, gdy jest) w <c>/v1/chat/completions</c>
    /// i <c>/v1/completions</c>. Brak pola, 0, wartość ujemna („bez końca”) albo większa = ta wartość. 0 = bez limitu.
    /// </summary>
    public int MaxPredictForOthers { get; init; } = 4096;

    /// <summary>
    /// Najdłuższy czas liczenia jednego zapytania z innego komputera (od wyjścia z kolejki). Potem brama przerywa je jak
    /// „Odrzuć”: 503 z opisem albo zerwane połączenie, gdy odpowiedź już płynęła. <see cref="TimeSpan.Zero"/> = bez limitu.
    /// </summary>
    public TimeSpan GuestRequestTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Ile połączeń naraz przyjmuje port dla innych komputerów (HTTPS); następne brama zamyka od razu, jeszcze przed
    /// szyfrowaniem. Port dla programów z tego PC (127.0.0.1) nie ma tego limitu.
    /// </summary>
    public int MaxGuestConnections { get; init; } = 64;

    /// <summary>
    /// Sprawdzenie, czy Ollama tego PC jest dostępna z sieci z pominięciem bramy: zwraca opis problemu albo null. Brama woła je
    /// przed otwarciem portu dla innych komputerów i przy problemie nie udostępnia (<see cref="GatewayServer.OllamaExposureProblem"/>).
    /// Null = <see cref="OllamaExposure.CheckAsync(string?, CancellationToken)"/> na prawdziwym środowisku, a z podstawioną Ollamą
    /// (<see cref="UpstreamHandler"/>) — bez sprawdzania. Testy podstawiają własne.
    /// </summary>
    public Func<CancellationToken, Task<string?>>? OllamaExposureCheck { get; init; }

    /// <summary>Nazwa tego komputera, którą widzą inni.</summary>
    public string MachineName { get; init; } = Environment.MachineName;

    /// <summary>Opis karty graficznej do <c>/lokalneai/info</c>, np. „NVIDIA GeForce RTX 4060, 8 GB”.</summary>
    public string? GpuDescription { get; init; }

    /// <summary>Odczyt temperatury karty (°C) do <c>/lokalneai/info</c> — dla wykresu na pasku innych komputerów; null = brak.</summary>
    public Func<int?>? ReadTemperature { get; init; }

    /// <summary>Wersja programu do <c>/lokalneai/info</c>.</summary>
    public string Version { get; init; } = typeof(GatewayOptions).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>
    /// Tylko do prób na jednym komputerze: drugi port na 127.0.0.1 (HTTPS, <see cref="GatewayServer.LanUrl"/>; <see cref="Port"/> + 1,
    /// przy porcie 0 dowolny) gra „sieć” — zapytania przez niego są traktowane jak z innego PC w podsieci (hasło gościa, limity),
    /// bez okna zapory Windows.
    /// </summary>
    public bool LoopbackCountsAsLan { get; init; }

    /// <summary>
    /// Hasło, na które ten komputer wpuszcza gości (inne komputery). Bez hasła brama nie udostępnia w sieci, nawet przy
    /// <see cref="ShareOnLan"/>. Program bierze je z Menedżera poświadczeń Windows.
    /// </summary>
    public string? GuestPassword { get; init; }

    /// <summary>Certyfikat do HTTPS dla innych komputerów (<see cref="GatewayCertificate.LoadOrCreate"/>); null = tymczasowy, tylko w pamięci.</summary>
    public System.Security.Cryptography.X509Certificates.X509Certificate2? Certificate { get; init; }

    /// <summary>
    /// Połączenia z bramami innych komputerów (przypięte certyfikaty, hasła gościa) przy liczeniu gdzie indziej. Null = odciski
    /// tylko w pamięci, zapamiętywane przy pierwszym połączeniu, i bez hasła. Ustawiane raz, przy tworzeniu bramy.
    /// </summary>
    public GatewayTrust? Trust { get; init; }

    /// <summary>Podmiana HTTP do Ollamy i innych bram (testy). Null = zwykłe połączenie.</summary>
    public HttpMessageHandler? UpstreamHandler { get; init; }

    /// <summary>Liczy inny komputer (ustawiony <see cref="RemoteUrl"/>).</summary>
    public bool IsRemote => !string.IsNullOrWhiteSpace(RemoteUrl);
}
