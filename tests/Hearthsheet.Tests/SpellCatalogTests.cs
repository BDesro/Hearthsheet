using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Tests;

public class SpellCatalogTests
{
    private static readonly string[] Schools =
        ["Abjuration", "Conjuration", "Divination", "Enchantment", "Evocation", "Illusion", "Necromancy", "Transmutation"];

    private static Character With(params (string Class, string Subclass)[] classes)
    {
        var c = new Character();
        c.Identity.Classes.Clear();
        foreach (var (name, sub) in classes) c.Identity.Classes.Add(new ClassLevel { Name = name, Subclass = sub, Level = 5 });
        return c;
    }

    private static CatalogSpell Named(string name) => SpellCatalog.All.Single(s => s.Name == name);

    [Fact]
    public void Catalog_Loads_NoUa_AndEveryEntryHasLevelAndSchool()
    {
        Assert.True(SpellCatalog.All.Count > 400);
        Assert.DoesNotContain(SpellCatalog.All, s => s.Name.Contains("(UA)"));
        Assert.All(SpellCatalog.All, s =>
        {
            Assert.InRange(s.Level, 0, 9);
            Assert.Contains(s.School, Schools);
        });
    }

    [Fact]
    public void Catalog_DamageText_AllParses()
    {
        Assert.All(SpellCatalog.All, s =>
        {
            Assert.NotNull(DamageText.TryParse(s.Damage));
            Assert.NotNull(DamageText.TryParse(s.UpcastDamage));
        });
    }

    [Fact]
    public void Fireball_HasSrdMechanics()
    {
        var f = Named("Fireball");
        Assert.Equal("8d6 fire", f.Damage);
        Assert.Equal("1d6 fire", f.UpcastDamage);
        Assert.Equal(Ability.Dexterity, f.Save);
        Assert.Contains("Wizard", f.Classes);
        Assert.Contains("Sorcerer", f.Classes);
    }

    [Fact]
    public void SpellLists_MapThirdCastersToWizard()
    {
        Assert.Equal(["Wizard"], SpellCatalog.SpellListsFor(With(("Fighter", " eldritch knight "))));
        Assert.Equal(["Wizard"], SpellCatalog.SpellListsFor(With(("Rogue", "Arcane Trickster"))));
        Assert.Empty(SpellCatalog.SpellListsFor(With(("Fighter", "Champion"))));
    }

    [Fact]
    public void CanCast_IsCaseInsensitive()
    {
        Assert.True(SpellCatalog.CanCast(With(("wizard ", "")), Named("Fireball")));
        Assert.False(SpellCatalog.CanCast(With(("Cleric", "")), Named("Fireball")));
    }

    [Fact]
    public void ToSpell_CopiesMechanics_AndSetsClassOnlyWhenUnambiguous()
    {
        var multi = With(("Cleric", ""), ("Wizard", ""));
        var fireball = SpellCatalog.ToSpell(multi, Named("Fireball"));
        Assert.Equal("Wizard", fireball.Class);
        Assert.Equal((3, "8d6 fire", "1d6 fire", Ability.Dexterity, true), (fireball.Level, fireball.Damage, fireball.UpcastDamage, fireball.Save, fireball.Prepared));

        var shared = SpellCatalog.All.First(s => s.Classes.Contains("Cleric") && s.Classes.Contains("Wizard"));
        Assert.Equal("", SpellCatalog.ToSpell(multi, shared).Class);
        Assert.Equal("", SpellCatalog.ToSpell(With(("Wizard", "")), Named("Fireball")).Class);

        var cure = SpellCatalog.ToSpell(multi, Named("Cure Wounds"));
        Assert.True(cure.Healing && cure.AddAbilityModifier);
    }
}
