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

    // ---- Font of Magic, created slots, Sorcerous Restoration ----

    private static readonly RestService Rest = RestService.CreateDefault();

    [Fact]
    public void CreatedSlot_AddsAvailable_AndCastingSpendsIt()
    {
        var c = Sorcerer(5); // level 3 slots: 2
        var l3 = c.Spellcasting.SlotLevel(3);
        l3.Expended = 2;
        Assert.Equal("Created a level 3 slot for 5 sorcery points (0/5 left).", c.CreateSpellSlot(3));
        Assert.Equal((1, 1), (l3.Created, l3.Available));
        Assert.StartsWith("Cast Fireball using a level 3 slot.", c.CastSpell(new Spell { Name = "Fireball", Level = 3 }));
        Assert.Equal((0, 3), (l3.Available, l3.Expended));
    }

    [Fact]
    public void LongRest_ClearsCreatedSlots_ShortRestKeepsThem()
    {
        var c = Sorcerer(5);
        c.CreateSpellSlot(1);
        Rest.Rest(c, RestKind.Short);
        Assert.Equal(1, c.Spellcasting.SlotLevel(1).Created);
        var report = Rest.Rest(c, RestKind.Long);
        Assert.Equal(0, c.Spellcasting.SlotLevel(1).Created);
        Assert.Contains("Created slots faded: 1.", report.Changes);
    }

    [Fact]
    public void Recompute_KeepsCreatedSlots()
    {
        var c = Sorcerer(5);
        var l1 = c.Spellcasting.SlotLevel(1); // 4 slots
        c.CreateSpellSlot(1);
        l1.Expended = 5;
        c.Identity.Classes[0].Level = 6;
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal((1, 5, 0), (l1.Created, l1.Expended, l1.Available));
        c.Identity.Classes[0].Level = 1; // 2 slots: expended clamps to 2 + 1 created
        CharacterFactory.RecomputeSlots(c);
        Assert.Equal((1, 3), (l1.Created, l1.Expended));
    }

    [Fact]
    public void SlotToPoints_OnePoint_IsSingular()
    {
        var c = Sorcerer(5);
        Pool(c).Current = 4;
        Assert.Equal("Converted a level 1 slot into 1 sorcery point (5/5).", c.ConvertSlotToPoints(1));
    }

    [Fact]
    public void SlotToPoints_ExpendsSlot_AndCapsWithNote()
    {
        var c = Sorcerer(5);
        Pool(c).Current = 3;
        Assert.Equal("Converted a level 2 slot into 2 sorcery points (5/5).", c.ConvertSlotToPoints(2));
        Assert.Equal(1, c.Spellcasting.SlotLevel(2).Expended);
        Pool(c).Current = 4;
        Assert.Equal("Converted a level 3 slot into 3 sorcery points (5/5) (2 points lost to the cap).", c.ConvertSlotToPoints(3));
    }

    [Fact]
    public void SlotToPoints_RefusesWhenFull_SpendingNoSlot()
    {
        var c = Sorcerer(5);
        Assert.Equal("Sorcery Points is already full.", c.ConvertSlotToPoints(1));
        Assert.Equal(0, c.Spellcasting.SlotLevel(1).Expended);
        Pool(c).Current = 0;
        Assert.Equal("No level 6 slot available.", c.ConvertSlotToPoints(6));
        Assert.Equal("No sorcery points pool.", new Character().ConvertSlotToPoints(1));
    }

    [Fact]
    public void SlotToPoints_AcceptsPactSlots()
    {
        var c = Sorcerer(5);
        c.Spellcasting.PactSlots.Level = 2;
        c.Spellcasting.PactSlots.Maximum = 1;
        Pool(c).Current = 0;
        Assert.Equal("Converted a level 2 pact slot into 2 sorcery points (2/5).", c.ConvertSlotToPoints(2, pact: true));
        Assert.Equal(1, c.Spellcasting.PactSlots.Expended);
        Assert.Equal("No level 2 pact slot available.", c.ConvertSlotToPoints(2, pact: true));
    }

    [Fact]
    public void PointsToSlot_CostsTable_AndRefusesLevel6()
    {
        var c = Sorcerer(20);
        Assert.Equal("Created a level 5 slot for 7 sorcery points (13/20 left).", c.CreateSpellSlot(5));
        Assert.Equal("Font of Magic creates slots of level 1 to 5.", c.CreateSpellSlot(6));
        Assert.Equal(13, Pool(c).Current);
    }

    [Fact]
    public void PointsToSlot_RefusesWhenShort_SpendingNothing()
    {
        var c = Sorcerer(5);
        Pool(c).Current = 4;
        Assert.Equal("A level 3 slot costs 5 sorcery points; 4 left.", c.CreateSpellSlot(3));
        Assert.Equal((4, 0), (Pool(c).Current, c.Spellcasting.SlotLevel(3).Created));
        Assert.Equal("No sorcery points pool.", new Character().CreateSpellSlot(1));
    }

    [Fact]
    public void Restoration_OnlyAt20_OnlyShortRest()
    {
        var c = Sorcerer(19);
        Pool(c).Current = 3;
        Rest.Rest(c, RestKind.Short);
        Assert.Equal(3, Pool(c).Current);

        c = Sorcerer(20);
        Pool(c).Current = 3;
        var report = Rest.Rest(c, RestKind.Short);
        Assert.Equal(7, Pool(c).Current);
        Assert.Contains("Sorcerous Restoration: Sorcery Points 3 → 7/20.", report.Changes);
        Pool(c).Current = 18;
        Rest.Rest(c, RestKind.Short);
        Assert.Equal(20, Pool(c).Current);
    }
}
