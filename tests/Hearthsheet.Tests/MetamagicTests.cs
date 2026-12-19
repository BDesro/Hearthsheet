using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Tests;

public class MetamagicTests
{
    private static Character Sorcerer(int level)
    {
        var c = new Character();
        c.Identity.Classes[0] = new ClassLevel { Name = "Sorcerer", Level = level, Caster = CasterType.Full, SpellcastingAbility = Ability.Charisma };
        CharacterFactory.RecomputeSlots(c);
        return c;
    }

    private static readonly Spell Haste = new() { Name = "Haste", Level = 3, Concentration = true };

    [Fact]
    public void Catalog_HasTenOptions_NoUaNoText()
    {
        Assert.Equal(
            ["Careful", "Distant", "Empowered", "Extended", "Heightened", "Quickened", "Seeking", "Subtle", "Transmuted", "Twinned"],
            MetamagicCatalog.All.Select(o => o.Name).Order());
        Assert.Equal(3, MetamagicCatalog.Find(" heightened ")!.Cost);
        Assert.Null(MetamagicCatalog.Find("Unknown"));
    }

    [Fact]
    public void Twinned_CostsSpellLevel_NotCastLevel()
    {
        var twinned = MetamagicCatalog.Find("Twinned")!;
        Assert.Equal(3, MetamagicCatalog.CostFor(twinned, Haste));
        Assert.Equal(1, MetamagicCatalog.CostFor(twinned, new Spell { Name = "Fire Bolt", Level = 0 }));
        Assert.Equal(2, MetamagicCatalog.CostFor(MetamagicCatalog.Find("Quickened")!, Haste));
    }

    [Fact]
    public void Combination_AllowsEmpoweredPlusOne_Only()
    {
        Assert.True(MetamagicCatalog.IsValidCombination(["Empowered", "Quickened"]));
        Assert.True(MetamagicCatalog.IsValidCombination(["Twinned"]));
        Assert.False(MetamagicCatalog.IsValidCombination(["Twinned", "Quickened"]));
        Assert.False(MetamagicCatalog.IsValidCombination(["Nonsense"]));
    }

    [Fact]
    public void CastSpell_WithMetamagic_SpendsSlotAndPoints_AndNamesThem()
    {
        var c = Sorcerer(7);
        var text = c.CastSpell(Haste, 4, metamagic: ["Twinned"]);
        Assert.Equal("Cast Haste (Twinned, 3 sorcery points) using a level 4 slot. Sorcery Points 4/7 left.", text);
        Assert.Equal(1, c.Spellcasting.SlotLevel(4).Expended);
        Assert.Equal(4, SorceryPoints.Pool(c)!.Current);
    }

    [Fact]
    public void CastSpell_RefusesUnaffordableMetamagic_SpendingNothing()
    {
        var c = Sorcerer(7);
        SorceryPoints.Pool(c)!.Current = 2;
        Assert.Equal("Twinned needs 3 sorcery points; 2 left.", c.CastSpell(Haste, metamagic: ["Twinned"]));
        Assert.Equal("Only one Metamagic option per spell (Empowered can be added to another).",
            c.CastSpell(Haste, metamagic: ["Twinned", "Quickened"]));
        Assert.Equal("No sorcery points pool.", new Character().CastSpell(Haste, metamagic: ["Quickened"]));
        Assert.Equal(0, c.Spellcasting.SlotLevel(3).Expended);
        Assert.Equal("", c.Spellcasting.Concentration);
        Assert.Equal(2, SorceryPoints.Pool(c)!.Current);
    }

    [Fact]
    public void CastSpell_NoSlot_SpendsNoPoints()
    {
        var c = Sorcerer(3); // no level 3 slots
        Assert.StartsWith("No spell slot", c.CastSpell(Haste, metamagic: ["Quickened"]));
        Assert.Equal(3, SorceryPoints.Pool(c)!.Current);
    }

    [Fact]
    public void CastSpell_Cantrip_WithMetamagic()
    {
        var c = Sorcerer(3);
        Assert.Equal("Cast Fire Bolt (Quickened, 2 sorcery points). Sorcery Points 1/3 left.",
            c.CastSpell(new Spell { Name = "Fire Bolt", Level = 0 }, metamagic: ["Quickened"]));
    }
}
