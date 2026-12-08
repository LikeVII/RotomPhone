namespace PKForge.App.Services;

/// <summary>The name and the title of the trainer as shown in the app (chosen by the player, kept on the phone).</summary>
public static class TrainerIdentity
{
    private const string NameKey = "rotom_trainer_name_v1";
    private const string TitleKey = "rotom_trainer_title_v1";

    public const string DefaultTitle = "Dresseur";

    /// <summary>Titles offered in the list; the player can also write their own.</summary>
    public static readonly string[] Presets =
    [
        "Dresseur", "Dresseur en herbe", "Maître Pokémon", "Champion de la Ligue", "Collectionneur",
        "Chasseur de chromatiques", "Éleveur", "Explorateur",
    ];

    public static string Name(TrainerProfileStore profiles)
    {
        var chosen = Preferences.Default.Get(NameKey, "");
        if (!string.IsNullOrWhiteSpace(chosen)) return chosen;
        return profiles.Profiles.FirstOrDefault()?.DisplayName is { Length: > 0 } n ? n : "Dresseur";
    }

    public static void SetName(string name) => Preferences.Default.Set(NameKey, name.Trim());

    public static string Title
    {
        get
        {
            var chosen = Preferences.Default.Get(TitleKey, "");
            return string.IsNullOrWhiteSpace(chosen) ? DefaultTitle : chosen;
        }
    }

    public static void SetTitle(string title) => Preferences.Default.Set(TitleKey, title.Trim());
}
