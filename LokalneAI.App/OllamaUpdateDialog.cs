using System.Windows;
using System.Windows.Controls;
using LokalneAI.Core.Ollama;

namespace LokalneAI.App;

/// <summary>Co pokazać w okienku o Ollamie.</summary>
/// <param name="Installed">Zainstalowana wersja (null = Ollama nie odpowiada).</param>
/// <param name="Approved">Wersja, z którą Amadeusz jest sprawdzony.</param>
/// <param name="Latest">Nowsze wydanie na GitHubie (null = brak albo pominięte).</param>
/// <param name="Changed">Zainstalowana wersja jest inna niż sprawdzona.</param>
public sealed record OllamaNotice(string? Installed, string Approved, OllamaRelease? Latest, bool Changed);

/// <summary>Wybór w okienku o Ollamie.</summary>
public enum OllamaChoice
{
    /// <summary>Zamknięte bez decyzji — przypomni przy następnym sprawdzeniu.</summary>
    Later,

    /// <summary>Amadeusz sprawdzony z zainstalowaną wersją — nie przypominaj o niej.</summary>
    Approve,

    /// <summary>Nie przypominaj o tym wydaniu z GitHuba.</summary>
    Skip,

    /// <summary>Otwórz stronę wydania (lista zmian, instalator).</summary>
    OpenRelease,
}

/// <summary>Okienko „należy zaktualizować Ollamę i wprowadzić niezbędne poprawki do Amadeusza”.</summary>
internal static class OllamaUpdateDialog
{
    public static OllamaChoice Show(Window? owner, OllamaNotice notice)
    {
        var text = new List<string>();
        if (notice.Latest is { } latest)
        {
            text.Add($"Jest nowa Ollama {latest.Version} (zainstalowana: {notice.Installed ?? "?"}). Amadeusz jest sprawdzony z Ollamą {notice.Approved}.");
            text.Add("Należy zaktualizować Ollamę i wprowadzić niezbędne poprawki do Amadeusza:");
            text.Add("1. Najpierw kopia działającego instalatora na serwerze biura: narzedzia\\kopia_ollamy.ps1 (skrypt przygotuje plik i powie, gdzie go położyć).");
            text.Add("2. Zaktualizuj Ollamę (ikona Ollamy w zasobniku albo instalator ze strony wydania).");
            text.Add("3. Sprawdź Amadeusza: testy (dotnet test), kontrola bez klikania, czat, Code, podagenci; popraw, co się zmieniło.");
            text.Add("4. Kliknij „Sprawdzone — działa”, gdy wszystko gra.");
        }

        if (notice.Changed)
        {
            text.Add($"Zainstalowana Ollama to {notice.Installed}, a Amadeusz był sprawdzany z {notice.Approved} (Ollama aktualizuje się też sama). "
                + "Sprawdź Amadeusza z tą wersją i wprowadź niezbędne poprawki; jeśli coś przestało działać, wróć do instalatora z kopii na serwerze.");
        }

        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (var line in text)
        {
            panel.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        }

        var choice = OllamaChoice.Later;
        var window = new Window
        {
            Title = notice.Latest is null ? "Ollama zmieniła wersję" : "Nowa wersja Ollamy",
            Content = panel,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = owner is null,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 13,
        };

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        void Add(string label, OllamaChoice result, string tip)
        {
            var button = new Button { Content = label, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0), ToolTip = tip };
            button.Click += (_, _) =>
            {
                choice = result;
                window.DialogResult = true;
            };
            buttons.Children.Add(button);
        }

        if (notice.Latest is not null)
        {
            Add("Strona wydania", OllamaChoice.OpenRelease, "Lista zmian i instalator na GitHubie");
            Add($"Nie przypominaj o {notice.Latest.Version}", OllamaChoice.Skip, "Następne okienko dopiero przy nowszej wersji");
        }

        if (notice.Changed && notice.Installed is not null)
        {
            Add("Sprawdzone — działa", OllamaChoice.Approve, $"Amadeusz sprawdzony z Ollamą {notice.Installed}");
        }

        var later = new Button { Content = "Później", IsCancel = true, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(later);
        panel.Children.Add(buttons);
        window.ShowDialog();
        return choice;
    }
}
