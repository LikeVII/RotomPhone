using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>
/// The search of the Pokémon screen, built from the designer's menu: seven rows (name, two types, sex, nature, ability, form);
/// tapping a row opens its list, a cross on the row removes just that filter. The Pokémon that do not match are drawn black
/// in the boxes and the boxes holding a match are highlighted.
/// </summary>
public sealed class PokemonSearchPanel : Grid
{
    private static readonly Color Red = Color.FromArgb("#EA4A67");
    private static readonly Color Pink = Color.FromArgb("#E9B5B5");
    private static readonly Color Ink = Color.FromArgb("#2B3A42");

    private static readonly string[] TypeLabels =
    [
        "Normal", "Combat", "Vol", "Poison", "Sol", "Roche", "Insecte", "Spectre", "Acier",
        "Feu", "Eau", "Plante", "Électrik", "Psy", "Glace", "Dragon", "Ténèbres", "Fée",
    ];

    private static readonly string[] Genders = ["Mâle", "Femelle", "Sans sexe"];

    private static readonly string[] NatureLabels =
    [
        "Hardi", "Solo", "Brave", "Rigide", "Mauvais", "Assuré", "Docile", "Relax", "Malin", "Lâche", "Timide", "Pressé", "Sérieux",
        "Jovial", "Naïf", "Modeste", "Doux", "Discret", "Pudique", "Foufou", "Calme", "Gentil", "Malpoli", "Prudent", "Bizarre",
    ];

    private static readonly (string Key, string Label)[] Forms =
    [
        ("mega", "Méga-Évolution"), ("shiny", "Chromatique"), ("alola", "Forme d'Alola"), ("galar", "Forme de Galar"),
        ("hisui", "Forme de Hisui"), ("paldea", "Forme de Paldea"), ("all", "Toutes les formes"),
    ];

    private static readonly string[] TypeFiles =
    [
        "normal", "fighting", "flying", "poison", "ground", "rock", "bug", "ghost", "steel",
        "fire", "water", "grass", "electric", "psychic", "ice", "dragon", "dark", "fairy",
    ];

    private static readonly GameStrings French = GameInfo.GetStrings("fr");

    private readonly IBankService _bank;
    private readonly IGameDataService _data;
    private readonly Action<HashSet<Guid>?> _apply;
    private readonly Label _title = new() { FontFamily = ShinyUi.FontName, FontSize = 20, TextColor = Ink, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label _status = new() { FontFamily = ShinyUi.FontName, FontSize = 13, TextColor = Color.FromArgb("#4A5560"), HorizontalTextAlignment = TextAlignment.Center };
    private readonly List<(Label Value, Label Cross, Func<string?> Text)> _rows = [];
    private readonly Grid _popup = new() { IsVisible = false, BackgroundColor = Color.FromArgb("#66000000") };
    private bool _busy;

    private string _name = "";
    private int? _type1, _type2, _gender, _nature, _ability;
    private string? _form;

    public PokemonSearchPanel(IBankService bank, IGameDataService data, Action<HashSet<Guid>?> apply)
    {
        _bank = bank;
        _data = data;
        _apply = apply;
        IsVisible = false;
        BackgroundColor = Color.FromArgb("#99000000");

        var rows = new VerticalStackLayout { Spacing = 10 };
        rows.Add(_title);
        rows.Add(Row("Nom du Pokémon", () => _name.Length > 0 ? _name : null, OpenName, () => _name = ""));
        rows.Add(Row("Type 1", () => _type1 is { } t ? TypeLabels[t - 1] : null, () => OpenTypes(true), () => _type1 = null));
        rows.Add(Row("Type 2", () => _type2 is { } t ? TypeLabels[t - 1] : null, () => OpenTypes(false), () => _type2 = null));
        rows.Add(Row("Sexe", () => _gender is { } g ? Genders[g] : null, OpenGenders, () => _gender = null));
        rows.Add(Row("Nature", () => _nature is { } n ? NatureLabels[n] : null, OpenNatures, () => _nature = null));
        rows.Add(Row("Talent", () => _ability is { } a && a < French.abilitylist.Length ? French.abilitylist[a] : null, OpenAbilities, () => _ability = null));
        rows.Add(Row("Forme", () => _form is { } f ? Forms.First(x => x.Key == f).Label : null, OpenForms, () => _form = null));
        rows.Add(_status);

        var search = Pill("Rechercher", "#EA4A67", Colors.White);
        search.Clicked += async (_, _) => await ApplyAsync();
        var clear = Pill("Tout effacer", "#FFFFFF", Ink);
        clear.Clicked += (_, _) =>
        {
            _name = "";
            _type1 = _type2 = _gender = _nature = _ability = null;
            _form = null;
            _apply(null);
            IsVisible = false;
        };
        var buttons = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        buttons.Add(clear, 0);
        buttons.Add(search, 1);
        rows.Add(buttons);

        var card = new Border
        {
            BackgroundColor = Color.FromArgb("#E8E8E8"),
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
            Margin = new Thickness(26, 0),
            Padding = new Thickness(12),
            VerticalOptions = LayoutOptions.Center,
            Content = rows,
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer()); // taps on the card do not close it
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => IsVisible = false;
        GestureRecognizers.Add(tap);
        Add(card);

        var popupTap = new TapGestureRecognizer();
        popupTap.Tapped += (_, _) => _popup.IsVisible = false;
        _popup.GestureRecognizers.Add(popupTap);
        Add(_popup);
    }

    private static Button Pill(string text, string back, Color fore) =>
        new() { Text = text, FontFamily = ShinyUi.FontName, FontSize = 15, BackgroundColor = Color.FromArgb(back), TextColor = fore, CornerRadius = 20, HeightRequest = 42 };

    private View Row(string label, Func<string?> text, Action open, Action clear)
    {
        var left = new Border
        {
            BackgroundColor = Red, StrokeThickness = 0, WidthRequest = 112, HeightRequest = 38,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(19, 0, 19, 0) },
            Content = new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 13, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var value = new Label { Text = "—", FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        var cross = new Label { Text = "✕", FontSize = 15, TextColor = Colors.White, IsVisible = false, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(10, 0) };
        var inner = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, Padding = new Thickness(14, 0, 4, 0) };
        inner.Add(value, 0);
        inner.Add(cross, 1);
        var right = new Border
        {
            BackgroundColor = Pink, StrokeThickness = 0, HeightRequest = 38,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(0, 19, 0, 19) },
            Content = inner,
        };
        var crossTap = new TapGestureRecognizer();
        crossTap.Tapped += (_, _) => { clear(); Redraw(); };
        cross.GestureRecognizers.Add(crossTap);
        var openTap = new TapGestureRecognizer();
        openTap.Tapped += (_, _) => open();
        left.GestureRecognizers.Add(openTap);
        right.GestureRecognizers.Add(openTap);
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        row.Add(left, 0);
        row.Add(right, 1);
        _rows.Add((value, cross, text));
        return row;
    }

    private void Redraw()
    {
        var count = 0;
        foreach (var (value, cross, text) in _rows)
        {
            var t = text();
            value.Text = t ?? "—";
            cross.IsVisible = t is not null;
            if (t is not null) count++;
        }
        _title.Text = count > 0 ? $"Recherche ({count})" : "Recherche";
    }

    public void Open()
    {
        _status.Text = "";
        _popup.IsVisible = false;
        Redraw();
        IsVisible = true;
    }

    // ── The lists that open when a row is tapped ─────────────────────────────

    private void ShowList(bool withText, string typed, Func<string, IReadOnlyList<(string Text, string? Icon, Action Pick)>> build)
    {
        var list = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(12, 10) };

        void Fill(string text)
        {
            list.Children.Clear();
            foreach (var (label, icon, pick) in build(text))
            {
                var line = new HorizontalStackLayout { Spacing = 10, VerticalOptions = LayoutOptions.Center };
                if (icon is not null)
                    line.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync(icon).GetAwaiter().GetResult()), WidthRequest = 28, HeightRequest = 28 });
                line.Add(new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center });
                var pill = new Border
                {
                    BackgroundColor = Pink, StrokeThickness = 0, HeightRequest = 38, Padding = new Thickness(16, 0),
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 19 },
                    Content = line,
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) =>
                {
                    pick();
                    _popup.IsVisible = false;
                    Redraw();
                };
                pill.GestureRecognizers.Add(tap);
                list.Add(pill);
            }
        }

        var body = new VerticalStackLayout();
        Entry? entry = null;
        if (withText)
        {
            entry = new Entry
            {
                Placeholder = "Saisissez votre texte ici.", Text = typed, FontFamily = ShinyUi.FontName, FontSize = 14,
                BackgroundColor = Colors.White, TextColor = Ink, HeightRequest = 40,
            };
            entry.TextChanged += (_, args) => Fill(args.NewTextValue ?? "");
            body.Add(new Border { BackgroundColor = Red, StrokeThickness = 0, Padding = new Thickness(12, 8), Content = entry });
        }
        Fill(typed);
        body.Add(new ScrollView { Content = list, HeightRequest = withText ? 300 : 440 });
        var card = new Border
        {
            BackgroundColor = Colors.White, StrokeThickness = 0, Margin = new Thickness(40, 0), VerticalOptions = withText ? LayoutOptions.Start : LayoutOptions.Center,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Content = body,
        };
        if (withText) card.Margin = new Thickness(40, 80, 40, 0);
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        _popup.Children.Clear();
        _popup.Add(card);
        _popup.IsVisible = true;
        if (entry is not null) Dispatcher.Dispatch(() => entry.Focus());
    }

    private void OpenName()
    {
        var present = _bank.GetAll().Select(e => e.Info.Species).Distinct()
            .Where(id => id > 0 && id < French.specieslist.Length && French.specieslist[id].Length > 0)
            .Select(id => French.specieslist[id]).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        // Only the keyboard at first; the list appears as letters are written.
        ShowList(true, _name, typed =>
        {
            var wanted = typed.Trim();
            var items = new List<(string, string?, Action)>();
            if (wanted.Length == 0) return items;
            items.Add(($"« {wanted} »", null, () => _name = wanted));
            foreach (var n in present.Where(n => n.Contains(wanted, StringComparison.OrdinalIgnoreCase)))
            {
                var name = n;
                items.Add((name, null, () => _name = name));
            }
            return items;
        });
    }

    private void OpenTypes(bool first)
    {
        var items = new List<(string, string?, Action)> { ("—", null, () => { if (first) _type1 = null; else _type2 = null; }) };
        for (var i = 0; i < TypeLabels.Length; i++)
        {
            var id = i + 1;
            items.Add((TypeLabels[i], $"rotomphone/shell/home_type_{TypeFiles[i]}.png", () => { if (first) _type1 = id; else _type2 = id; }));
        }
        ShowList(false, "", _ => items);
    }

    private void OpenGenders()
    {
        var items = new List<(string, string?, Action)> { ("—", null, () => _gender = null) };
        for (var i = 0; i < Genders.Length; i++)
        {
            var id = i;
            items.Add((Genders[i], null, () => _gender = id));
        }
        ShowList(false, "", _ => items);
    }

    private void OpenNatures()
    {
        var items = new List<(string, string?, Action)> { ("—", null, () => _nature = null) };
        for (var i = 0; i < NatureLabels.Length; i++)
        {
            var id = i;
            items.Add((NatureLabels[i], null, () => _nature = id));
        }
        ShowList(false, "", _ => items);
    }

    private void OpenAbilities()
    {
        var all = French.abilitylist.Select((n, i) => (Name: n, Id: i)).Where(p => p.Id > 0 && p.Name.Length > 0)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

        ShowList(true, "", typed =>
        {
            var items = new List<(string, string?, Action)> { ("—", null, () => _ability = null) };
            foreach (var (name, id) in all.Where(p => typed.Trim().Length == 0 || p.Name.Contains(typed.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var abilityId = id;
                items.Add((name, null, () => _ability = abilityId));
            }
            return items;
        });
    }

    private void OpenForms()
    {
        var items = new List<(string, string?, Action)> { ("—", null, () => _form = null) };
        foreach (var (key, label) in Forms)
        {
            var k = key;
            items.Add((label, null, () => _form = k));
        }
        ShowList(false, "", _ => items);
    }

    private async Task ApplyAsync()
    {
        if (_busy) return;
        if (_name.Length == 0 && _form is null && _type1 is null && _type2 is null && _gender is null && _nature is null && _ability is null)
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
            var (name, form, t1, t2, g, n, a) = (_name, _form, _type1, _type2, _gender, _nature, _ability);
            var found = await Task.Run(() => Scan(bank, data, name, form, t1, t2, g, n, a));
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

    private static HashSet<Guid> Scan(IBankService bank, IGameDataService data, string name, string? form,
        int? type1, int? type2, int? gender, int? nature, int? ability)
    {
        var facts = new BankFacts(bank, data);
        var strings = GameInfo.GetStrings("en");
        var formLists = new Dictionary<(int, int), string[]>();
        var found = new HashSet<Guid>();
        foreach (var entry in bank.GetAll())
        {
            var info = entry.Info;
            if (name.Length > 0
                && !info.Nickname.Contains(name, StringComparison.OrdinalIgnoreCase)
                && !facts.SpeciesName(info.Species).Contains(name, StringComparison.OrdinalIgnoreCase)
                && !(info.Species < French.specieslist.Length && French.specieslist[info.Species].Contains(name, StringComparison.OrdinalIgnoreCase))) continue;

            if (type1 is not null || type2 is not null)
            {
                var types = facts.Types(info.Species, info.Form);
                if (type1 is { } a && !types.Contains(a)) continue;
                if (type2 is { } b && !types.Contains(b)) continue;
            }

            if (form is not null)
            {
                if (form == "shiny") { if (!info.Shiny) continue; }
                else if (form == "all") { if (info.Form <= 0) continue; }
                else
                {
                    // Form numbers mean the same thing in every game, but PKHeX only names the megas in the older
                    // lists, and the regional forms only in the newer ones: read the label in each of them.
                    string FormLabel(EntityContext context)
                    {
                        var key = (info.Species, (int)context);
                        if (!formLists.TryGetValue(key, out var list))
                        {
                            list = [.. FormConverter.GetFormList((ushort)info.Species, strings.Types, strings.forms, context)];
                            formLists[key] = list;
                        }
                        return info.Form >= 0 && info.Form < list.Length ? list[info.Form] : "";
                    }

                    var labels = new[] { FormLabel(EntityContext.Gen9), FormLabel(EntityContext.Gen8), FormLabel(EntityContext.Gen7), FormLabel(EntityContext.Gen6) };
                    bool Has(string token) => labels.Any(l => l.Contains(token, StringComparison.OrdinalIgnoreCase));
                    var regional = Has("Alola") || Has("Galar") || Has("Hisui") || Has("Paldea") || Has("Gmax") || Has("Gigantamax");
                    var ok = form switch
                    {
                        "mega" => Has("Mega") || Has("Primal") || (info.Form > 0 && !regional && FormInfo.HasMegaForm((ushort)info.Species)),
                        "alola" => Has("Alola"),
                        "galar" => Has("Galar"),
                        "hisui" => Has("Hisui"),
                        _ => Has("Paldea"),
                    };
                    if (!ok) continue;
                }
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
