using System.Globalization;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace LokalneAI.Gateway;

/// <summary>
/// Ustawienia wejścia „obsługa CDE” (<see cref="CdeServer"/>). Serwer czyta je przy każdym zapytaniu, więc zmiana modelu
/// albo limitu działa od razu; zmianę portu wprowadza <see cref="CdeServer.ApplyAsync"/>.
/// </summary>
public sealed record CdeServiceOptions
{
    /// <summary>Domyślny port wejścia CDE (tylko 127.0.0.1).</summary>
    public const int DefaultPort = 11437;

    /// <summary>Port. 0 = dowolny wolny (testy, kontrola bez klikania).</summary>
    public int Port { get; init; } = DefaultPort;

    /// <summary>Ile pytań naraz; kolejne dostają 429 <c>zajete</c>.</summary>
    public int MaxParallel { get; init; } = 4;

    /// <summary>Folder profilu <c>cde</c> (wczytywany przy każdym pytaniu — świeża wiedza). Okno podaje <c>profile\cde</c> obok programu.</summary>
    public string ProfileFolder { get; init; } = "";

    /// <summary>
    /// Model, gdy zapytanie go nie podaje: model z sekcji „Obsługa CDE”, a gdy jej brak — model okna, jeśli jest lokalny.
    /// Null = nie ma takiego (np. w oknie wybrany jest model w chmurze); wtedy <see cref="FallbackModel"/>.
    /// </summary>
    public Func<string?>? DefaultModel { get; init; }

    /// <summary>Model lokalny „na wszelki wypadek”, gdy <see cref="DefaultModel"/> nic nie daje (używany tylko, jeśli jest na liście modeli).</summary>
    public string? FallbackModel { get; init; }

    /// <summary>
    /// Który komputer liczy (pole <c>liczyl</c>), np. nazwa tego PC albo komputera z „Gdzie liczyć”; wynik null = nie wiadomo
    /// (brama okna nie działa). Brak funkcji = nazwa tego komputera.
    /// </summary>
    public Func<string?>? ComputerName { get; init; }

    /// <summary>
    /// Klucz parowania (32 bajty) czytany przy każdym zapytaniu, więc „Wygeneruj nowy” działa od razu. Null albo wynik null =
    /// brak klucza: wejście nie wydaje wyzwań i odrzuca pytania (403).
    /// </summary>
    public Func<byte[]?>? PairingKey { get; init; }

    /// <summary>Wersja programu (pole <c>wersja</c> w <c>/lokalneai/cde/info</c>).</summary>
    public string Version { get; init; } = "?";

    /// <summary>Kontekst modelu; mniej niż 16 384 nie ma sensu (sam prompt profilu cde to kilka tysięcy tokenów).</summary>
    public int ContextLength { get; init; } = 16384;

    /// <summary>Temperatura modelu (profil może ją zmienić polem <c>temperatura</c>).</summary>
    public double Temperature { get; init; } = 0.1;

    /// <summary>Limit czasu, gdy zapytanie nie podaje <c>limit_czasu_s</c>.</summary>
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromSeconds(300);

    /// <summary>Największy dozwolony <c>limit_czasu_s</c>.</summary>
    public TimeSpan MaxTimeout { get; init; } = TimeSpan.FromSeconds(900);

    /// <summary>Największe ciało zapytania w bajtach (pytanie do 4000 znaków i historia do 20 000 znaków mieszczą się z zapasem).</summary>
    public long MaxRequestBytes { get; init; } = 256 * 1024;

    /// <summary>Dzisiejsza data dla notatki modelu (podmieniana w testach).</summary>
    public Func<DateTime> Today { get; init; } = () => DateTime.Today;
}

/// <summary>
/// Dane połączenia z bazą CDE przysłane w zapytaniu: poświadczenia użytkownika zalogowanego do CDE. Program nie trzyma ich
/// w żadnej strukturze po pytaniu (źródło połączeń jest zwalniane); kopie w pamięci znikają przy odśmiecaniu.
/// <see cref="ToString"/> nie pokazuje hasła.
/// </summary>
public sealed class CdeConnection
{
    /// <summary>Tworzy dane połączenia.</summary>
    public CdeConnection(string host, int port, string database, string user, string password)
    {
        Host = host;
        Port = port;
        Database = database;
        User = user;
        Password = password;
    }

    /// <summary>Serwer bazy (nazwa albo IP).</summary>
    public string Host { get; }

    /// <summary>Port serwera bazy.</summary>
    public int Port { get; }

    /// <summary>Nazwa bazy.</summary>
    public string Database { get; }

    /// <summary>Login (rola) użytkownika.</summary>
    public string User { get; }

    /// <summary>Hasło — tylko w pamięci; nigdy w komunikatach, dzienniku ani ustawieniach.</summary>
    public string Password { get; }

    /// <summary>
    /// Tekst połączenia dla Npgsql, zbudowany przez <see cref="NpgsqlConnectionStringBuilder"/> (nie sklejany), bez puli połączeń,
    /// z limitami czasu. Używaj go tylko przez źródło połączeń (<c>PostgresReadOnlyExecutor.CreateDataSource</c>) zwalniane po
    /// pytaniu: <c>new NpgsqlConnection(tekst)</c> zapamiętałby go z hasłem w statycznym słowniku Npgsql do końca procesu.
    /// </summary>
    public string BuildConnectionString(TimeSpan connectTimeout)
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Database = Database,
            Username = User,
            Password = Password,
            Pooling = false,
            Timeout = Math.Max(1, (int)connectTimeout.TotalSeconds),
            CommandTimeout = 30,
            ApplicationName = "LokalneAI obsluga CDE",
        };
        return builder.ConnectionString;
    }

    /// <summary>Usuwa hasło z tekstu (np. komunikatu błędu), na wszelki wypadek.</summary>
    public string Scrub(string? text)
    {
        var value = text ?? "";
        return Password.Length >= 4 ? value.Replace(Password, "***", StringComparison.Ordinal) : value;
    }

    /// <summary>„login@serwer:port/baza” — bez hasła.</summary>
    public override string ToString() => User + "@" + Host + ":" + Port.ToString(CultureInfo.InvariantCulture) + "/" + Database;
}

/// <summary>Wynik szybkiego sprawdzenia bazy przed uruchomieniem modelu.</summary>
/// <param name="Ok">Połączenie i <c>SELECT current_user</c> w transakcji READ ONLY się udały.</param>
/// <param name="Error">Komunikat po polsku, bez hasła; null, gdy <paramref name="Ok"/>.</param>
/// <param name="ServerUnreachable">True: serwer nie odpowiada (adres, sieć, wyłączony); false: serwer odmówił (hasło, rola, prawa).</param>
public sealed record CdeDatabaseCheck(bool Ok, string? Error, bool ServerUnreachable = false)
{
    /// <summary>Udane sprawdzenie.</summary>
    public static CdeDatabaseCheck Success { get; } = new(true, null);
}

/// <summary>Czego potrzebuje klient modelu dla jednego pytania.</summary>
/// <param name="Model">Nazwa modelu w Ollamie.</param>
/// <param name="ClientName">Nazwa w kolejce bramy, np. „CDE: login”.</param>
/// <param name="ContextLength">Kontekst modelu.</param>
/// <param name="Temperature">Temperatura.</param>
/// <param name="RequestTimeout">Limit czasu jednego wołania modelu.</param>
public sealed record CdeLlmSettings(string Model, string ClientName, int ContextLength, double Temperature, TimeSpan RequestTimeout);

/// <summary>
/// To, czego <see cref="CdeServer"/> potrzebuje od świata: lista modeli, sprawdzenie bazy, wykonawca SQL i klient modelu.
/// Gotowe: <see cref="CdeBackend"/> (brama okna i PostgreSQL); testy podstawiają atrapę.
/// </summary>
public interface ICdeBackend
{
    /// <summary>Modele dostępne tam, gdzie liczy okno (lista z <c>/api/tags</c> bramy). Serwer nie odpowiada: <see cref="LlmUnavailableException"/>.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken);

    /// <summary>Łączy się poświadczeniami z zapytania i wykonuje <c>SELECT current_user</c> w transakcji READ ONLY.</summary>
    Task<CdeDatabaseCheck> CheckDatabaseAsync(CdeConnection connection, CancellationToken cancellationToken);

    /// <summary>Wykonawca narzędzi SQL profilu cde (tylko do odczytu) na tych poświadczeniach.</summary>
    IToolExecutor CreateExecutor(CdeConnection connection);

    /// <summary>Klient modelu dla jednego pytania (serwer go zwalnia, jeśli jest <see cref="IDisposable"/>).</summary>
    ILlmClient CreateLlm(CdeLlmSettings settings);
}

/// <summary>
/// Zdarzenie wejścia CDE do okna i dziennika: tylko czas, etykieta pytającego, model, czas trwania i rodzaj wyniku.
/// Nigdy treść pytania, SQL, wyniki, hasło ani identyfikator osoby.
/// </summary>
/// <param name="At">Kiedy skończono.</param>
/// <param name="Asker">Etykieta pytającego z pola <c>pytajacy</c> (np. login CDE).</param>
/// <param name="Model">Model; null, gdy do modelu nie doszło.</param>
/// <param name="Duration">Czas obsługi.</param>
/// <param name="Outcome"><c>odpowiedz</c>, <c>pytanie</c>, <c>blad</c> albo kod błędu (<c>baza_odmowa</c>, <c>limit_czasu</c>…).</param>
/// <param name="Status">Kod HTTP odpowiedzi.</param>
public sealed record CdeActivity(DateTimeOffset At, string Asker, string? Model, TimeSpan Duration, string Outcome, int Status)
{
    /// <summary>
    /// Przyczyna błędu modelu, bramy albo limitu czasu (503, 504, 500) — tekst błędu klienta modelu albo bramy, bez treści
    /// pytania; null przy innych wynikach. Okno pokazuje ostatnią przyczynę administratorowi.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>Np. „14:05:12 · CDE: login · qwen3.5:9b · odpowiedz · 14,2 s”.</summary>
    public override string ToString()
        => At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " · CDE: " + Asker + (Model is null ? "" : " · " + Model)
           + " · " + Outcome + " · " + Duration.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo("pl-PL")) + " s";
}
