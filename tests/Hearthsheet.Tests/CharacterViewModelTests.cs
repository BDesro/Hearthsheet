using Hearthsheet.Core.Application;
using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;
using Hearthsheet.Presentation;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hearthsheet.Tests;

[Collection("CommandRequery")]
public class CharacterViewModelTests
{
    private readonly Queue<Action> _posted = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly CharacterViewModel _vm;

    public CharacterViewModelTests()
    {
        var character = CharacterFactory.Create(new NewCharacterOptions("Arannis", "Fighter", 3, "Elf", "Soldier"));
        _vm = new CharacterViewModel(new CharacterSession(character), RestService.CreateDefault(), _dialogs, NullLogger.Instance, _posted.Enqueue);
    }

    [Fact]
    public void BurstOfChanges_PostsOneRefresh()
    {
        var row = _vm.Abilities[0];
        var notified = 0;
        row.PropertyChanged += (_, _) => notified++;

        _vm.Character.Abilities.Set(Ability.Strength, 18);
        _vm.Character.Abilities.Set(Ability.Dexterity, 16);
        _vm.Character.Abilities.Set(Ability.Constitution, 14);

        Assert.Single(_posted);
        Assert.Equal(0, notified);
        _posted.Dequeue()();
        Assert.True(notified > 0);
        Assert.Equal(4, _vm.Abilities.Single(r => r.Ability == Ability.Strength).Modifier);

        _vm.Character.Abilities.Set(Ability.Wisdom, 12);
        Assert.Single(_posted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RollAttack_LogsOnlyWhenDone(bool done)
    {
        var attack = new Attack { Name = "Club", Damage = "1d6 bludgeoning" };
        _vm.Character.Attacks.Add(attack);
        _dialogs.AttackRollAnswer = done;
        string? line = null;
        _dialogs.OnAttackRoll = vm =>
        {
            vm.Boxes[0].Input = "4";
            line = vm.LogLine;
        };

        _vm.Play.RollAttack.Execute(attack);
        await Task.Yield();

        Assert.Equal("Club: 4 bludgeoning", line);
        if (done) Assert.EndsWith(line, _vm.Play.ActivityLog[0]);
        else Assert.Empty(_vm.Play.ActivityLog);
    }

    private Resource AddResource(string name, int max, string roll = "", ResourceResult result = ResourceResult.JustShow)
    {
        var r = new Resource { Name = name, Maximum = max, Current = max, Roll = roll, Result = result };
        _vm.Character.Resources.Add(r);
        return r;
    }

    [Fact]
    public async Task Use_without_roll_logs_as_before()
    {
        var rage = AddResource("Rage", 3);

        _vm.Play.UseResource.Execute(rage);
        await Task.Yield();

        Assert.Equal(2, rage.Current);
        Assert.EndsWith("Used Rage (2/3 left).", _vm.Play.ActivityLog[0]);
        Assert.False(_dialogs.UseResourceOpened);
    }

    [Fact]
    public async Task Use_with_no_uses_left_skips_dialog()
    {
        var r = AddResource("Second Wind", 1, "1d10");
        r.Current = 0;

        _vm.Play.UseResource.Execute(r);
        await Task.Yield();

        Assert.EndsWith("Second Wind has no uses left.", _vm.Play.ActivityLog[0]);
        Assert.False(_dialogs.UseResourceOpened);
    }

    [Fact]
    public async Task Use_with_unreadable_roll_spends_and_logs()
    {
        var r = AddResource("Second Wind", 2, "1d7");

        _vm.Play.UseResource.Execute(r);
        await Task.Yield();

        Assert.Equal(1, r.Current);
        Assert.Contains("Couldn't read the roll \"1d7\".", _vm.Play.ActivityLog[0]);
        Assert.False(_dialogs.UseResourceOpened);
    }

    [Fact]
    public async Task Use_with_roll_cancel_spends_nothing()
    {
        var r = AddResource("Second Wind", 2, "1d10", ResourceResult.Heal);
        _dialogs.UseResourceAnswer = false;

        _vm.Play.UseResource.Execute(r);
        await Task.Yield();

        Assert.True(_dialogs.UseResourceOpened);
        Assert.Equal(2, r.Current);
        Assert.Empty(_vm.Play.ActivityLog);
    }

    [Fact]
    public async Task Use_with_roll_applies_result()
    {
        _vm.Character.Identity.Classes[0] = new ClassLevel { Name = "Fighter", Level = 11 };
        _vm.Character.Combat.MaxHp = 30;
        _vm.Character.Combat.CurrentHp = 5;
        var r = AddResource("Second Wind", 2, "1d10 + fighter level", ResourceResult.Heal);
        _dialogs.UseResourceAnswer = true;
        _dialogs.OnUseResource = vm => vm.Boxes[0].Input = "7";

        _vm.Play.UseResource.Execute(r);
        await Task.Yield();

        Assert.Equal(23, _vm.Character.Combat.CurrentHp);
        Assert.Equal(1, r.Current);
        Assert.Contains("rolled 18", _vm.Play.ActivityLog[0]);
    }

    [Fact]
    public async Task LongRest_DoesNothing_WhenNotConfirmed()
    {
        _dialogs.ConfirmAnswer = false;
        _vm.Character.TakeDamage(5);
        var hp = _vm.Character.Combat.CurrentHp;

        _vm.Play.LongRest.Execute(null);
        await Task.Yield();

        Assert.Equal(hp, _vm.Character.Combat.CurrentHp);
    }

    [Fact]
    public async Task LongRest_RestoresHp_WhenConfirmed()
    {
        _dialogs.ConfirmAnswer = true;
        _vm.Character.TakeDamage(5);

        _vm.Play.LongRest.Execute(null);
        await Task.Yield();

        Assert.Equal(_vm.MaxHitPoints, _vm.Character.Combat.CurrentHp);
    }

    private static void AddFromPicker(SpellPickerViewModel vm, string name)
    {
        vm.MyClassesOnly = false;
        vm.Add.Execute(vm.Rows.Single(r => r.Spell.Name == name));
    }

    [Fact]
    public void QuickAddSpell_OpensPicker_AndLogsAdds()
    {
        _dialogs.OnSpellPicker = vm => AddFromPicker(vm, "Fireball");
        _vm.Play.QuickAddSpell.Execute(null);
        Assert.EndsWith("Added spell: Fireball.", _vm.Play.ActivityLog[0]);
        Assert.Contains(_vm.Character.Spellcasting.Spells, s => s.Name == "Fireball" && s.Damage == "8d6 fire");
        Assert.Equal(0, _dialogs.QuickAddCalls);
    }

    [Fact]
    public void QuickAddSpell_CustomFallsBackToQuickAdd()
    {
        _dialogs.SpellPickerAnswer = true;
        _vm.Play.QuickAddSpell.Execute(null);
        Assert.Equal(1, _dialogs.QuickAddCalls);
    }

    [Fact]
    public void AddSpellFromList_AddsWithoutLogging()
    {
        _dialogs.OnSpellPicker = vm => AddFromPicker(vm, "Cure Wounds");
        _vm.AddSpellFromList.Execute(null);
        Assert.Contains(_vm.Character.Spellcasting.Spells, s => s.Name == "Cure Wounds");
        Assert.Empty(_vm.Play.ActivityLog);
        Assert.Equal(0, _dialogs.QuickAddCalls);
    }

    [Fact]
    public void AddSpellFromList_CustomAddsABlankSpellRow()
    {
        _dialogs.SpellPickerAnswer = true;
        _vm.AddSpellFromList.Execute(null);
        Assert.Single(_vm.Character.Spellcasting.Spells, s => s.Name == "New spell" && s.Level == 1);
    }

    [Fact]
    public void PlaySpendResource_RecordsOneLine()
    {
        var r = new Resource { Name = "Ki", Maximum = 5, Current = 5 };
        _vm.Character.Resources.Add(r);
        _vm.Play.SpendResource.Execute(new ResourceSpend(r, 2));
        Assert.EndsWith("Used 2 Ki (3/5 left).", Assert.Single(_vm.Play.ActivityLog));
    }

    private CharacterViewModel SorcererVm(params string[] metamagic)
    {
        var c = CharacterFactory.Create(new NewCharacterOptions("Ada", "Sorcerer", 7, "", ""));
        foreach (var m in metamagic) c.Spellcasting.Metamagic.Add(m);
        return new CharacterViewModel(new CharacterSession(c), RestService.CreateDefault(), _dialogs, NullLogger.Instance, _posted.Enqueue);
    }

    [Fact]
    public void CastWithMetamagic_FromPlay_LogsTheNames()
    {
        var vm = SorcererVm("Twinned");
        var haste = new Spell { Name = "Haste", Level = 3, Prepared = true };
        vm.Character.Spellcasting.Spells.Add(haste);
        _dialogs.AttackRollAnswer = true;
        _dialogs.OnAttackRoll = r => r.Metamagic.Single().IsSelected = true;
        vm.Play.CastSpell.Execute(haste);
        Assert.StartsWith("Cast Haste (Twinned, 3 sorcery points) using a level 3 slot.", Assert.Single(vm.Play.ActivityLog)[7..]);
        Assert.Equal(4, SorceryPoints.Pool(vm.Character)!.Current);
    }

    [Fact]
    public void EldritchBlast_FromPlay_RollsEachBeam()
    {
        var vm = SorcererVm(); // level 7: two beams
        var blast = new Spell { Name = "Eldritch Blast", Damage = "1d10 force", SpellAttack = true, Prepared = true };
        var names = new List<string>();
        _dialogs.AttackRollAnswer = true;
        _dialogs.OnAttackRoll = r => { names.Add(r.Name); Assert.Equal("1d10 force", Assert.Single(r.Boxes).Label); };
        vm.Play.CastSpell.Execute(blast);
        Assert.Equal(["Eldritch Blast: beam 1 of 2", "Eldritch Blast: beam 2 of 2"], names);
        Assert.Equal(3, vm.Play.ActivityLog.Count); // the cast and one line per beam
    }

    [Fact]
    public void RolllessSpell_CastsDirectly_WithoutMetamagic()
    {
        var vm = SorcererVm();
        var haste = new Spell { Name = "Haste", Level = 3, Prepared = true };
        var opened = false;
        _dialogs.OnAttackRoll = _ => opened = true;
        vm.Play.CastSpell.Execute(haste);
        Assert.False(opened);
        Assert.Contains("Cast Haste using a level 3 slot.", vm.Play.ActivityLog[0]);
    }

    [Fact]
    public void PlayFontOfMagic_CommandsLog()
    {
        var vm = SorcererVm();
        Assert.Same(SorceryPoints.Pool(vm.Character), vm.Play.SorceryPool);
        vm.Play.CreateSpellSlot.Execute(1);
        Assert.EndsWith("Created a level 1 slot for 2 sorcery points (5/7 left).", vm.Play.ActivityLog[0]);
        var choice = vm.Play.SlotsToConvert.First(s => s.Level == 2 && !s.Pact);
        Assert.Equal("Level 2", choice.Label);
        vm.Play.ConvertSlotToPoints.Execute(choice);
        Assert.EndsWith("Converted a level 2 slot into 2 sorcery points (7/7).", vm.Play.ActivityLog[0]);
        Assert.Equal(["Level 1 (2 points)", "Level 2 (3 points)", "Level 3 (5 points)", "Level 4 (6 points)", "Level 5 (7 points)"],
            vm.Play.SlotsToCreate.Select(s => s.Label));
    }

    private void Pump()
    {
        while (_posted.TryDequeue(out var a)) a();
    }

    [Fact]
    public void ConvertChoice_SurvivesRefresh_AndFallsBackWhenItsSlotIsGone()
    {
        var vm = SorcererVm();
        SorceryPoints.Pool(vm.Character)!.Current = 0;
        Pump();
        Assert.Equal("Level 1", vm.Play.ConvertChoice!.Label);
        var list = vm.Play.SlotsToConvert;
        vm.Play.ConvertChoice = list.Single(s => s.Level == 4);
        vm.Play.ConvertChoice = null; // WPF clears SelectedItem when ItemsSource is replaced
        vm.Character.Combat.CurrentHp -= 1;
        Pump();
        Assert.Same(list, vm.Play.SlotsToConvert);
        Assert.Equal(4, vm.Play.ConvertChoice!.Level);
        vm.Play.ConvertSlotToPoints.Execute(null); // no parameter: the current choice
        Assert.EndsWith("Converted a level 4 slot into 4 sorcery points (4/7).", vm.Play.ActivityLog[0]);
        Pump();
        Assert.Equal("Level 1", vm.Play.ConvertChoice!.Label);
    }

    [Fact]
    public void Pips_ShowCreatedSlots()
    {
        var vm = SorcererVm();
        vm.Character.CreateSpellSlot(1);
        vm.Character.Spellcasting.SlotLevel(1).Expended = 1;
        var row = vm.SpellLevels[1];
        Assert.Equal(5, row.Pips.Count);
        Assert.Equal([false, false, false, false, true], row.Pips.Select(p => p.IsCreated));
        Assert.Equal(1, row.Pips.Count(p => p.IsExpended));
        Assert.True(row.HasSlots);
        Assert.False(vm.SpellLevels[9].HasSlots);
    }

    [Fact]
    public void MetamagicToggles_EditTheKnownList()
    {
        var vm = SorcererVm();
        Assert.True(vm.HasSorceryPool);
        Assert.Equal(10, vm.MetamagicOptions.Count);
        var twinned = vm.MetamagicOptions.Single(o => o.Name == "Twinned");
        Assert.Equal("Twinned (spell level)", twinned.Label);
        twinned.IsKnown = true;
        Assert.Equal(["Twinned"], vm.Character.Spellcasting.Metamagic);
        twinned.IsKnown = false;
        Assert.Empty(vm.Character.Spellcasting.Metamagic);
        Assert.False(_vm.HasSorceryPool);
    }

    [Fact]
    public void InvocationToggles_AddAndRemoveFeatures_AskingBeforeLosingNotes()
    {
        Assert.False(SorcererVm().HasInvocations);
        var c = CharacterFactory.Create(new NewCharacterOptions("Wil", "Warlock", 5, "", ""));
        var vm = new CharacterViewModel(new CharacterSession(c), RestService.CreateDefault(), _dialogs, NullLogger.Instance, _posted.Enqueue);
        Assert.True(vm.HasInvocations);
        var sight = vm.InvocationOptions.Single(o => o.Name == "Devil's Sight");
        sight.IsKnown = true;
        Assert.Equal("1 known; a level 5 Warlock knows 3.", vm.InvocationText);
        sight.IsKnown = false; // nothing typed: no question
        Assert.False(sight.IsKnown);

        sight.IsKnown = true;
        c.Features.Single(f => f.Name == "Devil's Sight").Description = "120 feet";
        _dialogs.ConfirmAnswer = false;
        sight.IsKnown = false;
        Assert.True(sight.IsKnown);
        _dialogs.ConfirmAnswer = true;
        sight.IsKnown = false;
        Assert.False(sight.IsKnown);
        Assert.Equal("Sculptor of Flesh (Warlock 7; Polymorph once per long rest)", vm.InvocationOptions.Single(o => o.Name == "Sculptor of Flesh").Label);
    }

    private sealed class FakeDialogs : IDialogs
    {
        public bool ConfirmAnswer { get; set; }
        public Task<bool> ConfirmAsync(string message, string title = "Confirm") => Task.FromResult(ConfirmAnswer);
        public Task InfoAsync(string message) => Task.CompletedTask;
        public Task ErrorAsync(string message) => Task.CompletedTask;
        public Task<NewCharacterOptions?> NewCharacterAsync() => Task.FromResult<NewCharacterOptions?>(null);
        public Task<(string ClassName, LevelUpOptions Options)?> LevelUpAsync(Character c, string? className = null) =>
            Task.FromResult<(string ClassName, LevelUpOptions Options)?>(null);
        public int QuickAddCalls { get; private set; }
        public Task<QuickAddResult?> QuickAddAsync(string title, IReadOnlyList<object>? kinds, object? defaultKind, bool withDescription)
        {
            QuickAddCalls++;
            return Task.FromResult<QuickAddResult?>(null);
        }
        public Task<bool> ShortRestAsync(PlayViewModel play, Character character) => Task.FromResult(false);
        public bool SpellPickerAnswer { get; set; }
        public Action<SpellPickerViewModel>? OnSpellPicker { get; set; }
        public Task<bool> SpellPickerAsync(SpellPickerViewModel vm)
        {
            OnSpellPicker?.Invoke(vm);
            return Task.FromResult(SpellPickerAnswer);
        }
        public bool AttackRollAnswer { get; set; }
        public Action<AttackRollViewModel>? OnAttackRoll { get; set; }
        public Task<bool> AttackRollAsync(AttackRollViewModel vm)
        {
            OnAttackRoll?.Invoke(vm);
            return Task.FromResult(AttackRollAnswer);
        }
        public bool UseResourceAnswer { get; set; }
        public bool UseResourceOpened { get; private set; }
        public Action<ResourceUseViewModel>? OnUseResource { get; set; }
        public Task<bool> UseResourceAsync(ResourceUseViewModel vm)
        {
            UseResourceOpened = true;
            OnUseResource?.Invoke(vm);
            return Task.FromResult(UseResourceAnswer);
        }
    }
}
