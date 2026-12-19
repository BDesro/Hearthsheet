using System.Text.Json;
using System.Text.Json.Serialization;
using Hearthsheet.Core.Domain;

namespace Hearthsheet.Core.Content;

/// <summary>One built-in spell: names and mechanical facts only, no description text (see NOTICE.md).</summary>
public sealed record CatalogSpell
{
    public string Name { get; init; } = "";
    public int Level { get; init; }
    public string School { get; init; } = "";
    public string CastingTime { get; init; } = "";
    public string Range { get; init; } = "";
    public string Components { get; init; } = "";
    public string Duration { get; init; } = "";
    public bool Concentration { get; init; }
    public bool Ritual { get; init; }
    /// <summary>The classes whose spell list has it, e.g. "Wizard".</summary>
    public string[] Classes { get; init; } = [];
    public string Damage { get; init; } = "";
    public string UpcastDamage { get; init; } = "";
    public bool SpellAttack { get; init; }
    public Ability? Save { get; init; }
    public bool Healing { get; init; }
    public bool AddAbilityModifier { get; init; }
}

/// <summary>The bundled spell list (Content/spells.json) and which of it a character's classes can cast.</summary>
public static class SpellCatalog
{
    private static readonly Lazy<IReadOnlyList<CatalogSpell>> Spells = new(Load);

    public static IReadOnlyList<CatalogSpell> All => Spells.Value;

    /// <summary>The spell lists the character's classes use; an Eldritch Knight or Arcane Trickster uses the Wizard's.</summary>
    public static IReadOnlySet<string> SpellListsFor(Character c) =>
        c.Identity.Classes.Select(ListFor).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool CanCast(Character c, CatalogSpell s)
    {
        var lists = SpellListsFor(c);
        return s.Classes.Any(lists.Contains);
    }

    /// <summary>
    /// The character's own copy, marked prepared. <see cref="Spell.Class"/> is set only for a multiclass caster when
    /// exactly one of their classes has the spell; otherwise it stays blank (the primary caster).
    /// </summary>
    public static Spell ToSpell(Character c, CatalogSpell s)
    {
        var casters = c.Identity.Classes.Where(e => ListFor(e) is not null).ToList();
        var having = casters.Where(e => s.Classes.Contains(ListFor(e)!, StringComparer.OrdinalIgnoreCase)).ToList();
        return new Spell
        {
            Name = s.Name, Level = s.Level, School = s.School, CastingTime = s.CastingTime, Range = s.Range,
            Components = s.Components, Duration = s.Duration, Concentration = s.Concentration, Ritual = s.Ritual,
            Damage = s.Damage, UpcastDamage = s.UpcastDamage, SpellAttack = s.SpellAttack, Save = s.Save,
            Healing = s.Healing, AddAbilityModifier = s.AddAbilityModifier, Prepared = true,
            Class = casters.Count > 1 && having.Count == 1 ? having[0].Name.Trim() : "",
        };
    }

    private static readonly string[] ListClasses = ["Artificer", "Bard", "Cleric", "Druid", "Paladin", "Ranger", "Sorcerer", "Warlock", "Wizard"];

    private static string? ListFor(ClassLevel e)
    {
        var name = e.Name.Trim();
        var sub = e.Subclass.Trim();
        if (name.Equals("Fighter", StringComparison.OrdinalIgnoreCase) && sub.Equals("Eldritch Knight", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Rogue", StringComparison.OrdinalIgnoreCase) && sub.Equals("Arcane Trickster", StringComparison.OrdinalIgnoreCase))
            return "Wizard";
        return ListClasses.FirstOrDefault(l => l.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<CatalogSpell> Load()
    {
        using var stream = typeof(SpellCatalog).Assembly.GetManifestResourceStream("Hearthsheet.Core.Content.spells.json")
            ?? throw new InvalidOperationException("Embedded spells.json is missing.");
        return JsonSerializer.Deserialize(stream, SpellCatalogJsonContext.Default.ListCatalogSpell) ?? [];
    }
}

// Source-generated so the web build's trimming keeps every property.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<CatalogSpell>))]
internal sealed partial class SpellCatalogJsonContext : JsonSerializerContext;
