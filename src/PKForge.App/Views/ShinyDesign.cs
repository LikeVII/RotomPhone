namespace PKForge.App.Views;

/// <summary>Images of the shiny counter design (Resources/Shiny).</summary>
internal static class ShinyArt
{
    public static Image Of(string file) => new()
    {
        Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("shiny/" + file).GetAwaiter().GetResult()),
        Aspect = Aspect.Fill,
        InputTransparent = false,
    };
}

/// <summary>
/// A layer laid out in the units of the Figma frame (for example 899 x 1055 for a card): every child is placed and
/// sized in those units and everything follows the real width of the screen, so the screen matches the design on any phone.
/// </summary>
internal class DesignCanvas : AbsoluteLayout
{
    private readonly double _width;
    private readonly double _height;
    private readonly bool _fixedHeight;
    private readonly List<(View View, Rect Box, double Font)> _items = [];
    private double _scale;

    public DesignCanvas(double width, double height, bool fixedHeight = true)
    {
        _width = width;
        _height = height;
        _fixedHeight = fixedHeight;
        SafeAreaEdges = SafeAreaEdges.None;
    }

    /// <summary>Places a view at x, y with size w x h, in design units; a font size in design units is scaled too.</summary>
    public T Place<T>(T view, double x, double y, double w, double h, double font = 0) where T : View
    {
        _items.Add((view, new Rect(x, y, w, h), font));
        Children.Add(view);
        if (_scale > 0) Apply(view, new Rect(x, y, w, h), font);
        return view;
    }

    /// <summary>An invisible area that reacts to a tap.</summary>
    public void Tap(double x, double y, double w, double h, Action action)
    {
        var area = new BoxView { Color = Colors.Transparent };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => action();
        area.GestureRecognizers.Add(tap);
        Place(area, x, y, w, h);
    }

    /// <summary>A centred text in the design font.</summary>
    public Label Text(string text, double x, double y, double w, double h, double font, bool bold = false, TextAlignment align = TextAlignment.Center)
    {
        var label = ShinyUi.Txt(text, font, null, bold, align);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        return Place(label, x, y, w, h, font);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0) return;
        var scale = width / _width;
        if (Math.Abs(scale - _scale) < 0.0001) return;
        _scale = scale;
        foreach (var (view, box, font) in _items) Apply(view, box, font);
        if (_fixedHeight) HeightRequest = _height * scale;
    }

    private void Apply(View view, Rect box, double font)
    {
        SetLayoutBounds(view, new Rect(box.X * _scale, box.Y * _scale, box.Width * _scale, box.Height * _scale));
        SetLayoutFlags(view, AbsoluteLayoutFlags.None);
        if (font > 0 && view is Label label) label.FontSize = font * _scale;
    }
}
