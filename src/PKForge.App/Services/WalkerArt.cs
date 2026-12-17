using System.Text;
using PKForge.App.Views;
using SkiaSharp;

namespace PKForge.App.Services;

/// <summary>
/// What the console normally hands the Pokéwalker when a Pokémon leaves: the screen graphics, the walk (species, name, route) and
/// the Pokémon's pictures. Here the phone draws them: digits and labels from the NDS12 pixel face, the Pokémon from its artwork.
/// Pictures are stored as the walker wants them: pages of eight rows, two bit planes per column.
/// </summary>
internal static class WalkerArt
{
    public const int UiBytes = 0x8c50, CourseBytes = 0x28be, RecordBytes = 548;

    // Offsets in UiResources (checked against native/pokewalker/upstream/include/resources.h).
    private const int Digits = 0, Colon = 320, Hyphen = 352, Slash = 384, Watts = 416, Ball = 480, Stamps = 568, CursorArrows = 632,
        LeftArrow = 824, RightArrow = 856, ReturnArrow = 888, Next = 952, Battery = 992, TrainerName = 4048, Steps = 4432,
        TimeLabel = 4592, DaysLabel = 4720, TotalDays = 4880, HoursLabel = 8720;

    // Offsets in CourseResources.
    private const int CourseName = 382, PokemonImage = 702, PokemonImageLarge = 1086, PokemonName = 2622;

    /// <summary>A picture of <paramref name="w"/> x <paramref name="h"/> values 0 (light) to 3 (dark), as the walker stores it.</summary>
    private static void Raster(byte[] dest, int at, byte[] pixels, int w, int h)
    {
        for (var page = 0; page < h / 8; page++)
            for (var x = 0; x < w; x++)
            {
                int hi = 0, lo = 0;
                for (var bit = 0; bit < 8; bit++)
                {
                    var v = pixels[(page * 8 + bit) * w + x] & 3;
                    hi |= (v >> 1) << bit;
                    lo |= (v & 1) << bit;
                }
                dest[at + (page * w + x) * 2] = (byte)hi;
                dest[at + (page * w + x) * 2 + 1] = (byte)lo;
            }
    }

    private static byte[] TextPixels(string text, int w, int h, float size, bool center = false)
    {
        using var bitmap = new SKBitmap(w, h, SKColorType.Alpha8, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var font = new SKFont(PixelFont.Face, size) { Edging = SKFontEdging.Alias, Subpixel = false };
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        var width = font.MeasureText(text);
        var x = center ? (w - width) / 2f : 0f;
        canvas.DrawText(text, MathF.Max(0f, x), h - 3f, SKTextAlign.Left, font, paint);
        return Quantize(bitmap, w, h);
    }

    private static byte[] Quantize(SKBitmap alpha, int w, int h)
    {
        var pixels = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                pixels[y * w + x] = alpha.GetPixel(x, y).Alpha >= 128 ? (byte)3 : (byte)0;
        return pixels;
    }

    private static byte[] Triangle(int w, int h, int direction)
    {
        var p = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var u = direction is 2 or 3 ? x : y; // along the arrow
                var v = direction is 2 or 3 ? y : x; // across it
                var along = direction is 0 or 2 ? (direction == 0 ? h - 1 - u : w - 1 - u) : u;
                var span = direction is 2 or 3 ? h : w;
                var length = direction is 2 or 3 ? w : h;
                var half = span / 2f;
                if (MathF.Abs(v + 0.5f - half) <= half * (1f - (along + 0.5f) / length)) p[y * w + x] = 3;
            }
        return p;
    }

    public static byte[] BuildUi()
    {
        var ui = new byte[UiBytes];
        for (var d = 0; d < 10; d++) Raster(ui, Digits + d * 32, TextPixels(d.ToString(), 8, 16, 16f, true), 8, 16);
        Raster(ui, Colon, TextPixels(":", 8, 16, 16f, true), 8, 16);
        Raster(ui, Hyphen, TextPixels("-", 8, 16, 16f, true), 8, 16);
        Raster(ui, Slash, TextPixels("/", 8, 16, 16f, true), 8, 16);
        Raster(ui, Watts, TextPixels("W", 16, 16, 16f, true), 16, 16);
        Raster(ui, LeftArrow, Triangle(8, 16, 2), 8, 16);
        Raster(ui, RightArrow, Triangle(8, 16, 3), 8, 16);
        Raster(ui, ReturnArrow, TextPixels("<", 8, 16, 16f, true), 8, 16);
        for (var dir = 0; dir < 4; dir++)
            for (var variant = 0; variant < 3; variant++)
                Raster(ui, CursorArrows + (variant + dir * 3) * 16, Triangle(8, 8, dir), 8, 8);
        Raster(ui, Next, Triangle(8, 8, 1), 8, 8);
        Raster(ui, Ball, Disc(8), 8, 8);
        Raster(ui, Steps, TextPixels("Pas", 40, 16, 16f), 40, 16);
        Raster(ui, TimeLabel, TextPixels("Heure", 32, 16, 16f), 32, 16);
        Raster(ui, DaysLabel, TextPixels("Jours", 40, 16, 16f), 40, 16);
        Raster(ui, TotalDays, TextPixels("Total", 64, 16, 16f), 64, 16);
        Raster(ui, HoursLabel, TextPixels("h", 40, 16, 16f), 40, 16);
        Raster(ui, TrainerName, TextPixels("Rotom", 80, 16, 16f), 80, 16);
        return ui;
    }

    private static byte[] Disc(int size)
    {
        var p = new byte[size * size];
        var c = (size - 1) / 2f;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                if ((x - c) * (x - c) + (y - c) * (y - c) <= c * c + 0.5f) p[y * size + x] = 3;
        return p;
    }

    /// <summary>The artwork shrunk into a box, darker where the picture is darker, light where it is transparent.</summary>
    private static byte[] Sprite(SKBitmap art, int w, int h, int lift)
    {
        var bounds = new SKRectI(art.Width, art.Height, 0, 0);
        for (var y = 0; y < art.Height; y++)
            for (var x = 0; x < art.Width; x++)
                if (art.GetPixel(x, y).Alpha > 40)
                    bounds = new SKRectI(Math.Min(bounds.Left, x), Math.Min(bounds.Top, y), Math.Max(bounds.Right, x + 1), Math.Max(bounds.Bottom, y + 1));
        if (bounds.Width <= 0) return new byte[w * h];
        var scale = Math.Min((w - 2f) / bounds.Width, (h - 2f - lift) / bounds.Height);
        using var small = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(small))
        {
            canvas.Clear(SKColors.Transparent);
            var dw = bounds.Width * scale;
            var dh = bounds.Height * scale;
            using var image = SKImage.FromBitmap(art);
            canvas.DrawImage(image, SKRect.Create(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
                new SKRect((w - dw) / 2f, h - 1f - dh - lift, (w + dw) / 2f, h - 1f - lift), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        var pixels = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var c = small.GetPixel(x, y);
                if (c.Alpha < 100) continue;
                var light = (c.Red * 30 + c.Green * 59 + c.Blue * 11) / 100;
                pixels[y * w + x] = light > 190 ? (byte)1 : light > 120 ? (byte)2 : (byte)3;
            }
        return pixels;
    }

    private static void Two(byte[] dest, int at, SKBitmap art, int w, int h)
    {
        var frame = w * h / 4;
        Raster(dest, at, Sprite(art, w, h, 0), w, h);
        Raster(dest, at + frame, Sprite(art, w, h, 1), w, h);
    }

    /// <summary>Generation IV text: letters, digits and a terminator, one 16-bit value each.</summary>
    private static void Text(byte[] dest, int at, int capacity, string text)
    {
        var i = 0;
        foreach (var ch in text)
        {
            if (i + 1 >= capacity / 2) break;
            int code = ch is >= 'A' and <= 'Z' ? 0x012B + (ch - 'A')
                : ch is >= 'a' and <= 'z' ? 0x0145 + (ch - 'a')
                : ch is >= '0' and <= '9' ? 0x0121 + (ch - '0')
                : ch == ' ' ? 0x01DE : 0x01AC;
            dest[at + i * 2] = (byte)code;
            dest[at + i * 2 + 1] = (byte)(code >> 8);
            i++;
        }
        dest[at + i * 2] = dest[at + i * 2 + 1] = 0xff;
    }

    /// <summary>The walk of one Pokémon: species, name, route and pictures.</summary>
    public static byte[] BuildCourse(int species, int form, int sex, bool shiny, int level, string name, string route, SKBitmap? art)
    {
        var course = new byte[CourseBytes];
        course[0] = (byte)species;
        course[1] = (byte)(species >> 8);
        course[12] = (byte)Math.Clamp(level, 1, 100);
        course[13] = (byte)((form & 31) | ((sex & 3) << 5));
        course[14] = (byte)(shiny ? 2 : 0);
        Text(course, 16, 22, name);
        course[38] = 70; // friendship
        Text(course, 40, 42, route);
        PixelFont.WarmAsync().GetAwaiter().GetResult();
        Raster(course, CourseName, TextPixels(route, 80, 16, 16f), 80, 16);
        Raster(course, PokemonName, TextPixels(name, 80, 16, 16f), 80, 16);
        if (art is not null)
        {
            Two(course, PokemonImage, art, 32, 24);
            Two(course, PokemonImageLarge, art, 64, 48);
        }
        return course;
    }
}
