using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Tests;

public class InvocationTests
{
    private static Character Warlock(int level, params string[] known)
    {
        var c = CharacterFactory.Create(new NewCharacterOptions("Wil", "Warlock", level, "", ""));
        c.Abilities.Charisma = 18;
        foreach (var k in known) InvocationCatalog.Learn(c, InvocationCatalog.All.Single(i => i.Name == k));
        return c;
    }

    [Fact]
    public void Catalog_IsUnique_AndEverySpellExists()
    {
        Assert.Equal(54, InvocationCatalog.All.Select(i => i.Name).Distinct().Count());
        Assert.Equal(54, InvocationCatalog.All.Count);
        Assert.All(InvocationCatalog.All.Where(i => i.Spell.Length > 0), i => Assert.Contains(SpellCatalog.All, s => s.Name == i.Spell));
        Assert.All(InvocationCatalog.All.Where(i => i.AtWill), i => Assert.NotEmpty(i.Spell));
    }

    [Fact]
    public void KnownAt_Table() =>
        Assert.Equal([0, 2, 2, 2, 3, 3, 4, 4, 5, 5, 5, 6, 6, 6, 7, 7, 7, 8, 8, 8], Enumerable.Range(1, 20).Select(InvocationCatalog.KnownAt));

    [Fact]
    public void AgonizingBlast_AddsCharismaOnce_ToEldritchBlastOnly()
    {
        var blast = new Spell { Name = "Eldritch Blast", Damage = "1d10 force" };
        var bolt = new Spell { Name = "Fire Bolt", Damage = "1d10 fire" };
        Assert.Equal(0, CharacterRules.SpellDamageParts(Warlock(5), blast, 0)![0].Flat);
        var c = Warlock(5, "Agonizing Blast");
        Assert.Equal(4, CharacterRules.SpellDamageParts(c, blast, 0)![0].Flat);
        blast.AddAbilityModifier = true; // ticked by hand before invocations existed
        Assert.Equal(4, CharacterRules.SpellDamageParts(c, blast, 0)![0].Flat);
        Assert.Equal(0, CharacterRules.SpellDamageParts(c, bolt, 0)![0].Flat);
    }

    [Fact]
    public void BeguilingInfluence_GrantsBothSkills_WithoutLoweringExpertise()
    {
        var c = Warlock(5, "Beguiling Influence"); // proficiency +3, Charisma +4
        c.SkillEntry(Skill.Persuasion).Proficiency = ProficiencyLevel.Expertise;
        c.SkillEntry(Skill.Performance).Proficiency = ProficiencyLevel.None;
        Assert.Equal((7, 10, 4), (CharacterRules.SkillModifier(c, Skill.Deception), CharacterRules.SkillModifier(c, Skill.Persuasion),
            CharacterRules.SkillModifier(c, Skill.Performance)));
        c.Features.Clear();
        Assert.Equal(4, CharacterRules.SkillModifier(c, Skill.Deception));
    }

    [Fact]
    public void AtWillSpell_IsFree_EvenWithNoSlots_ButUpcastingSpends()
    {
        var c = Warlock(5, "Fiendish Vigor"); // two level 3 pact slots
        var life = c.Spellcasting.Spells.Single(s => s.Name == "False Life");
        Assert.Equal([1, 3], CharacterRules.CastLevels(c, life));
        Assert.Equal("Cast False Life at will (Fiendish Vigor).", c.CastSpell(life));
        Assert.Equal(0, c.Spellcasting.PactSlots.Expended);
        Assert.Equal("Cast False Life using a level 3 pact slot.", c.CastSpell(life, 3));
        c.Spellcasting.PactSlots.Expended = 2;
        Assert.Equal([1], CharacterRules.CastLevels(c, life));
        c.Features.Clear();
        Assert.StartsWith("No spell slot", c.CastSpell(life));
    }

    [Fact]
    public void OncePerRestSpell_StillSpendsASlot()
    {
        var c = Warlock(7, "Sculptor of Flesh");
        Assert.StartsWith("Cast Polymorph using a level 4 pact slot.", c.CastSpell(c.Spellcasting.Spells.Single(s => s.Name == "Polymorph")));
    }

    [Fact]
    public void Learn_AddsFeatureAndSpellOnce_CastAsWarlock()
    {
        var c = Warlock(2);
        c.Identity.Classes.Insert(0, new ClassLevel { Name = "Wizard", Level = 1, Caster = CasterType.Full, SpellcastingAbility = Ability.Intelligence });
        var armor = InvocationCatalog.All.Single(i => i.Name == "Armor of Shadows");
        InvocationCatalog.Learn(c, armor);
        InvocationCatalog.Learn(c, armor);
        Assert.Equal(FeatureSource.Class, Assert.Single(c.Features, f => f.Name == "Armor of Shadows").Source);
        Assert.Equal("Warlock", Assert.Single(c.Spellcasting.Spells).Class);
    }
}
