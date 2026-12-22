using System.Text.Json;
using System.Text.Json.Serialization;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Core.Content;

/// <summary>An Eldritch Invocation: its name, prerequisites and the spell it grants, no description text (see NOTICE.md).</summary>
public sealed record Invocation
{
    public string Name { get; init; } = "";
    // The source-generated reader sets properties the JSON leaves out to null, hence the ?? "" below.
    /// <summary>The Warlock level it needs; 0 is none.</summary>
    public int Level { get; init; }
    /// <summary>The pact boon or cantrip it needs; empty is none.</summary>
    public string Requires { get; init => field = value ?? ""; } = "";
    /// <summary>The spell it lets the warlock cast; empty is none.</summary>
    public string Spell { get; init => field = value ?? ""; } = "";
    /// <summary><see cref="Spell"/> is cast without a slot; otherwise once per long rest with one.</summary>
    public bool AtWill { get; init; }
}

/// <summary>
/// The bundled Eldritch Invocations (Content/invocations.json), 2014 PHB, Xanathar's and Tasha's. A character knows one
/// when they have a <see cref="Feature"/> with its name, so it shows on the sheet and can hold the player's notes.
/// </summary>
public static class InvocationCatalog
{
    public const string AgonizingBlast = "Agonizing Blast", BeguilingInfluence = "Beguiling Influence";

    private static readonly Lazy<IReadOnlyList<Invocation>> Invocations = new(Load);

    public static IReadOnlyList<Invocation> All => Invocations.Value;

    public static IEnumerable<Feature> FeaturesFor(Character c, string name) => c.Features.Where(f => Same(f.Name, name));

    public static bool Knows(Character c, string name) => FeaturesFor(c, name).Any();

    /// <summary>The known invocation that casts this spell without a slot, or null.</summary>
    public static Invocation? AtWill(Character c, Spell spell) => spell.Level == 0 ? null
        : All.FirstOrDefault(i => i.AtWill && Same(spell.Name, i.Spell) && Knows(c, i.Name));

    public static int WarlockLevel(Character c) => CharacterRules.LevelIn(c, "Warlock");

    /// <summary>Invocations a Warlock of this level knows (2014).</summary>
    public static int KnownAt(int warlockLevel) => warlockLevel switch
    {
        >= 18 => 8, >= 15 => 7, >= 12 => 6, >= 9 => 5, >= 7 => 4, >= 5 => 3, >= 2 => 2, _ => 0,
    };

    /// <summary>Adds the invocation as a class feature, and the spell it grants when the character doesn't have it.</summary>
    public static void Learn(Character c, Invocation invocation)
    {
        if (!Knows(c, invocation.Name)) c.Features.Add(new Feature { Name = invocation.Name, Source = FeatureSource.Class });
        if (invocation.Spell.Length == 0 || c.Spellcasting.Spells.Any(s => Same(s.Name, invocation.Spell))) return;
        var spell = SpellCatalog.ToSpell(c, SpellCatalog.All.First(s => s.Name == invocation.Spell));
        // Often not on the Warlock list, but always cast as one.
        if (c.Identity.Classes.Count(e => e.SpellcastingAbility is not null) > 1
            && c.Identity.Classes.FirstOrDefault(e => Same(e.Name, "Warlock")) is { } warlock) spell.Class = warlock.Name.Trim();
        c.Spellcasting.Spells.Add(spell);
    }

    private static bool Same(string a, string b) => a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<Invocation> Load()
    {
        using var stream = typeof(InvocationCatalog).Assembly.GetManifestResourceStream("Hearthsheet.Core.Content.invocations.json")
            ?? throw new InvalidOperationException("Embedded invocations.json is missing.");
        return JsonSerializer.Deserialize(stream, InvocationJsonContext.Default.ListInvocation) ?? [];
    }
}

// Source-generated so the web build's trimming keeps every property.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<Invocation>))]
internal sealed partial class InvocationJsonContext : JsonSerializerContext;
