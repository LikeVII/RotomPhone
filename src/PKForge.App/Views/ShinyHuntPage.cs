using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The shiny hunting part: counters, the shiny collection and the ShinyDex. A temporary layout copied from
/// a reference site until the final design exists.
/// </summary>
public sealed class ShinyHuntPage : ContentPage
{
    private readonly ShinyCountersView _counters;
    private readonly ShinyCollectionView _collection;
    private readonly ShinyDexView _dex;
    private readonly ContentView _body = new() { SafeAreaEdges = SafeAreaEdges.None };
    private readonly Grid _overlay = new() { SafeAreaEdges = SafeAreaEdges.None, IsVisible = false, BackgroundColor = Color.FromArgb("#C0000000") };
    private readonly Button[] _tabs = new Button[3];
    private readonly BoxView[] _tabLines = new BoxView[3];
    private readonly Grid _header = new();
    private IDispatcherTimer? _timer;
    private int _tab;
    public IEncounterLookup Encounters { get; }
    private bool _dexFromCollection;
    private readonly Grid _bar = new() { BackgroundColor = ShinyUi.Bar, Padding = new Thickness(0, 0, 0, 6) };
    private readonly Label _title = ShinyUi.Txt("Compteurs", 22, bold: true, align: TextAlignment.Center);

    public ShinyHuntPage(ShinyStore store, ISpriteService sprites, IGameDataService data, IBankService bank, IEncounterLookup encounters)
    {
        Encounters = encounters;
        Store = store;
        Sprites = sprites;
        Data = data;
        BackgroundColor = ShinyUi.Background;
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar

        _counters = new ShinyCountersView(this);
        _collection = new ShinyCollectionView(this);
        _dex = new ShinyDexView(this, bank);

        var back = new Button
        {
            Text = "‹",
            FontSize = 30,
            TextColor = Colors.White,
            BackgroundColor = Colors.Transparent,
            WidthRequest = 56,
            HeightRequest = 48,
            Padding = 0,
        };
        back.Clicked += async (_, _) => await Navigation.PopAsync();
        var header = _header;
        header.SafeAreaEdges = SafeAreaEdges.None;
        header.BackgroundColor = ShinyUi.Bar;
        header.Padding = new Thickness(8, 34, 8, 8);
        header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        header.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        header.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(56)));
        header.Add(back);
        Grid.SetColumn(_title, 1);
        header.Add(_title);

        var bar = _bar;
        string[] names = ["Compteurs", "Collection", "ShinyDex"];
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var stack = new VerticalStackLayout { Spacing = 0 };
            var button = new Button
            {
                Text = names[i],
                FontFamily = ShinyUi.FontName,
                FontSize = 17,
                BackgroundColor = Colors.Transparent,
                HeightRequest = 52,
                Padding = 0,
            };
            button.Clicked += (_, _) => SelectTab(index);
            var line = new BoxView { HeightRequest = 4, Color = Colors.Transparent, CornerRadius = 2, Margin = new Thickness(20, 0) };
            _tabs[i] = button;
            _tabLines[i] = line;
            stack.Add(button);
            stack.Add(line);
            Grid.SetColumn(stack, i);
            bar.Add(stack);
        }

        var root = new Grid
        {
            SafeAreaEdges = SafeAreaEdges.None,
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
        };
        root.Add(header);
        Grid.SetRow(_body, 1);
        root.Add(_body);
        Grid.SetRow(bar, 2);
        root.Add(bar);
        Grid.SetRowSpan(_overlay, 3);
        root.Add(_overlay);
        Content = root;
        SelectTab(0);
    }

    public ShinyStore Store { get; }

    public ISpriteService Sprites { get; }

    public IGameDataService Data { get; }

    /// <summary>Opens on one of the three tabs (0 counters, 1 collection, 2 ShinyDex), before the page is shown.</summary>
    public void ShowTab(int index)
    {
        // The counters and the collection are two separate screens of the app: the page shows only the tabs of the one that was opened.
        var counters = index == 0;
        _title.Text = counters ? "Compteurs" : "Chromatiques";
        _bar.IsVisible = false; // the collection and the ShinyDex draw their own title and bottom bar
        _dexFromCollection = false;
        _bar.ColumnDefinitions[0].Width = new GridLength(0);
        _tabs[0].IsVisible = false;
        _tabLines[0].IsVisible = false;
        SelectTab(counters ? 0 : Math.Clamp(index, 1, 2));
    }

    private void SelectTab(int index)
    {
        _tab = index;
        _header.IsVisible = false; // every screen of the page draws its own title and bottom bar
        for (var i = 0; i < _tabs.Length; i++)
        {
            _tabs[i].TextColor = i == index ? ShinyUi.AccentText : ShinyUi.Muted;
            _tabLines[i].Color = i == index ? ShinyUi.Accent : Colors.Transparent;
        }
        switch (index)
        {
            case 0: _counters.Rebuild(); _body.Content = _counters; break;
            case 1: _collection.Rebuild(); _body.Content = _collection; break;
            default: _dex.Rebuild(); _body.Content = _dex; break;
        }
    }

    /// <summary>Opens the ShinyDex from the collection.</summary>
    public void OpenDex()
    {
        _dexFromCollection = true;
        SelectTab(2);
    }

    /// <summary>Back button of the ShinyDex: the collection when it came from there, the previous screen otherwise.</summary>
    public async void BackFromDex()
    {
        if (_dexFromCollection) SelectTab(1);
        else await Navigation.PopAsync();
    }

    /// <summary>Opens the individual sheet of a caught shiny, in the collection.</summary>
    public void OpenCatch(ShinyCatch caught)
    {
        _collection.ShowDetail(caught);
        SelectTab(1);
    }

    /// <summary>Counters and collection changed elsewhere (a hunt was caught): show them fresh.</summary>
    public void RefreshAll()
    {
        switch (_tab)
        {
            case 0: _counters.Rebuild(); break;
            case 1: _collection.Rebuild(); break;
            default: _dex.Rebuild(); break;
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshAll();
        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += OnTick;
        _timer.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_tab == 0) _counters.Tick();
    }

    protected override bool OnBackButtonPressed()
    {
        if (!_overlay.IsVisible) return base.OnBackButtonPressed();
        HideOverlay();
        return true;
    }

    // ── Shared helpers for the three views ───────────────────────────────────

    public void ShowOverlay(View view)
    {
        _overlay.Children.Clear();
        _overlay.Add(view);
        _overlay.IsVisible = true;
    }

    public void HideOverlay()
    {
        _overlay.IsVisible = false;
        _overlay.Children.Clear();
    }

    /// <summary>The pop-up to start a hunt, or to change the settings of one.</summary>
    public void ShowCreate(Hunt? editing)
    {
        ShowOverlay(new ShinyCreateDialog(this, editing, () =>
        {
            HideOverlay();
            SelectTab(0);
        }));
    }

    /// <summary>The same menu as a new hunt, to fill in a shiny added by hand (or to change its game or method).</summary>
    public void ShowCreateCatch(ShinyCatch caught, bool isNew, int tab)
    {
        ShowOverlay(new ShinyCreateDialog(this, null, () =>
        {
            HideOverlay();
            if (isNew) Store.Add(caught);
            else Store.Save();
            _collection.ShowDetail(caught);
            SelectTab(1);
        }, caught, tab));
    }

    public Task<string?> AskAsync(string title, string message, string initial, bool numeric) =>
        DisplayPromptAsync(title, message, "OK", "Annuler", null, -1, numeric ? Keyboard.Numeric : Keyboard.Text, initial);

    public Task<bool> ConfirmAsync(string title, string message, string accept) =>
        DisplayAlertAsync(title, message, accept, "Annuler");

    public Task NoticeAsync(string title, string message) => DisplayAlertAsync(title, message, "OK");

    public Task<string?> ChooseAsync(string title, params string[] options) =>
        DisplayActionSheetAsync(title, "Annuler", null, options);
}
