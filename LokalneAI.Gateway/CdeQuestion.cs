using System.Text.Json;
using LokalneAI.Harness.Llm;

namespace LokalneAI.Gateway;

/// <summary>
/// Sprawdzone ciało <c>POST /lokalneai/cde/pytanie</c> (kontrakt w <c>docs/obsluga-cde.md</c>). Komunikaty błędów nie cytują
/// treści pól — tylko nazwę pola i co z nim nie tak (treść pytania i hasło nie mogą trafić do odpowiedzi błędu ani dziennika).
/// </summary>
internal sealed class CdeQuestion
{
    public const int MaxQuestionLength = 4000;
    public const int MaxHistoryMessages = 20;
    public const int MaxHistoryCharacters = 20000;
    public const int MaxAskerLength = 60;
    public const string NoPerson = "00000000-0000-0000-0000-000000000000";

    public string Question { get; private init; } = "";

    public CdeConnection Connection { get; private init; } = null!;

    /// <summary>UUID osoby pytającej; null = brak osoby w bazie.</summary>
    public string? Person { get; private init; }

    public IReadOnlyList<LlmMessage> History { get; private init; } = [];

    public string? Model { get; private init; }

    public string Asker { get; private init; } = "?";

    public TimeSpan? Timeout { get; private init; }

    /// <summary>Czyta i sprawdza zapytanie. Zwraca opis błędu dla <c>400 zle_zapytanie</c> albo null.</summary>
    public static string? TryParse(byte[] body, TimeSpan maxTimeout, out CdeQuestion? question)
    {
        question = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return "Zapytanie nie jest poprawnym JSON-em (UTF-8).";
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return "Zapytanie musi być obiektem JSON.";
            }

            if (!TryString(root, "pytanie", required: true, out var text, out var error))
            {
                return error;
            }

            text = text!.Trim();
            if (text.Length == 0)
            {
                return "Pole „pytanie” jest puste.";
            }

            if (text.Length > MaxQuestionLength)
            {
                return $"Pole „pytanie” jest za długie (najwyżej {MaxQuestionLength} znaków).";
            }

            var connectionError = ReadConnection(root, out var connection);
            if (connectionError is not null)
            {
                return connectionError;
            }

            string? person = null;
            if (root.TryGetProperty("osoba", out var osoba) && osoba.ValueKind != JsonValueKind.Null)
            {
                if (osoba.ValueKind != JsonValueKind.String || !Guid.TryParseExact(osoba.GetString()!.Trim(), "D", out var guid))
                {
                    return "Pole „osoba” musi być identyfikatorem UUID (people.person.id) albo null.";
                }

                person = guid == Guid.Empty ? null : guid.ToString("D");
            }

            var historyError = ReadHistory(root, out var history);
            if (historyError is not null)
            {
                return historyError;
            }

            if (!TryString(root, "model", required: false, out var model, out error))
            {
                return error;
            }

            if (!TryString(root, "pytajacy", required: false, out var asker, out error))
            {
                return error;
            }

            TimeSpan? timeout = null;
            if (root.TryGetProperty("limit_czasu_s", out var limit) && limit.ValueKind != JsonValueKind.Null)
            {
                if (limit.ValueKind != JsonValueKind.Number || !limit.TryGetDouble(out var seconds) || double.IsNaN(seconds) || seconds < 1)
                {
                    return "Pole „limit_czasu_s” musi być liczbą sekund (co najmniej 1).";
                }

                if (seconds > maxTimeout.TotalSeconds)
                {
                    return $"Pole „limit_czasu_s” może mieć najwyżej {maxTimeout.TotalSeconds:0} s.";
                }

                timeout = TimeSpan.FromSeconds(seconds);
            }

            question = new CdeQuestion
            {
                Question = text,
                Connection = connection!,
                Person = person,
                History = history,
                Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim(),
                Asker = CleanAsker(asker),
                Timeout = timeout,
            };
            return null;
        }
    }

    /// <summary>Etykieta do kolejki i podglądu: bez znaków sterujących, najwyżej <see cref="MaxAskerLength"/> znaków; brak = „?”.</summary>
    internal static string CleanAsker(string? asker)
    {
        var clean = new string((asker ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxAskerLength)
        {
            clean = clean[..MaxAskerLength];
        }

        return clean.Length == 0 ? "?" : clean;
    }

    private static string? ReadConnection(JsonElement root, out CdeConnection? connection)
    {
        connection = null;
        if (!root.TryGetProperty("polaczenie", out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return "Brak pola „polaczenie” (obiekt: host, port, baza, uzytkownik, haslo).";
        }

        if (!TryString(value, "host", required: true, out var host, out var error, prefix: "polaczenie.")
            || !TryString(value, "baza", required: true, out var database, out error, prefix: "polaczenie.")
            || !TryString(value, "uzytkownik", required: true, out var user, out error, prefix: "polaczenie.")
            || !TryString(value, "haslo", required: true, out var password, out error, prefix: "polaczenie."))
        {
            return error;
        }

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(database) || string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(password))
        {
            return "Pola „polaczenie.host”, „baza”, „uzytkownik” i „haslo” nie mogą być puste.";
        }

        // Jeden serwer po nazwie albo IP: bez listy hostów (przecinek), gniazda uniksowego i ścieżki (ukośniki) i białych znaków.
        host = host.Trim();
        if (host.Any(c => c is ',' or '/' or '\\' || char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return "Pole „polaczenie.host” musi być jedną nazwą albo adresem IP serwera (bez przecinków, ukośników i spacji).";
        }

        if (!value.TryGetProperty("port", out var portValue) || portValue.ValueKind != JsonValueKind.Number
            || !portValue.TryGetInt32(out var port) || port is < 1 or > 65535)
        {
            return "Pole „polaczenie.port” musi być liczbą całkowitą 1–65535.";
        }

        connection = new CdeConnection(host.Trim(), port, database.Trim(), user.Trim(), password);
        return null;
    }

    private static string? ReadHistory(JsonElement root, out IReadOnlyList<LlmMessage> history)
    {
        history = [];
        if (!root.TryGetProperty("historia", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return "Pole „historia” musi być tablicą wiadomości {\"rola\", \"tresc\"}.";
        }

        var messages = new List<LlmMessage>();
        var characters = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("rola", out var role) || role.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("tresc", out var content) || content.ValueKind != JsonValueKind.String)
            {
                return "Każda wiadomość w „historia” musi mieć pola „rola” (user albo assistant) i „tresc” (tekst).";
            }

            var roleText = role.GetString();
            if (roleText is not ("user" or "assistant"))
            {
                return "Pole „rola” w „historia” może mieć tylko wartość user albo assistant.";
            }

            var text = content.GetString() ?? "";
            characters += text.Length;
            messages.Add(new LlmMessage(roleText, text));
        }

        if (messages.Count > MaxHistoryMessages)
        {
            return $"Pole „historia” ma za dużo wiadomości (najwyżej {MaxHistoryMessages}).";
        }

        if (characters > MaxHistoryCharacters)
        {
            return $"Pole „historia” jest za długie (najwyżej {MaxHistoryCharacters} znaków razem).";
        }

        history = messages;
        return null;
    }

    private static bool TryString(JsonElement owner, string name, bool required, out string? value, out string? error, string prefix = "")
    {
        value = null;
        error = null;
        if (!owner.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                error = $"Brak pola „{prefix}{name}”.";
                return false;
            }

            return true;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            error = $"Pole „{prefix}{name}” musi być tekstem.";
            return false;
        }

        value = element.GetString();
        return true;
    }
}
