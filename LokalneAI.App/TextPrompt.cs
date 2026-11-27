using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LokalneAI.App;

/// <summary>
/// Małe okna: jedno pole tekstowe (np. nowa nazwa rozmowy albo grupy), hasło, potwierdzenie odcisku certyfikatu innego komputera
/// i sekret do przekazania (wylosowane hasło gościa).
/// </summary>
internal static class TextPrompt
{
    /// <summary>Pyta o tekst; null = Anuluj albo pusty tekst.</summary>
    public static string? Ask(Window? owner, string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 6, 0, 12), Padding = new Thickness(4, 3, 4, 3) };
        var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Anuluj", IsCancel = true, Width = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = title,
            Content = panel,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 13,
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) =>
        {
            box.SelectAll();
            Keyboard.Focus(box);
        };
        return window.ShowDialog() == true && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }

    /// <summary>Pyta o hasło (pole z kropkami, bez przycinania spacji); null = Anuluj albo puste.</summary>
    public static string? AskPassword(Window? owner, string title, string label)
    {
        var box = new PasswordBox { Margin = new Thickness(0, 6, 0, 12), Padding = new Thickness(4, 3, 4, 3) };
        var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Anuluj", IsCancel = true, Width = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = title,
            Content = panel,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 13,
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => Keyboard.Focus(box);
        return window.ShowDialog() == true && box.Password.Length > 0 ? box.Password : null;
    }

    /// <summary>
    /// Potwierdzenie innego komputera przed pierwszym użyciem (albo po zmianie jego certyfikatu): nazwa, którą podał, adres i pełny
    /// odcisk SHA-256 do porównania z jego Ustawieniami → Udostępnianie. Domyślny przycisk to „Nie” (Enter i Esc = Nie); true tylko po
    /// kliknięciu „Tak”. <paramref name="previous"/>: odcisk zapamiętany wcześniej (certyfikat się zmienił); null = pierwszy kontakt.
    /// </summary>
    public static bool ConfirmFingerprint(Window? owner, string computer, string address, string fingerprint, string? previous)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        if (previous is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Uwaga: ten komputer pokazuje inny certyfikat niż ten, który był potwierdzony (był: "
                    + LokalneAI.Gateway.GatewayCertificate.Describe(previous) + "). Tak bywa po przeinstalowaniu Amadeusza albo Windows "
                    + "na tamtym komputerze — ale też wtedy, gdy ktoś się pod niego podszywa.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.Firebrick,
                Margin = new Thickness(0, 0, 0, 10),
            });
        }

        panel.Children.Add(new TextBlock
        {
            Text = $"Komputer pod adresem {address} przedstawia się jako {computer}. Zanim Amadeusz wyśle tam Twoje zapytania i hasło gościa, "
                + $"porównaj odcisk certyfikatu poniżej z odciskiem na tamtym komputerze: Ustawienia → Udostępnianie → „Odcisk certyfikatu tego "
                + "komputera”. Wszystkie znaki muszą się zgadzać.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBox
        {
            Text = LokalneAI.Gateway.GatewayCertificate.Describe(fingerprint),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 15,
            Margin = new Thickness(0, 10, 0, 10),
            Padding = new Thickness(6, 4, 6, 4),
        });
        panel.Children.Add(new TextBlock
        {
            Text = "„Tak” tylko wtedy, gdy odciski są identyczne. Inny odcisk znaczy, że pod tym adresem odpowiada inny komputer — wybierz „Nie”.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14),
        });
        var yes = new Button { Content = "Tak, odciski są takie same", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
        var no = new Button { Content = "Nie", IsDefault = true, IsCancel = true, Width = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = (previous is null ? "Nowy komputer do liczenia — " : "Zmieniony certyfikat — ") + computer,
            Content = panel,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 13,
        };
        yes.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => Keyboard.Focus(no);
        return window.ShowDialog() == true;
    }

    /// <summary>
    /// Pokazuje sekret raz, do przekazania (np. wylosowane hasło gościa): pole tylko do odczytu z czcionką o stałej szerokości,
    /// „Kopiuj” do schowka i „Zamknij”.
    /// </summary>
    public static void ShowSecret(Window? owner, string title, string label, string secret)
    {
        var box = new TextBox
        {
            Text = secret,
            IsReadOnly = true,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 16,
            Margin = new Thickness(0, 8, 0, 12),
            Padding = new Thickness(6, 4, 6, 4),
        };
        var copy = new Button { Content = "Kopiuj", Width = 90, Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Zamknij", IsDefault = true, IsCancel = true, Width = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = title,
            Content = panel,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner,
            ShowInTaskbar = false,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 13,
        };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(secret);
                copy.Content = "Skopiowano";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                copy.Content = "Schowek zajęty";
            }
        };
        window.Loaded += (_, _) =>
        {
            box.SelectAll();
            Keyboard.Focus(box);
        };
        window.ShowDialog();
    }
}
