using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Presentation;

/// <summary>Option lists for pickers, shared by every UI.</summary>
public static class Lookups
{
    public sealed record Option(object? Value, string Label);

    public static Ability[] Abilities { get; } = Enum.GetValues<Ability>();

    /// <summary>Abilities plus "none" for nullable ability fields.</summary>
    public static Option[] OptionalAbilities { get; } =
        [new(null, "None"), .. Enum.GetValues<Ability>().Select(a => new Option(a, a.ToString()))];

    public static CasterType[] CasterTypes { get; } = Enum.GetValues<CasterType>();
    public static ProficiencyLevel[] ProficiencyLevels { get; } = Enum.GetValues<ProficiencyLevel>();
    public static ProficiencyCategory[] ProficiencyCategories { get; } = Enum.GetValues<ProficiencyCategory>();
    public static FeatureSource[] FeatureSources { get; } = Enum.GetValues<FeatureSource>();
    public static RecoveryTiming[] RecoveryTimings { get; } = Enum.GetValues<RecoveryTiming>();
    public static ResourceResult[] ResourceResults { get; } = Enum.GetValues<ResourceResult>();
    public static EffectExpiry[] EffectExpiries { get; } = Enum.GetValues<EffectExpiry>();
    public static ModifierKind[] ModifierKinds { get; } = Enum.GetValues<ModifierKind>();
    public static IReadOnlyList<string> StatTargetKeys => StatTargets.All;
    public static IReadOnlyList<string> ClassNames { get; } = Hearthsheet.Core.Content.SrdCatalog.Classes.Select(c => c.Name).ToList();
    public static IReadOnlyList<string> Species { get; } =
        [.. Hearthsheet.Core.Content.SrdCatalog.Species.Concat(Hearthsheet.Core.Content.PublishedContent.Species).Order()];
    public static IReadOnlyList<string> Backgrounds => Hearthsheet.Core.Content.PublishedContent.Backgrounds;
    public static IReadOnlyList<string> SubclassesFor(string? className) => Hearthsheet.Core.Content.PublishedContent.SubclassesFor(className ?? "");
    public static IReadOnlyList<string> Alignments => Hearthsheet.Core.Content.SrdCatalog.Alignments;
    public static IReadOnlyList<int> HitDieSizes => Hearthsheet.Core.Content.SrdCatalog.HitDieSizes;
    public static int[] SpellLevels { get; } = [.. Enumerable.Range(0, 10)];
    public static string[] SpellSchools { get; } =
        ["Abjuration", "Conjuration", "Divination", "Enchantment", "Evocation", "Illusion", "Necromancy", "Transmutation"];

    /// <summary>Spell picker filters: "All" (null), then Cantrip and levels 1–9 / the eight schools.</summary>
    public static Option[] SpellLevelFilters { get; } =
        [new(null, "All levels"), new(0, "Cantrip"), .. Enumerable.Range(1, 9).Select(l => new Option(l, $"Level {l}"))];
    public static Option[] SpellSchoolFilters { get; } = [new(null, "All schools"), .. SpellSchools.Select(s => new Option(s, s))];

    /// <summary>Display text for an enum value (and "—" for none), the same in every UI.</summary>
    public static string Display(object? value) => value switch
    {
        null => "—",
        Skill s => s.DisplayName(),
        Ability a => a.ToString(),
        RecoveryTiming.ShortRest => "Short or long rest",
        RecoveryTiming.LongRest => "Long rest",
        RecoveryTiming.Manual => "Manual",
        ResourceResult.JustShow => "Just show",
        ResourceResult.Heal => "Heal me",
        ResourceResult.TemporaryHp => "Temporary HP",
        EffectExpiry.ShortRest => "Ends on any rest",
        EffectExpiry.LongRest => "Ends on long rest",
        EffectExpiry.Manual => "Until removed",
        ProficiencyLevel.Half => "Half proficiency",
        _ => SplitWords(value.ToString() ?? ""),
    };

    /// <summary>Hover text for a resource: its notes and, when it has a roll, the formula and what it does.</summary>
    public static string? ResourceTooltip(string notes, string roll, ResourceResult result)
    {
        var lines = new List<string>();
        if (notes.Trim().Length > 0) lines.Add(notes.Trim());
        if (roll.Trim().Length > 0)
            lines.Add($"Roll: {roll.Trim()}{(result == ResourceResult.JustShow ? "" : $" ({Display(result)})")}");
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    /// <summary>The formula error for a non-blank roll that can't be read; null for a blank (no roll) or readable one.</summary>
    public static string? RollError(string? roll) =>
        string.IsNullOrWhiteSpace(roll) || ResourceFormula.IsReadable(roll) ? null : ResourceFormula.ReadError;

    private static string SplitWords(string s) =>
        string.Concat(s.Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + ch : ch.ToString()));
}
