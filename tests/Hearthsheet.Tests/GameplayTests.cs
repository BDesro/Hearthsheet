using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Tests;

public class GameplayTests
{
    private static Character Fighter(int maxHp = 20)
    {
        var c = new Character();
        c.Identity.Classes[0].HitDie = 10;
        c.Identity.Classes[0].Level = 4;
        c.Identity.Classes[0].HitDiceRemaining = 4;
        c.Combat.MaxHp = maxHp;
        c.Combat.CurrentHp = maxHp;
        return c;
    }

    [Theory]
    [InlineData(7, 10)]  // half rounds down, minimum 10
    [InlineData(19, 10)]
    [InlineData(25, 12)]
    public void Damage_WhileConcentrating_NamesSaveDc(int damage, int dc)
    {
        var c = Fighter(50);
        c.Spellcasting.Concentration = "Bless";
        Assert.EndsWith($"Concentration save DC {dc} for Bless.", c.TakeDamage(damage));
        Assert.Equal("Bless", c.Spellcasting.Concentration);
    }

    [Fact]
    public void Damage_ConcentrationDc_IsHalfTheDamage_IncludingTempHp()
    {
        var c = Fighter(50);
        c.Combat.TemporaryHp = 30;
        c.Spellcasting.Concentration = "Haste";
        Assert.EndsWith("Concentration save DC 17 for Haste.", c.TakeDamage(35));
    }

    [Fact]
    public void Damage_ToZeroHp_EndsConcentration()
    {
        var c = Fighter();
        c.Spellcasting.Concentration = "Bless";
        Assert.EndsWith("Concentration on Bless ended.", c.TakeDamage(25));
        Assert.Equal("", c.Spellcasting.Concentration);
    }

    [Theory]
    [InlineData(Condition.Incapacitated, "")]
    [InlineData(Condition.Stunned, "")]
    [InlineData(Condition.Paralyzed, "")]
    [InlineData(Condition.Petrified, "")]
    [InlineData(Condition.Unconscious, "")]
    [InlineData(Condition.Prone, "Bless")]
    public void IncapacitatingConditions_EndConcentration(Condition condition, string left)
    {
        var c = Fighter();
        c.Spellcasting.Concentration = "Bless";
        c.AddCondition(condition);
        Assert.Equal(left, c.Spellcasting.Concentration);
    }

    [Fact]
    public void Damage_ReducesHp_AndHealCapsAtMax()
    {
        var c = Fighter();
        c.TakeDamage(7);
        Assert.Equal(13, c.Combat.CurrentHp);
        c.Heal(100);
        Assert.Equal(20, c.Combat.CurrentHp);
    }

    [Fact]
    public void TemporaryHp_AbsorbsDamageFirst_AndDoesNotStack()
    {
        var c = Fighter();
        c.GrantTemporaryHitPoints(5);
        c.GrantTemporaryHitPoints(3);
        Assert.Equal(5, c.Combat.TemporaryHp);

        c.TakeDamage(8);
        Assert.Equal(0, c.Combat.TemporaryHp);
        Assert.Equal(17, c.Combat.CurrentHp);
    }

    [Fact]
    public void DroppingToZero_MakesUnconsciousAndDying()
    {
        var c = Fighter();
        c.TakeDamage(25);
        Assert.Equal(0, c.Combat.CurrentHp);
        Assert.Contains(Condition.Unconscious, c.Conditions);
        Assert.True(CharacterRules.IsDying(c));
        Assert.False(CharacterRules.IsDead(c));
    }

    [Fact]
    public void MassiveDamage_KillsOutright()
    {
        var c = Fighter();
        c.TakeDamage(40); // 20 overflow >= 20 max
        Assert.True(CharacterRules.IsDead(c));
    }

    [Fact]
    public void DamageAtZero_AddsDeathSaveFailures_CriticalAddsTwo()
    {
        var c = Fighter();
        c.TakeDamage(20);
        c.TakeDamage(1);
        Assert.Equal(1, c.Combat.DeathSaveFailures);
        c.TakeDamage(1, critical: true);
        Assert.True(CharacterRules.IsDead(c));
    }

    [Fact]
    public void DeathSaves_ThreeSuccessesStabilize()
    {
        var c = Fighter();
        c.TakeDamage(20);
        c.RecordDeathSave(DeathSaveResult.Success);
        c.RecordDeathSave(DeathSaveResult.Failure);
        c.RecordDeathSave(DeathSaveResult.Success);
        c.RecordDeathSave(DeathSaveResult.Success);
        Assert.True(c.Combat.IsStable);
        Assert.False(CharacterRules.IsDying(c));
        Assert.Equal("Death saves only apply while dying.", c.RecordDeathSave(DeathSaveResult.Failure));
    }

    [Fact]
    public void DeathSaves_CriticalFailureCountsTwice_AndThreeFailuresKill()
    {
        var c = Fighter();
        c.TakeDamage(20);
        c.RecordDeathSave(DeathSaveResult.CriticalFailure);
        Assert.Equal(2, c.Combat.DeathSaveFailures);
        c.RecordDeathSave(DeathSaveResult.Failure);
        Assert.True(CharacterRules.IsDead(c));
        c.Heal(10);
        Assert.Equal(0, c.Combat.CurrentHp);
    }

    [Fact]
    public void DeathSaves_Natural20RegainsOneHpAndWakes()
    {
        var c = Fighter();
        c.TakeDamage(20);
        c.RecordDeathSave(DeathSaveResult.Failure);
        c.RecordDeathSave(DeathSaveResult.CriticalSuccess);
        Assert.Equal(1, c.Combat.CurrentHp);
        Assert.Equal(0, c.Combat.DeathSaveFailures);
        Assert.DoesNotContain(Condition.Unconscious, c.Conditions);
    }

    [Fact]
    public void HealingFromZero_ResetsDeathSavesAndRemovesUnconscious()
    {
        var c = Fighter();
        c.TakeDamage(20);
        c.RecordDeathSave(DeathSaveResult.Failure);
        c.Heal(5);
        Assert.Equal(5, c.Combat.CurrentHp);
        Assert.Equal(0, c.Combat.DeathSaveFailures);
        Assert.DoesNotContain(Condition.Unconscious, c.Conditions);
    }

    [Fact]
    public void SpendHitDie_HealsRollPlusCon_AndValidatesRoll()
    {
        var c = Fighter();
        c.Abilities.Constitution = 14; // +2
        c.TakeDamage(15);
        var healed = c.SpendHitDie(10, 6);
        Assert.Equal(8, healed);
        Assert.Equal(13, c.Combat.CurrentHp);
        Assert.Equal(3, c.Identity.Classes[0].HitDiceRemaining);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.SpendHitDie(10, 11));
    }

    [Fact]
    public void SpendHitDie_NegativeConNeverHealsBelowZero()
    {
        var c = Fighter();
        c.Abilities.Constitution = 3; // -4
        c.TakeDamage(10);
        Assert.Equal(0, c.SpendHitDie(10, 1));
    }

    [Fact]
    public void SpendHitDie_FailsWithNoneRemaining()
    {
        var c = Fighter();
        c.Identity.Classes[0].HitDiceRemaining = 0;
        Assert.Throws<InvalidOperationException>(() => c.SpendHitDie(10, 5));
    }

    [Fact]
    public void SpendHitDie_EmptyPoolThrows_OtherPoolUntouched()
    {
        var c = Fighter();
        c.Identity.Classes[0].HitDiceRemaining = 0;
        c.Identity.Classes.Add(new ClassLevel { Name = "Rogue", HitDie = 8, Level = 1, HitDiceRemaining = 1 });
        Assert.Throws<InvalidOperationException>(() => c.SpendHitDie(10, 5));
        Assert.Equal(1, c.Identity.Classes[1].HitDiceRemaining);
    }

    [Fact]
    public void SpendHitDie_UnknownSizeThrows()
    {
        var c = Fighter();
        Assert.Throws<InvalidOperationException>(() => c.SpendHitDie(12, 5));
    }

    [Fact]
    public void Resources_UseAndRestoreWithinBounds()
    {
        var c = Fighter();
        var ki = new Resource { Name = "Ki", Maximum = 4, Current = 4 };
        c.Resources.Add(ki);
        Assert.True(c.UseResource(ki, 3));
        Assert.False(c.UseResource(ki, 2));
        Assert.Equal(1, ki.Current);
        c.RestoreResource(ki, 10);
        Assert.Equal(4, ki.Current);
    }

    private static Resource Rolled(Character c, ResourceResult result, string name = "Second Wind", int uses = 1)
    {
        var r = new Resource { Name = name, Maximum = uses, Current = uses, Result = result };
        c.Resources.Add(r);
        return r;
    }

    [Fact]
    public void Roll_heal_spends_and_clamps_at_max()
    {
        var c = Fighter();
        c.Combat.CurrentHp = 15;
        var r = Rolled(c, ResourceResult.Heal);
        var text = c.UseResourceWithRoll(r, 18);
        Assert.Equal(20, c.Combat.CurrentHp);
        Assert.Equal(0, r.Current);
        Assert.Equal("Used Second Wind (0/1 left): rolled 18. Healed 5 HP.", text);
    }

    [Fact]
    public void Roll_temp_hp_keeps_higher()
    {
        var c = Fighter();
        c.Combat.TemporaryHp = 10;
        var r = Rolled(c, ResourceResult.TemporaryHp, "Aid", 2);
        var text = c.UseResourceWithRoll(r, 6);
        Assert.Equal(10, c.Combat.TemporaryHp);
        Assert.EndsWith("Temporary HP now 10.", text);
        c.UseResourceWithRoll(r, 12);
        Assert.Equal(12, c.Combat.TemporaryHp);
    }

    [Fact]
    public void Roll_just_show_changes_no_hp()
    {
        var c = Fighter();
        c.Combat.CurrentHp = 15;
        var r = Rolled(c, ResourceResult.JustShow, "X", 3);
        var text = c.UseResourceWithRoll(r, 7);
        Assert.Equal(15, c.Combat.CurrentHp);
        Assert.Equal(0, c.Combat.TemporaryHp);
        Assert.Equal("Used X (2/3 left): rolled 7.", text);
    }

    [Fact]
    public void Roll_with_no_uses_applies_nothing()
    {
        var c = Fighter();
        c.Combat.CurrentHp = 15;
        var r = Rolled(c, ResourceResult.Heal);
        r.Current = 0;
        var text = c.UseResourceWithRoll(r, 18);
        Assert.Equal(15, c.Combat.CurrentHp);
        Assert.Equal("Second Wind has no uses left.", text);
    }

    [Fact]
    public void Roll_heal_on_dead_character_keeps_the_use()
    {
        var c = Fighter();
        c.Combat.CurrentHp = 0;
        c.Combat.DeathSaveFailures = 3;
        var r = Rolled(c, ResourceResult.Heal);
        var text = c.UseResourceWithRoll(r, 18);
        Assert.Equal(1, r.Current);
        Assert.Equal("Character is dead; healing has no effect.", text);
    }

    [Fact]
    public void Negative_total_heals_nothing()
    {
        var c = Fighter();
        c.Combat.CurrentHp = 15;
        var r = Rolled(c, ResourceResult.Heal);
        var text = c.UseResourceWithRoll(r, -2);
        Assert.Equal(15, c.Combat.CurrentHp);
        Assert.Equal(0, r.Current);
        Assert.Contains("rolled -2.", text);
        Assert.Contains("No healing.", text);
    }

    [Fact]
    public void CastSpell_UsesLowestAvailableSlot_AndTracksConcentration()
    {
        var c = Fighter();
        c.Spellcasting.SlotLevel(1).Maximum = 1;
        c.Spellcasting.SlotLevel(2).Maximum = 1;
        var bless = new Spell { Name = "Bless", Level = 1, Concentration = true };
        var hold = new Spell { Name = "Hold Person", Level = 2, Concentration = true };

        c.CastSpell(bless);
        Assert.Equal(1, c.Spellcasting.SlotLevel(1).Expended);
        c.CastSpell(bless); // upcasts into level 2
        Assert.Equal(1, c.Spellcasting.SlotLevel(2).Expended);
        Assert.Equal("Bless", c.Spellcasting.Concentration);

        var result = c.CastSpell(hold);
        Assert.StartsWith("No spell slot", result);
        c.Spellcasting.SlotLevel(2).Expended = 0;
        Assert.Contains("Dropped concentration on Bless", c.CastSpell(hold));
    }

    [Fact]
    public void CastSpell_WithModifiers_AddsEffect_EndedWithConcentration()
    {
        var c = Fighter();
        c.Spellcasting.SlotLevel(1).Maximum = 2;
        var shield = new Spell { Name = "Shield of Faith", Level = 1, Concentration = true };
        shield.Modifiers.Add(new Modifier { Target = StatTargets.ArmorClass, Value = 2 });
        var baseAc = CharacterRules.ArmorClass(c);

        c.CastSpell(shield);
        c.CastSpell(shield); // recast refreshes, doesn't stack
        Assert.Single(c.Effects);
        Assert.Equal(baseAc + 2, CharacterRules.ArmorClass(c));

        c.TakeDamage(25); // to 0 HP: concentration ends, and the effect with it
        Assert.Empty(c.Effects);
        Assert.Equal(baseAc, CharacterRules.ArmorClass(c));
    }

    [Fact]
    public void CastSpell_WithNoSlot_AddsNoEffect()
    {
        var c = Fighter();
        var armor = new Spell { Name = "Mage Armor", Level = 1 };
        armor.Modifiers.Add(new Modifier { Target = StatTargets.ArmorClass, Kind = ModifierKind.Set, Value = 13, Ability = Ability.Dexterity });
        Assert.StartsWith("No spell slot", c.CastSpell(armor));
        Assert.Empty(c.Effects);
    }

    [Fact]
    public void CastSpell_CantripAndRitualAreFree()
    {
        var c = Fighter();
        c.CastSpell(new Spell { Name = "Light", Level = 0 });
        c.CastSpell(new Spell { Name = "Detect Magic", Level = 1, Ritual = true }, asRitual: true);
        Assert.All(c.Spellcasting.Slots, s => Assert.Equal(0, s.Expended));
    }

    [Fact]
    public void Conditions_AreUnique()
    {
        var c = Fighter();
        c.AddCondition(Condition.Prone);
        c.AddCondition(Condition.Prone);
        Assert.Single(c.Conditions);
        c.RemoveCondition(Condition.Prone);
        Assert.Empty(c.Conditions);
    }

    [Fact]
    public void CastSpell_UsesPactSlotOnTie()
    {
        var c = Fighter();
        c.Spellcasting.PactSlots.Level = 2;
        c.Spellcasting.PactSlots.Maximum = 2;
        c.Spellcasting.SlotLevel(2).Maximum = 1;
        c.Spellcasting.SlotLevel(1).Maximum = 1;
        var spell = new Spell { Name = "Shield", Level = 1 };

        c.CastSpell(spell); // regular L1 is lower than the pact slot
        Assert.Equal(1, c.Spellcasting.SlotLevel(1).Expended);
        Assert.Equal(0, c.Spellcasting.PactSlots.Expended);

        var text = c.CastSpell(spell); // tie at L2: pact wins
        Assert.Contains("pact slot", text);
        Assert.Equal(1, c.Spellcasting.PactSlots.Expended);
        Assert.Equal(0, c.Spellcasting.SlotLevel(2).Expended);
    }

    [Fact]
    public void CastSpell_PactSlotTooLowIsSkipped()
    {
        var c = Fighter();
        c.Spellcasting.PactSlots.Level = 1;
        c.Spellcasting.PactSlots.Maximum = 2;
        Assert.StartsWith("No spell slot", c.CastSpell(new Spell { Name = "Hold Person", Level = 2 }));
        Assert.Equal(0, c.Spellcasting.PactSlots.Expended);
    }

    [Fact]
    public void ExpendRestorePactSlot()
    {
        var c = Fighter();
        c.Spellcasting.PactSlots.Maximum = 1;
        Assert.True(c.ExpendPactSlot());
        Assert.False(c.ExpendPactSlot());
        Assert.Equal(0, c.Spellcasting.PactSlots.Available);
        c.RestorePactSlot();
        c.RestorePactSlot();
        Assert.Equal(1, c.Spellcasting.PactSlots.Available);
    }

    [Fact]
    public void Healing_above_max_never_lowers_hp()
    {
        // Current HP can sit above max, e.g. after an effect raising max HP ends.
        var c = Fighter();
        c.Combat.CurrentHp = 25;

        var message = c.Heal(1);
        var healed = c.SpendHitDie(10, 5);

        Assert.Equal(25, c.Combat.CurrentHp);
        Assert.Equal(0, healed);
        Assert.DoesNotContain("-", message);
    }

    [Fact]
    public void SpendResource_SpendsAndLogsOnce()
    {
        var c = new Character();
        var r = new Resource { Name = "Sorcery Points", Maximum = 7, Current = 7 };
        c.Resources.Add(r);
        Assert.Equal("Used 3 Sorcery Points (4/7 left).", c.SpendResource(r, 3));
        Assert.Equal(4, r.Current);
    }

    [Fact]
    public void SpendResource_RefusesMoreThanLeft_SpendingNothing()
    {
        var c = new Character();
        var r = new Resource { Name = "Sorcery Points", Maximum = 7, Current = 2 };
        c.Resources.Add(r);
        Assert.Equal("Sorcery Points has only 2 left.", c.SpendResource(r, 3));
        Assert.Equal("Nothing spent.", c.SpendResource(r, 0));
        Assert.Equal(2, r.Current);
    }
}
