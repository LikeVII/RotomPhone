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

    // Offsets in CourseResources.
    private const int Background = 190, CourseName = 382, PokemonImage = 702, PokemonImageLarge = 1086, PokemonName = 2622;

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

    /// <summary>The screen graphics the console sends (digits, icons, menus, messages), from the game, built by native/tools/build_walker_ui.py.</summary>
    public static Task<byte[]?> LoadUiAsync() => ReadSlice("shiny/walker_ui.bin", 0, UiBytes);

    /// <summary>The game's own pictures of a species for the walker: two small frames (32x24) and two large ones (64x48), already in the walker's format.</summary>
    public static async Task<(byte[] Small, byte[] Large)?> LoadSpritesAsync(int species)
    {
        if (species is < 1 or > 493) return null;
        var small = await ReadSlice("shiny/walker_small.bin", species * 384L, 384);
        var large = await ReadSlice("shiny/walker_large.bin", (species - 1) * 1536L, 1536);
        return small is null || large is null ? null : (small, large);
    }

    public static Task<byte[]?> LoadBackgroundAsync() => ReadSlice("shiny/walker_route_bg.bin", 0, 192);

    private static async Task<byte[]?> ReadSlice(string asset, long offset, int length)
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(asset);
            using var all = new MemoryStream();
            await stream.CopyToAsync(all);
            var bytes = all.GetBuffer();
            return offset + length <= all.Length ? bytes.AsSpan((int)offset, length).ToArray() : null;
        }
        catch
        {
            return null;
        }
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
    public static byte[] BuildCourse(int species, int form, int sex, bool shiny, int level, int friendship, string name, string route, byte[]? small, byte[]? large, byte[]? background)
    {
        var course = new byte[CourseBytes];
        course[0] = (byte)species;
        course[1] = (byte)(species >> 8);
        course[12] = (byte)Math.Clamp(level, 1, 100);
        course[13] = (byte)((form & 31) | ((sex & 3) << 5));
        course[14] = (byte)(shiny ? 2 : 0);
        Text(course, 16, 22, name);
        course[38] = (byte)Math.Clamp(friendship, 0, 255);
        Text(course, 40, 42, route);
        PixelFont.WarmAsync().GetAwaiter().GetResult();
        Raster(course, CourseName, TextPixels(route, 80, 16, 16f), 80, 16);
        Raster(course, PokemonName, TextPixels(name, 80, 16, 16f), 80, 16);
        if (background is not null) Array.Copy(background, 0, course, Background, background.Length);
        if (small is not null) Array.Copy(small, 0, course, PokemonImage, small.Length);
        if (large is not null) Array.Copy(large, 0, course, PokemonImageLarge, large.Length);
        return course;
    }
}
