using System.Windows.Input;
using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;

namespace Hearthsheet.Presentation;

/// <summary>One catalog spell in the picker.</summary>
public sealed class SpellPickerRow(CatalogSpell spell) : Observable
{
    private static readonly string[] Ordinals = ["Cantrip", "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th", "9th"];

    public CatalogSpell Spell { get; } = spell;
    public string LevelText => Ordinals[Spell.Level];
    /// <summary>"C" for concentration, "R" for ritual, both as "C R".</summary>
    public string Tags => string.Join(" ", new[] { Spell.Concentration ? "C" : "", Spell.Ritual ? "R" : "" }.Where(t => t.Length > 0));
    public string ClassesText => string.Join(", ", Spell.Classes);
    /// <summary>The character already has a spell with this name.</summary>
    public bool AlreadyAdded { get; set => Set(ref field, value); }
}

/// <summary>
/// Browse the built-in spells, by default only those the character's classes can cast, and copy them onto the
/// character. Stays open for several adds; the caller decides what to log from <see cref="SpellAdded"/>.
/// </summary>
public sealed class SpellPickerViewModel : Observable
{
    private readonly Character _character;
    private readonly List<SpellPickerRow> _all;

    public SpellPickerViewModel(Character c)
    {
        _character = c;
        HasSpellLists = SpellCatalog.SpellListsFor(c).Count > 0;
        _all = [.. SpellCatalog.All.OrderBy(s => s.Level).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s => new SpellPickerRow(s))];
        foreach (var row in _all) row.AlreadyAdded = Has(row.Spell.Name);
        MyClassesOnly = HasSpellLists;
        Add = new RelayCommand<SpellPickerRow>(DoAdd, r => !r.AlreadyAdded);
        Refresh();
    }

    public bool HasSpellLists { get; }

    /// <summary>Only spells the character's classes can cast; can't be turned on without a spell list.</summary>
    public bool MyClassesOnly { get; set { if (Set(ref field, value && HasSpellLists)) Refresh(); } }

    /// <summary>Null shows every level.</summary>
    public int? Level { get; set { if (Set(ref field, value)) Refresh(); } }

    /// <summary>Null or empty shows every school.</summary>
    public string? School { get; set { if (Set(ref field, value)) Refresh(); } }

    public string Search { get; set { if (Set(ref field, value ?? "")) Refresh(); } } = "";

    public IReadOnlyList<SpellPickerRow> Rows { get; private set; } = [];

    public ICommand Add { get; }

    /// <summary>"Added Fireball." after an add; null before the first.</summary>
    public string? LastAdded { get; private set => Set(ref field, value); }

    /// <summary>Raised with each spell added, after it is on the character.</summary>
    public event Action<Spell>? SpellAdded;

    private bool Has(string name) =>
        _character.Spellcasting.Spells.Any(s => string.Equals(s.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));

    private void DoAdd(SpellPickerRow row)
    {
        if (row.AlreadyAdded) return;
        var spell = SpellCatalog.ToSpell(_character, row.Spell);
        _character.Spellcasting.Spells.Add(spell);
        row.AlreadyAdded = true;
        LastAdded = $"Added {spell.Name}.";
        CommandRequery.Raise();
        SpellAdded?.Invoke(spell);
    }

    private void Refresh()
    {
        var search = Search.Trim();
        Rows = _all.Where(r =>
                (!MyClassesOnly || SpellCatalog.CanCast(_character, r.Spell))
                && (Level is null || r.Spell.Level == Level)
                && (string.IsNullOrEmpty(School) || string.Equals(r.Spell.School, School, StringComparison.OrdinalIgnoreCase))
                && (search.Length == 0 || r.Spell.Name.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Raise(nameof(Rows));
    }
}
