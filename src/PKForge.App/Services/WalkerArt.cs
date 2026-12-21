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
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        // the pixel face is cleanest at 10 and below: shrink until the line fits
        SKFont? font = null;
        for (var s = Math.Min(size, 10f); s >= 8f; s -= 1f)
        {
            font?.Dispose();
            font = new SKFont(PixelFont.Face, s) { Edging = SKFontEdging.Alias, Subpixel = false };
            if (font.MeasureText(text) <= w - 3f) break;
        }
        using (font)
        {
            var width = font!.MeasureText(text);
            var x = center ? (w - width) / 2f : 2f;
            canvas.DrawText(text, MathF.Max(0f, x), h / 2f + font.Size * 0.36f, SKTextAlign.Left, font, paint);
        }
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

    private const int TrainerNameAt = 4048, TrainerNameBytes = 320;

    /// <summary>
    /// The name on the walker's "Carte dresseur": a picture inside the screen graphics (80 x 16), so it is drawn here from the trainer's name.
    /// An empty name keeps the one built in ("Rotom").
    /// </summary>
    public static void PutTrainerName(byte[] ui, string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || ui.Length < TrainerNameAt + TrainerNameBytes) return;
        Raster(ui, TrainerNameAt, TextPixels(name, 80, 16, 10f), 80, 16);
    }

    // The pictures not in the game's own tables (generation 5 to 9 and alternate forms): one slot per line of walker_extra.txt ("species form").
    private static Dictionary<(int Species, int Form), int>? _extra;

    /// <summary>Reads the list of extra pictures; call it before <see cref="Supported"/>.</summary>
    public static async Task WarmAsync()
    {
        if (_extra is not null) return;
        var map = new Dictionary<(int, int), int>();
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync("shiny/walker_extra.txt");
            using var reader = new StreamReader(stream);
            var index = 0;
            while (await reader.ReadLineAsync() is { } line)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && int.TryParse(parts[0], out var sp) && int.TryParse(parts[1], out var form)) map[(sp, form)] = index++;
            }
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Liste des images: {e.Message}");
        }
        _extra = map;
    }

    /// <summary>A species the walker has pictures for: the game's own 493, and the extra ones.</summary>
    public static bool Supported(int species) => species is >= 1 and <= 493 || (_extra?.ContainsKey((species, 0)) ?? false);

    // Pokémon that stay in a transformed state in a box: Mega Evolutions, Primal Reversions. Species -> the forms that are one.
    private static readonly Dictionary<int, int[]> Transformed = new()
    {
        [3] = [1], [6] = [1, 2], [9] = [1], [15] = [1], [18] = [1], [65] = [1], [80] = [1], [94] = [1], [115] = [1], [127] = [1], [130] = [1],
        [142] = [1], [150] = [1, 2], [181] = [1], [208] = [1], [212] = [1], [214] = [1], [229] = [1], [248] = [1], [254] = [1], [257] = [1],
        [260] = [1], [282] = [1], [302] = [1], [303] = [1], [306] = [1], [308] = [1], [310] = [1], [319] = [1], [323] = [1], [334] = [1],
        [354] = [1], [359] = [1], [362] = [1], [373] = [1], [376] = [1], [380] = [1], [381] = [1], [382] = [1], [383] = [1], [384] = [1],
        [428] = [1], [445] = [1], [448] = [1], [460] = [1], [475] = [1], [531] = [1], [719] = [1],
    };

    /// <summary>A Pokémon still in a Mega, Primal or Gigantamax-only state (it cannot walk).</summary>
    public static bool IsTransformed(int species, int form) => Transformed.TryGetValue(species, out var forms) && forms.Contains(form);

    /// <summary>Who can leave with the walker: a hatched Pokémon with pictures, not in a Mega or Primal state.</summary>
    public static bool CanWalk(int species, int form, bool isEgg) => !isEgg && Supported(species) && !IsTransformed(species, form);

    /// <summary>The game's own pictures of a species for the walker: two small frames (32x24) and two large ones (64x48), already in the walker's format.
    /// An alternate form (Alola, Galar, Rotom Heat...) has its own pictures when drawn, else the plain form's.</summary>
    public static async Task<(byte[] Small, byte[] Large)?> LoadSpritesAsync(int species, int form = 0)
    {
        await WarmAsync();
        if (form > 0 && _extra!.TryGetValue((species, form), out var formSlot)) return await ExtraAsync(formSlot);
        if (species is >= 1 and <= 493)
        {
            var small = await ReadSlice("shiny/walker_small.bin", species * 384L, 384);
            var large = await ReadSlice("shiny/walker_large.bin", (species - 1) * 1536L, 1536);
            return small is null || large is null ? null : (small, large);
        }
        return _extra!.TryGetValue((species, 0), out var slot) ? await ExtraAsync(slot) : null;
    }

    private static async Task<(byte[] Small, byte[] Large)?> ExtraAsync(int slot)
    {
        var small = await ReadSlice("shiny/walker_extra_small.bin", slot * 384L, 384);
        var large = await ReadSlice("shiny/walker_extra_large.bin", slot * 1536L, 1536);
        return small is null || large is null ? null : (small, large);
    }

    public static Task<byte[]?> LoadBackgroundAsync(int route) => ReadSlice("shiny/walker_route_bg.bin", (Math.Clamp(route, 1, 8) - 1) * 192L, 192);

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

    // Offsets in CourseResources / Course (native/pokewalker/upstream/include/records.h, resources.h).
    private const int Encounters = 82, EncounterSteps = 130, EncounterChance = 136, ItemIds = 140, ItemSteps = 160, ItemChance = 180,
        EncounterImages = 2942, JoiningImageLarge = 4094, EncounterNames = 5630, ItemNames = 6590;

    private static void Le16(byte[] b, int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
    private static void Be16(byte[] b, int at, int v) { b[at] = (byte)(v >> 8); b[at + 1] = (byte)v; }

    /// <summary>The whole walk: the Pokémon that leaves, the route's three encounters (one of two drawn per group) and its ten items.</summary>
    public static async Task<byte[]> BuildRouteCourseAsync(WalkerPokemon mon, WalkerRoutes.Route route, int routeNumber, Random random)
    {
        await PixelFont.WarmAsync();
        var sprites = await LoadSpritesAsync(mon.Species, mon.Form);
        var background = await LoadBackgroundAsync(route.Background);
        var name = mon.Name.Length > 10 ? mon.Name[..10] : mon.Name;
        var course = BuildCourse(mon.Species, 0, 0, mon.Shiny, mon.Level, mon.Friendship, name, Ascii(route.Name), sprites?.Small, sprites?.Large, background);
        var shown = TextPixels(route.Name, 80, 16, 10f, true);
        Raster(course, CourseName, shown, 80, 16);
        var french = PKHeX.Core.GameInfo.GetStrings("fr");
        for (var g = 0; g < 3; g++)
        {
            var pick = route.Groups[g][random.Next(route.Groups[g].Length)];
            var at = Encounters + g * 16;
            Le16(course, at, pick.Species);
            for (var m = 0; m < 4 && m < pick.Moves.Length; m++) Le16(course, at + 4 + m * 2, WalkerRoutes.MoveId(pick.Moves[m]));
            course[at + 12] = (byte)pick.Level;
            course[at + 13] = (byte)(pick.Sex << 5);
            Be16(course, EncounterSteps + g * 2, pick.Steps);
            course[EncounterChance + g] = (byte)pick.Chance;
            var found = await LoadSpritesAsync(pick.Species);
            if (found is not null)
            {
                Array.Copy(found.Value.Small, 0, course, EncounterImages + g * 384, 384);
                if (g == 2) Array.Copy(found.Value.Large, 0, course, JoiningImageLarge, 1536);
            }
            var line = DexCatalog.All.FirstOrDefault(l => l.Number == pick.Species);
            Raster(course, EncounterNames + g * 320, TextPixels(line?.NameFr ?? "?", 80, 16, 10f, true), 80, 16);
        }
        for (var i = 0; i < route.Items.Length; i++)
        {
            var (item, steps, chance) = route.Items[i];
            var id = WalkerRoutes.ItemId(item);
            Le16(course, ItemIds + i * 2, id);
            Be16(course, ItemSteps + i * 2, steps);
            course[ItemChance + i] = (byte)chance;
            var label = id > 0 && id < french.itemlist.Length ? french.itemlist[id] : item;
            Raster(course, ItemNames + i * 384, TextPixels(label, 96, 16, 10f), 96, 16);
        }
        return course;
    }

    private static string Ascii(string text)
    {
        var d = text.Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }
}
