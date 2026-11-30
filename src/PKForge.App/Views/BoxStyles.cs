using System.Globalization;
using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>
/// The name and the model (picture) of every box. Boxes without a saved style get "Boîte N" and a model picked from their number.
/// Saved as a small text file (one line per box: number, model, name) next to the bank.
/// </summary>
public static class BoxStyles
{
    /// <summary>The model pictures that exist (box_NNN.webp); some numbers of the Figma set are not delivered yet.</summary>
    public static readonly int[] Models = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 140, 141, 142, 143, 144, 145, 146, 147, 148, 149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159, 160, 161, 162, 163, 164, 165, 166, 167, 168, 169, 170, 171, 172, 173, 174, 175, 176, 177, 178, 179, 180, 181, 182, 183, 184, 185, 186, 187, 188, 189, 190, 191, 192, 193, 194, 195, 196, 197, 198, 199, 200, 201, 202, 203, 204, 205, 206, 207, 208, 209, 210, 211, 212, 213, 214, 215, 216, 217, 218, 219, 220, 221, 222, 223, 224, 225, 226, 227, 228, 229, 230, 231, 232, 233, 234, 235, 236, 237, 238, 239, 240, 241, 242, 243, 244, 245, 246, 247, 248, 249, 250, 251, 252, 253];

    private static readonly Dictionary<int, (int Model, string Name)> Saved = [];
    private static bool _loaded;
    private static readonly Random Dice = new();

    private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "rotomphone_boxes.txt");

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                var parts = line.Split('\t', 3);
                if (parts.Length < 3) continue;
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var box)
                    && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var model))
                    Saved[box] = (model, parts[2]);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("boxes", $"Could not read the box styles: {error.Message}");
        }
    }

    private static void Save()
    {
        try
        {
            File.WriteAllLines(FilePath, Saved.OrderBy(p => p.Key)
                .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key}\t{p.Value.Model}\t{p.Value.Name}")));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("boxes", $"Could not save the box styles: {error.Message}");
        }
    }

    public static string NameOf(int box)
    {
        Load();
        return Saved.TryGetValue(box, out var s) && s.Name.Length > 0 ? s.Name : $"Boîte {box + 1}";
    }

    public static int ModelOf(int box)
    {
        Load();
        return Saved.TryGetValue(box, out var s) && Array.IndexOf(Models, s.Model) >= 0 ? s.Model : Models[box % Models.Length];
    }

    public static void SetName(int box, string name)
    {
        Load();
        name = name.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
        Saved[box] = (ModelOf(box), name.Length > 24 ? name[..24] : name);
        Save();
    }

    public static void SetModel(int box, int model)
    {
        Load();
        Saved[box] = (model, Saved.TryGetValue(box, out var s) ? s.Name : "");
        Save();
    }

    /// <summary>Steps to the next (or previous) model that exists.</summary>
    public static void StepModel(int box, int direction)
    {
        var at = Array.IndexOf(Models, ModelOf(box));
        SetModel(box, Models[((at + direction) % Models.Length + Models.Length) % Models.Length]);
    }

    /// <summary>The boxes were moved or deleted: every box keeps its model, and its name when it has one.</summary>
    public static void Apply(PKForge.Domain.BankBoxRemap remap, int count)
    {
        Load();
        var next = new Dictionary<int, (int Model, string Name)>();
        for (var box = 0; box < count; box++)
        {
            if (remap.Map(box) is not { } to) continue;
            next[to] = (ModelOf(box), Saved.TryGetValue(box, out var s) ? s.Name : "");
        }
        Saved.Clear();
        foreach (var pair in next) Saved[pair.Key] = pair.Value;
        Save();
    }

    public static void RandomModel(int box) => SetModel(box, Models[Dice.Next(Models.Length)]);
}
