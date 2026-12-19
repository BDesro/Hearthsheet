using System.Text.Json.Nodes;
using Hearthsheet.Core.Application;
using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;
using Hearthsheet.Core.Serialization;

namespace Hearthsheet.Tests;

public class SorceryPointsTests
{
    private static Character Sorcerer(int level, string name = "Sorcerer")
    {
        var c = new Character();
        c.Identity.Classes[0] = new ClassLevel { Name = name, Level = level, Caster = CasterType.Full, SpellcastingAbility = Ability.Charisma };
        CharacterFactory.RecomputeSlots(c);
        return c;
    }

    private static Resource Pool(Character c) => SorceryPoints.Pool(c)!;

    [Fact]
    public void Sorcerer1_HasNoPool()
    {
        Assert.Null(SorceryPoints.Pool(Sorcerer(1)));
        Assert.Empty(Sorcerer(1).Resources);
    }

    [Fact]
    public void Sorcerer2_CreatesFullPool()
    {
        var p = Pool(Sorcerer(2));
        Assert.Equal(("Sorcery Points", 2, 2, RecoveryTiming.LongRest, "Sorcerer"), (p.Name, p.Current, p.Maximum, p.Recovery, p.Source));
    }

    [Fact]
    public void HandEdit_SetsMaximum_AndClampsWithoutGranting()
    {
        var c = Sorcerer(5);
        c.Identity.Classes[0].Level = 3;
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal((3, 3), (Pool(c).Current, Pool(c).Maximum));
        c.Identity.Classes[0].Level = 5;
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal((3, 5), (Pool(c).Current, Pool(c).Maximum));
    }

    [Fact]
    public void LevelUp_GrantsTheNewPoint()
    {
        var c = Sorcerer(4);
        Pool(c).Current = 1;
        CharacterFactory.LevelUp(c, "Sorcerer", new());
        Assert.Equal((2, 5), (Pool(c).Current, Pool(c).Maximum));
    }

    [Fact]
    public void Multiclass_CountsOnlySorcererLevels()
    {
        var c = Sorcerer(3, " sorcerer ");
        c.Identity.Classes.Add(new ClassLevel { Name = "Wizard", Level = 5 });
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal(3, SorceryPoints.SorcererLevel(c));
        Assert.Equal(3, Pool(c).Maximum);
    }

    [Fact]
    public void DroppingBelow2_ReleasesWithoutDeleting()
    {
        var c = Sorcerer(3);
        c.Identity.Classes[0].Level = 1;
        CharacterFactory.RecomputeSlots(c);
        var row = Assert.Single(c.Resources);
        Assert.Equal("", row.Source);
        Assert.Null(SorceryPoints.Pool(c));
    }

    [Fact]
    public void Raising_AdoptsTheReleasedOrHandMadeRow()
    {
        var c = Sorcerer(1);
        c.Resources.Add(new Resource { Name = " sorcery points ", Maximum = 9, Current = 4 });
        c.Identity.Classes[0].Level = 3;
        CharacterFactory.RecomputeSlots(c);
        var row = Assert.Single(c.Resources);
        Assert.Equal(("Sorcerer", 3, 3), (row.Source, row.Current, row.Maximum));
    }

    [Fact]
    public void RenamedPool_StaysManaged()
    {
        var c = Sorcerer(3);
        Pool(c).Name = "Font";
        c.Identity.Classes[0].Level = 4;
        CharacterFactory.RecomputeSlots(c);
        Assert.Single(c.Resources);
        Assert.Equal(4, Pool(c).Maximum);
    }

    [Fact]
    public void DeletedPool_ReturnsOnNextRecompute()
    {
        var c = Sorcerer(3);
        c.Resources.Clear();
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal(3, Pool(c).Maximum);
    }

    [Fact]
    public void DuplicateManagedRows_ManagesFirstOnly()
    {
        var c = Sorcerer(3);
        var second = new Resource { Name = "Sorcery Points", Source = "Sorcerer", Maximum = 9, Current = 9 };
        c.Resources.Add(second);
        c.Identity.Classes[0].Level = 4;
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal(4, c.Resources[0].Maximum);
        Assert.Equal((9, 9), (second.Current, second.Maximum));
    }

    [Fact]
    public void Session_GivesAnExistingSorcererAPool_WithoutTouchingSlots()
    {
        var c = new Character();
        c.Identity.Classes[0] = new ClassLevel { Name = "Sorcerer", Level = 5, Caster = CasterType.Full };
        c.Spellcasting.SlotLevel(1).Maximum = 7;
        _ = new CharacterSession(c);
        Assert.Equal((5, 5), (Pool(c).Current, Pool(c).Maximum));
        Assert.Equal(7, c.Spellcasting.SlotLevel(1).Maximum);
    }

    [Fact]
    public void Session_RenamingAClassRecomputes()
    {
        var c = new Character();
        c.Identity.Classes[0] = new ClassLevel { Name = "Wizard", Level = 3, Caster = CasterType.Full };
        _ = new CharacterSession(c);
        Assert.Null(SorceryPoints.Pool(c));
        c.Identity.Classes[0].Name = "Sorcerer";
        Assert.Equal(3, Pool(c).Maximum);
    }

    [Fact]
    public void OldJson_LoadsWithDefaults()
    {
        var c = Sorcerer(3);
        var node = CharacterJson.ToJsonObject(c);
        Strip(node);
        var loaded = CharacterJson.Deserialize(node, CharacterJson.CurrentSchemaVersion);
        Assert.Equal("", Assert.Single(loaded.Resources).Source);
        Assert.All(loaded.Spellcasting.Slots, s => Assert.Equal(s.Maximum - s.Expended, s.Available));
    }

    private static void Strip(JsonNode? node)
    {
        if (node is JsonObject o)
        {
            foreach (var key in o.Select(p => p.Key).Where(k => k is "source" or "Source" or "created" or "Created" or "metamagic" or "Metamagic").ToList())
                o.Remove(key);
            foreach (var (_, child) in o.ToList()) Strip(child);
        }
        else if (node is JsonArray a) foreach (var child in a) Strip(child);
    }

    [Fact]
    public void SlotCost_Table()
    {
        Assert.Equal([2, 3, 5, 6, 7], Enumerable.Range(1, 5).Select(SorceryPoints.SlotCost));
        Assert.Throws<ArgumentOutOfRangeException>(() => SorceryPoints.SlotCost(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => SorceryPoints.SlotCost(0));
    }
}
