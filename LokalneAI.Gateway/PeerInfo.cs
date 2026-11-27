using System.Text.Json;
using System.Text.Json.Serialization;

namespace LokalneAI.Gateway;

/// <summary>Jak brama przedstawia się innym (<c>GET /lokalneai/info</c> i odpowiedź na wyszukiwanie w sieci).</summary>
public sealed class PeerInfo
{
    /// <summary>Zawsze „LokalneAI” — po tym klient poznaje, że po drugiej stronie jest brama, a nie inny program.</summary>
    [JsonPropertyName("program")]
    public string Program { get; set; } = "LokalneAI";

    /// <summary>Nazwa komputera.</summary>
    [JsonPropertyName("komputer")]
    public string Computer { get; set; } = "";

    /// <summary>Wersja programu.</summary>
    [JsonPropertyName("wersja")]
    public string Version { get; set; } = "";

    /// <summary>Port bramy.</summary>
    [JsonPropertyName("port")]
    public int Port { get; set; }

    /// <summary>Czy przyjmuje zapytania z innych komputerów.</summary>
    [JsonPropertyName("udostepnia")]
    public bool Sharing { get; set; }

    /// <summary>Karta graficzna, np. „NVIDIA GeForce RTX 4090, 24 GB”.</summary>
    [JsonPropertyName("karta")]
    public string? Gpu { get; set; }

    /// <summary>Temperatura karty, która liczy (°C); null = nieznana (np. brama starszej wersji albo brak karty NVIDIA).</summary>
    [JsonPropertyName("temperatura")]
    public int? Temperature { get; set; }

    /// <summary>Ile zapytań teraz liczy.</summary>
    [JsonPropertyName("liczy")]
    public int Running { get; set; }

    /// <summary>Ile zapytań czeka.</summary>
    [JsonPropertyName("czeka")]
    public int Waiting { get; set; }

    /// <summary>Największy kontekst dla innych komputerów.</summary>
    [JsonPropertyName("maks_kontekst")]
    public int MaxContext { get; set; }

    /// <summary>Przyjmuje inne komputery szyfrowanym połączeniem (HTTPS); false = brama starszej wersji albo nie udostępnia.</summary>
    [JsonPropertyName("szyfrowanie")]
    public bool Secure { get; set; }

    /// <summary>Odcisk SHA-256 certyfikatu bramy (do porównania z tym, co zapamiętał klient); null = nie udostępnia.</summary>
    [JsonPropertyName("odcisk")]
    public string? Fingerprint { get; set; }

    /// <summary>Wpuszcza inne komputery tylko z hasłem gościa.</summary>
    [JsonPropertyName("haslo")]
    public bool PasswordRequired { get; set; }

    /// <summary>Pamięć karty graficznej w GB (miara wydajności do szybkiej oceny); null = nieznana.</summary>
    [JsonPropertyName("pamiec_karty_gb")]
    public double? VramGb { get; set; }

    /// <summary>
    /// Zmierzona szybkość pisania modelu na tym komputerze (tokeny na sekundę, średnia z ostatnich odpowiedzi); null = jeszcze nic
    /// nie liczył albo opis bez szczegółów (jak <see cref="DefaultModel"/>).
    /// </summary>
    [JsonPropertyName("tokeny_na_s")]
    public double? Speed { get; set; }

    /// <summary>Ile zapytań naraz liczy ten komputer (gniazda Ollamy); brama starszej wersji = 1.</summary>
    [JsonPropertyName("gniazda")]
    public int Slots { get; set; } = 1;

    /// <summary>Od ilu sekund liczy najstarsze z liczonych zapytań; 0 = nic nie liczy.</summary>
    [JsonPropertyName("liczy_od_s")]
    public int BusySeconds { get; set; }

    /// <summary>
    /// Model domyślny tego komputera (liczy zapytania z modelem <see cref="GatewayModels.DefaultAlias"/>); null = dobierany z listy
    /// pytającego. Szczegół: brama podaje go tylko temu PC i komputerom z hasłem gościa (bez hasła i w wyszukiwaniu UDP — null).
    /// </summary>
    [JsonPropertyName("model_domyslny")]
    public string? DefaultModel { get; set; }

    /// <summary>Modele, które wolno liczyć innym komputerom; null = wszystkie zainstalowane albo opis bez szczegółów (jak <see cref="DefaultModel"/>).</summary>
    [JsonPropertyName("modele")]
    public List<string>? Models { get; set; }

    /// <summary>Modele wczytane teraz do pamięci karty (odpowiedź bez czekania na wczytanie); null = nieznane albo opis bez szczegółów (jak <see cref="DefaultModel"/>).</summary>
    [JsonPropertyName("wczytane")]
    public List<string>? Loaded { get; set; }

    /// <summary>Wszystkie gniazda zajęte albo ktoś czeka — nowe zapytanie poczeka w kolejce.</summary>
    [JsonIgnore]
    public bool IsBusy => Running + Waiting >= Math.Max(1, Slots);

    /// <summary>Do okna: „wolny” albo „zajęty (liczy 1, czeka 0, od 42 s)”.</summary>
    [JsonIgnore]
    public string BusyText => IsBusy ? $"zajęty (liczy {Running}, czeka {Waiting}" + (BusySeconds > 0 ? $", od {BusySeconds} s)" : ")") : "wolny";

    /// <summary>Adres, pod którym znaleziono bramę (uzupełnia wyszukiwanie; nie idzie przez sieć).</summary>
    [JsonIgnore]
    public string? Address { get; set; }

    /// <summary>Adres bramy do ustawień, np. <c>https://10.0.0.50:11435</c> (<c>http://</c> tylko u bram starszej wersji).</summary>
    [JsonIgnore]
    public string Url => (Secure ? "https://" : "http://") + (Address ?? Computer) + ":" + Port;

    /// <summary>Do listy znalezionych komputerów: opis i adres.</summary>
    [JsonIgnore]
    public string Summary => Describe() + " · " + (Address ?? Computer) + ":" + Port;

    /// <summary>Jedna linia do okna: „PC-ODS12 · RTX 4090, 24 GB · liczy 1, czeka 0”.</summary>
    public string Describe()
    {
        var gpu = string.IsNullOrWhiteSpace(Gpu) ? "karta nieznana" : Gpu;
        return $"{Computer} · {gpu} · liczy {Running}, czeka {Waiting}";
    }

    internal static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Największy opis bramy, jaki czyta <see cref="Parse"/> (znaki); dłuższy to nie brama LokalneAI.</summary>
    public const int MaxJsonLength = 64 * 1024;

    /// <summary>Najwięcej modeli dozwolonych w opisie bramy (<see cref="Models"/>).</summary>
    public const int MaxModels = 32;

    /// <summary>Najwięcej modeli wczytanych w opisie bramy (<see cref="Loaded"/>).</summary>
    public const int MaxLoaded = 8;

    /// <summary>
    /// Czyta odpowiedź bramy; null, gdy to nie jest brama LokalneAI. Opis przychodzi z innego komputera, więc jest porządkowany:
    /// teksty bez znaków sterujących i przycięte (nazwa komputera do 63 znaków), listy modeli do <see cref="MaxModels"/>
    /// i <see cref="MaxLoaded"/> nazw, liczby w rozsądnych granicach (ujemne = 0).
    /// </summary>
    public static PeerInfo? Parse(string json)
    {
        if (json is null || json.Length > MaxJsonLength)
        {
            return null;
        }

        try
        {
            var info = JsonSerializer.Deserialize<PeerInfo>(json, Json);
            if (info is null || info.Program != "LokalneAI")
            {
                return null;
            }

            info.Tidy();
            return info.Computer.Length > 0 ? info : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Tekst z innego komputera: bez znaków sterujących (nowe linie w dzienniku i oknie), przycięty do <paramref name="max"/> znaków.</summary>
    internal static string Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var clean = text.Any(char.IsControl) ? new string(text.Where(c => !char.IsControl(c)).ToArray()) : text;
        clean = clean.Trim();
        return clean.Length > max ? clean[..max] : clean;
    }

    private static string? CleanOrNull(string? text, int max) => Clean(text, max) is { Length: > 0 } clean ? clean : null;

    private static List<string>? CleanList(List<string>? names, int max)
        => names?.Select(n => Clean(n, 120)).Where(n => n.Length > 0).Take(max).ToList();

    private void Tidy()
    {
        Computer = Clean(Computer, 63);
        Version = Clean(Version, 32);
        Gpu = CleanOrNull(Gpu, 120);
        Fingerprint = CleanOrNull(Fingerprint, 128);
        DefaultModel = CleanOrNull(DefaultModel, 120);
        Models = CleanList(Models, MaxModels);
        Loaded = CleanList(Loaded, MaxLoaded);
        Port = Math.Clamp(Port, 0, 65535);
        Running = Math.Clamp(Running, 0, 10_000);
        Waiting = Math.Clamp(Waiting, 0, 10_000);
        Slots = Math.Clamp(Slots, 1, 64);
        BusySeconds = Math.Max(0, BusySeconds);
        MaxContext = Math.Max(0, MaxContext);
        Temperature = Temperature is >= -50 and <= 200 ? Temperature : null;
        VramGb = VramGb is > 0 and <= 4096 ? VramGb : null;
        Speed = Speed is >= 0 and <= 100_000 ? Speed : null;
    }

    /// <summary>JSON do wysłania.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>Nagłówki HTTP, którymi brama i biblioteka opisują zapytanie. Wartości są kodowane jak w adresie (%C5%82).</summary>
public static class GatewayHeaders
{
    /// <summary>Program, który pyta, np. „Czat”, „Code: tekla”, „Tekla”.</summary>
    public const string Program = "X-LokalneAI-Program";

    /// <summary>Komputer, z którego przyszło zapytanie (ustawia brama, która je przekazuje).</summary>
    public const string Computer = "X-LokalneAI-Komputer";

    /// <summary>„1” = zapytanie przekazała już inna brama; nie przekazywać dalej (bez pętli).</summary>
    public const string Forwarded = "X-LokalneAI-Przekazane";

    /// <summary>
    /// Hasło gościa komputera, do którego idzie zapytanie (zakodowane jak w adresie, bo bywa z polskimi literami). Tylko po HTTPS;
    /// brama przyjmuje też <c>Authorization: Bearer hasło</c>. Brama nie przekazuje tego nagłówka dalej.
    /// </summary>
    public const string Password = "X-LokalneAI-Haslo";

    /// <summary>
    /// W odpowiedzi bramy: komputer, który policzył zapytanie (zakodowany jak w adresie). Przy kilku komputerach na liście
    /// „Gdzie liczyć” to nie zawsze komputer główny — zajęty główny zastępuje wolny.
    /// </summary>
    public const string ComputedBy = "X-LokalneAI-Liczyl";

    /// <summary>
    /// W odpowiedzi na <c>GET /lokalneai/info</c> z hasłem gościa: „1” = hasło przyjęte (opis ze szczegółami: modele, szybkość),
    /// „0” = hasło złe albo przerwa po złych hasłach (opis podstawowy). Bez hasła w zapytaniu nagłówka nie ma.
    /// </summary>
    public const string GuestAccepted = "X-LokalneAI-Gosc";

    /// <summary>Koduje wartość nagłówka (polskie litery).</summary>
    public static string Encode(string value) => Uri.EscapeDataString(value);

    /// <summary>Odkodowuje wartość nagłówka (bez znaków sterujących, najwyżej 80 znaków); null albo pusta = null.</summary>
    public static string? Decode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            // Wartość przychodzi także od innych komputerów: bez znaków sterujących (nowa linia w kolejce i dzienniku), do 80 znaków.
            return PeerInfo.Clean(Uri.UnescapeDataString(value.Trim()), 80) is { Length: > 0 } text ? text : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }
}
