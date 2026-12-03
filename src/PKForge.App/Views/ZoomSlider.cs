namespace PKForge.App.Views;

/// <summary>
/// The camera's zoom control from the design: a blue line with a round − at the left end and a round + at the right end,
/// and a handle (a blue dot between two orange arrows) that is dragged to zoom out (left) or in (right).
/// </summary>
public sealed class ZoomSlider : GraphicsView, IDrawable
{
    private static readonly Color Blue = Color.FromArgb("#0C6CD2");
    private static readonly Color Orange = Color.FromArgb("#FF9A1F");
    private static readonly Color Cyan = Color.FromArgb("#3FD0FF");
    private double _value = 1;

    public double Minimum { get; set; } = 1;
    public double Maximum { get; set; } = 2;

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Minimum, Math.Max(Minimum, Maximum));
            if (Math.Abs(clamped - _value) < 1e-6) return;
            var old = _value;
            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, new ValueChangedEventArgs(old, clamped));
        }
    }

    public event EventHandler<ValueChangedEventArgs>? ValueChanged;

    public ZoomSlider()
    {
        Drawable = this;
        HeightRequest = 56;
        StartInteraction += (_, e) => Touch(e.Touches);
        DragInteraction += (_, e) => Touch(e.Touches);
    }

    // The handle travels between the two round ends.
    private (float from, float to) Travel(float height, float width) => (height + 40f * height / 61f, width - height - 40f * height / 61f);

    private void Touch(PointF[] touches)
    {
        if (touches.Length == 0 || Width <= 0) return;
        var x = touches[0].X;
        var height = (float)Height;
        // A tap on a round end zooms a step; anywhere else puts the handle there.
        if (x < height) { Value -= (Maximum - Minimum) / 10; return; }
        if (x > Width - height) { Value += (Maximum - Minimum) / 10; return; }
        var (from, to) = Travel(height, (float)Width);
        Value = Minimum + (Maximum - Minimum) * Math.Clamp((x - from) / Math.Max(1f, to - from), 0f, 1f);
    }

    public void Draw(ICanvas canvas, RectF area)
    {
        var h = area.Height;
        var s = h / 61f;
        var middle = area.Height / 2f;
        canvas.FillColor = Blue;
        canvas.FillRoundedRectangle(h / 2f, middle - 4f * s, area.Width - h, 8f * s, 4f * s);
        // The two round ends with their white − and +.
        canvas.FillCircle(h / 2f, middle, h / 2f);
        canvas.FillCircle(area.Width - h / 2f, middle, h / 2f);
        canvas.FillColor = Colors.White;
        canvas.FillRoundedRectangle(h / 2f - 13f * s, middle - 4f * s, 26f * s, 8f * s, 1.5f * s);
        var plusX = area.Width - h / 2f;
        canvas.FillRoundedRectangle(plusX - 13f * s, middle - 4f * s, 26f * s, 8f * s, 1.5f * s);
        canvas.FillRoundedRectangle(plusX - 4f * s, middle - 13f * s, 8f * s, 26f * s, 1.5f * s);
        // The handle: a dot between two arrows.
        var (from, to) = Travel(h, area.Width);
        var fraction = Maximum > Minimum ? (float)((_value - Minimum) / (Maximum - Minimum)) : 0f;
        var cx = from + (to - from) * fraction;
        canvas.FillColor = Orange;
        var left = new PathF();
        left.MoveTo(cx - 39.5f * s, middle);
        left.LineTo(cx - 21f * s, middle - 15.5f * s);
        left.LineTo(cx - 21f * s, middle + 15.5f * s);
        left.Close();
        canvas.FillPath(left);
        var right = new PathF();
        right.MoveTo(cx + 39.5f * s, middle);
        right.LineTo(cx + 21f * s, middle - 15.5f * s);
        right.LineTo(cx + 21f * s, middle + 15.5f * s);
        right.Close();
        canvas.FillPath(right);
        canvas.FillColor = Cyan;
        canvas.FillCircle(cx, middle, 9.5f * s);
    }
}
