namespace PKForge.App.Views;

/// <summary>The window that comes up from the bottom of a Pokédex page for one move or ability: a title, the description and buttons.</summary>
public static class DexSheet
{
    private static readonly Color Red = Color.FromArgb("#EA4A67");
    private static readonly Color Ink = Color.FromArgb("#2B3A42");

    /// <summary>Fills <paramref name="overlay"/> with the window and shows it.</summary>
    public static async void Show(Grid overlay, string title, Func<Task<string?>> describe, IReadOnlyList<(string Label, Action Tap)> buttons)
    {
        var description = new Label { Text = "…", FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Ink, Padding = new Thickness(16, 12) };
        var close = new Image
        {
            Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/pokedex/icon_close_red.png").GetAwaiter().GetResult()),
            WidthRequest = 36, HeightRequest = 36, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 14, 0),
        };
        var closeTap = new TapGestureRecognizer();
        closeTap.Tapped += (_, _) => overlay.IsVisible = false;
        close.GestureRecognizers.Add(closeTap);
        var header = new Grid { BackgroundColor = Red, HeightRequest = 64 };
        header.Add(new Label { Text = title, FontFamily = ShinyUi.FontName, FontSize = 24, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center });
        header.Add(close);

        var body = new VerticalStackLayout { Padding = new Thickness(14, 14, 14, 24), Spacing = 8 };
        body.Add(new Border { BackgroundColor = Color.FromArgb("#EEEEEA"), StrokeThickness = 0, Content = description });
        foreach (var (label, tap) in buttons)
        {
            var button = new Button { Text = label, FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Red, BackgroundColor = Colors.White, BorderColor = Red, BorderWidth = 3, CornerRadius = 26, HeightRequest = 54, Margin = new Thickness(0, 6, 0, 0) };
            button.Clicked += (_, _) => { overlay.IsVisible = false; tap(); };
            body.Add(button);
        }
        var panel = new VerticalStackLayout { BackgroundColor = Colors.White, VerticalOptions = LayoutOptions.End, Children = { header, body } };
        panel.GestureRecognizers.Add(new TapGestureRecognizer());

        overlay.Children.Clear();
        overlay.BackgroundColor = Color.FromArgb("#66000000");
        overlay.GestureRecognizers.Clear();
        var dismiss = new TapGestureRecognizer();
        dismiss.Tapped += (_, _) => overlay.IsVisible = false;
        overlay.GestureRecognizers.Add(dismiss);
        overlay.Add(panel);
        overlay.IsVisible = true;
        description.Text = await describe() ?? "Description indisponible hors connexion.";
    }
}
