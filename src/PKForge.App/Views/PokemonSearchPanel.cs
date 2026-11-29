using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>
/// The search of the Pokémon screen: a card with the name, the two types, the sex, the nature, the ability and the form.
/// The Pokémon that do not match are drawn black in the boxes. The type fields work together: one type = "has this type", two = "has both".
/// </summary>
public sealed class PokemonSearchPanel : Grid
{
    private static readonly string[] TypeLabels =
    [
        "Normal", "Combat", "Vol", "Poison", "Sol", "Roche", "Insecte", "Spectre", "Acier",
        "Feu", "Eau", "Plante", "Électrik", "Psy", "Glace", "Dragon", "Ténèbres", "Fée",
    ];

    private static readonly string[] Genders = ["Mâle", "Femelle", "Sans sexe"];

    private readonly IBankService _bank;
    private readonly IGameDataService _data;
    private readonly Action<HashSet<Guid>?> _apply;
    private readonly Entry _name = Field("Nom du Pokémon");
    private readonly Entry _form = Field("Forme (ex. Alola, Mega)");
    private readonly Picker _type1 = Choice("Type 1", ["—", .. TypeLabels]);
    private readonly Picker _type2 = Choice("Type 2", ["—", .. TypeLabels]);
    private readonly Picker _gender = Choice("Sexe", ["—", .. Genders]);
    private readonly Picker _nature;
    private readonly Picker _ability;
    private readonly List<int> _abilityIds = [];
    private readonly Label _status = new() { FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Color.FromArgb("#4A5560"), HorizontalTextAlignment = TextAlignment.Center };
    private bool _busy;

    public PokemonSearchPanel(IBankService bank, IGameDataService data, Action<HashSet<Guid>?> apply)
    {
        _bank = bank;
        _data = data;
        _apply = apply;
        IsVisible = false;
        BackgroundColor = Color.FromArgb("#99000000");

        var natures = new List<string> { "—" };
        natures.AddRange(data.NatureNames);
        _nature = Choice("Nature", natures);

        // Abilities sorted by name; the picker keeps the id of each line.
        var abilities = new List<string> { "—" };
        _abilityIds.Add(-1);
        foreach (var (name, id) in data.AbilityNames.Select((n, i) => (n, i)).Where(p => p.i > 0 && p.n.Length > 0).OrderBy(p => p.n, StringComparer.OrdinalIgnoreCase))
        {
            abilities.Add(name);
            _abilityIds.Add(id);
        }
        _ability = Choice("Talent", abilities);

        var title = new Label { Text = "Recherche", FontFamily = ShinyUi.FontName, FontSize = 26, TextColor = Color.FromArgb("#2B3A42"), HorizontalTextAlignment = TextAlignment.Center };
        var search = Pill("Rechercher", "#FF5437", Colors.White);
        search.Clicked += async (_, _) => await ApplyAsync();
        var clear = Pill("Effacer", "#E3E8EA", Color.FromArgb("#2B3A42"));
        clear.Clicked += (_, _) =>
        {
            Reset();
            _apply(null);
            IsVisible = false;
        };
        var buttons = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        buttons.Add(clear, 0);
        buttons.Add(search, 1);

        var stack = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(22) };
        stack.Add(title);
        stack.Add(_name);
        stack.Add(new Grid { ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, Children = { _type1, Place(_type2, 1) } });
        stack.Add(_gender);
        stack.Add(_nature);
        stack.Add(_ability);
        stack.Add(_form);
        stack.Add(_status);
        stack.Add(buttons);

        var card = new Border
        {
            BackgroundColor = Colors.White,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 28 },
            Margin = new Thickness(24, 0),
            VerticalOptions = LayoutOptions.Center,
            Content = new ScrollView { Content = stack },
        };
        // A tap on the dark part closes the card.
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => IsVisible = false;
        GestureRecognizers.Add(tap);
        Add(card);
    }

    private static T Place<T>(T view, int column) where T : View
    {
        SetColumn(view, column);
        return view;
    }

    private static Entry Field(string placeholder) => new() { Placeholder = placeholder, FontFamily = ShinyUi.FontName, FontSize = 16, TextColor = Color.FromArgb("#2B3A42") };

    private static Picker Choice(string title, IList<string> items) =>
        new() { Title = title, ItemsSource = items.ToList(), SelectedIndex = 0, FontFamily = ShinyUi.FontName, FontSize = 16, TextColor = Color.FromArgb("#2B3A42"), TitleColor = Color.FromArgb("#7a7b76") };

    private static Button Pill(string text, string back, Color fore) =>
        new() { Text = text, FontFamily = ShinyUi.FontName, FontSize = 17, BackgroundColor = Color.FromArgb(back), TextColor = fore, CornerRadius = 22, HeightRequest = 48 };

    public void Open()
    {
        _status.Text = "";
        IsVisible = true;
    }

    private void Reset()
    {
        _name.Text = "";
        _form.Text = "";
        foreach (var picker in new[] { _type1, _type2, _gender, _nature, _ability }) picker.SelectedIndex = 0;
        _status.Text = "";
    }

    private async Task ApplyAsync()
    {
        if (_busy) return;
        var name = (_name.Text ?? "").Trim();
        var form = (_form.Text ?? "").Trim();
        int? type1 = _type1.SelectedIndex > 0 ? _type1.SelectedIndex : null;
        int? type2 = _type2.SelectedIndex > 0 ? _type2.SelectedIndex : null;
        int? gender = _gender.SelectedIndex > 0 ? _gender.SelectedIndex - 1 : null;
        int? nature = _nature.SelectedIndex > 0 ? _nature.SelectedIndex - 1 : null;
        int? ability = _ability.SelectedIndex > 0 ? _abilityIds[_ability.SelectedIndex] : null;
        if (name.Length == 0 && form.Length == 0 && type1 is null && type2 is null && gender is null && nature is null && ability is null)
        {
            _apply(null);
            IsVisible = false;
            return;
        }

        _busy = true;
        _status.Text = "Recherche…";
        try
        {
            var bank = _bank;
            var data = _data;
            var found = await Task.Run(() => Scan(bank, data, name, form, type1, type2, gender, nature, ability));
            _apply(found);
            _status.Text = "";
            IsVisible = false;
        }
        catch (Exception error)
        {
            AppLog.Warn("search", $"Search failed: {error.Message}");
            _status.Text = "La recherche a échoué.";
        }
        finally
        {
            _busy = false;
        }
    }

    private static HashSet<Guid> Scan(IBankService bank, IGameDataService data, string name, string form,
        int? type1, int? type2, int? gender, int? nature, int? ability)
    {
        var facts = new BankFacts(bank, data);
        var strings = GameInfo.GetStrings("en");
        var formLists = new Dictionary<int, string[]>();
        var found = new HashSet<Guid>();
        foreach (var entry in bank.GetAll())
        {
            var info = entry.Info;
            if (name.Length > 0
                && !info.Nickname.Contains(name, StringComparison.OrdinalIgnoreCase)
                && !facts.SpeciesName(info.Species).Contains(name, StringComparison.OrdinalIgnoreCase)) continue;

            if (type1 is not null || type2 is not null)
            {
                var types = facts.Types(info.Species, info.Form);
                if (type1 is { } a && !types.Contains(a)) continue;
                if (type2 is { } b && !types.Contains(b)) continue;
            }

            if (form.Length > 0)
            {
                if (!formLists.TryGetValue(info.Species, out var list))
                {
                    list = [.. FormConverter.GetFormList((ushort)info.Species, strings.Types, strings.forms, EntityContext.Gen9)];
                    formLists[info.Species] = list;
                }
                var label = info.Form >= 0 && info.Form < list.Length ? list[info.Form] : "";
                if (!label.Contains(form, StringComparison.OrdinalIgnoreCase)) continue;
            }

            if (gender is { } g && facts.Gender(entry) != g) continue;

            if (nature is not null || ability is not null)
            {
                var pk = EntityBytes.Parse(entry, bank.GetData(entry.Id));
                if (pk is null) continue;
                if (nature is { } n && (int)pk.Nature != n) continue;
                if (ability is { } ab && pk.Ability != ab) continue;
            }
            found.Add(entry.Id);
        }
        return found;
    }
}
