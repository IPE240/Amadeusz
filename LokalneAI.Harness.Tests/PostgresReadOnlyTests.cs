using LokalneAI.Harness.Postgres;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace LokalneAI.Harness.Tests;

/// <summary>
/// <see cref="PostgresReadOnlyExecutor"/> bez bazy: tekst połączenia albo źródło połączeń (<see cref="PostgresReadOnlyOptions.DataSource"/>,
/// hasło nie zostaje w statycznym słowniku Npgsql). Nic tu nie łączy się z serwerem.
/// </summary>
public class PostgresReadOnlyTests
{
    private static string Connection()
        => new NpgsqlConnectionStringBuilder { Host = "serwer", Database = "baza", Username = "czytelnik", Password = "nie-" + "prawdziwe" }.ConnectionString;

    [Fact]
    public void BezPolaczeniaIZrodla_Wyjatek()
    {
        Assert.Throws<ArgumentException>(() => new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions()));
        Assert.Throws<ArgumentNullException>(() => new PostgresReadOnlyExecutor(null));
        Assert.Throws<ArgumentException>(() => PostgresReadOnlyExecutor.CreateDataSource(" ", TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void TekstPolaczenia_DzialaJakDawniej()
    {
        var executor = new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions { ConnectionString = Connection() });
        Assert.NotNull(executor);
    }

    [Fact]
    public void ZrodloPolaczen_TylkoDoOdczytuZLimitemCzasu()
    {
        using var source = PostgresReadOnlyExecutor.CreateDataSource(Connection(), TimeSpan.FromSeconds(7));
        var settings = new NpgsqlConnectionStringBuilder(source.ConnectionString);
        Assert.Contains("default_transaction_read_only=on", settings.Options);
        Assert.Contains("statement_timeout=7000", settings.Options);
        Assert.Equal("serwer", settings.Host);
    }

    [Fact]
    public async Task ZrodloPolaczen_ZapisOdrzuconyPrzedBaza()
    {
        // Źródło wskazuje serwer, którego nie ma — SqlGuard odrzuca zapis, zanim cokolwiek się połączy.
        using var source = PostgresReadOnlyExecutor.CreateDataSource(Connection(), TimeSpan.FromSeconds(15));
        var executor = new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions { DataSource = source });
        var call = new ToolCall(null, Paths.Json("{\"sql\":\"DELETE FROM project.project\"}"), 1, 1);
        var result = await executor.ExecuteAsync(call, CancellationToken.None);
        Assert.False(result.Success);
    }
}
