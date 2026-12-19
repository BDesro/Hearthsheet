using System.Text.Json;
using System.Text.Json.Serialization;
using Hearthsheet.Core.Domain;

namespace Hearthsheet.Core.Content;

/// <summary>A Metamagic option: its name and sorcery point cost only (see NOTICE.md).</summary>
public sealed record MetamagicOption
{
    public string Name { get; init; } = "";
    public int Cost { get; init; }
    /// <summary>Twinned: costs the spell's level (1 for a cantrip) instead of <see cref="Cost"/>.</summary>
    public bool CostsSpellLevel { get; init; }
}

/// <summary>The bundled Metamagic options (Content/metamagic.json), 2014 PHB and Tasha's.</summary>
public static class MetamagicCatalog
{
    public const string Empowered = "Empowered";

    private static readonly Lazy<IReadOnlyList<MetamagicOption>> Options = new(Load);

    public static IReadOnlyList<MetamagicOption> All => Options.Value;

    public static MetamagicOption? Find(string name) =>
        All.FirstOrDefault(o => o.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The spell's own level, not the slot it is cast with, for Twinned.</summary>
    public static int CostFor(MetamagicOption o, Spell s) => o.CostsSpellLevel ? Math.Max(1, s.Level) : o.Cost;

    /// <summary>2014: one option per spell, except Empowered, which can be added to another. Unknown names are invalid.</summary>
    public static bool IsValidCombination(IReadOnlyCollection<string> names) =>
        names.All(n => Find(n) is not null) &&
        names.Count(n => !n.Trim().Equals(Empowered, StringComparison.OrdinalIgnoreCase)) <= 1;

    private static IReadOnlyList<MetamagicOption> Load()
    {
        using var stream = typeof(MetamagicCatalog).Assembly.GetManifestResourceStream("Hearthsheet.Core.Content.metamagic.json")
            ?? throw new InvalidOperationException("Embedded metamagic.json is missing.");
        return JsonSerializer.Deserialize(stream, MetamagicJsonContext.Default.ListMetamagicOption) ?? [];
    }
}

// Source-generated so the web build's trimming keeps every property.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<MetamagicOption>))]
internal sealed partial class MetamagicJsonContext : JsonSerializerContext;
