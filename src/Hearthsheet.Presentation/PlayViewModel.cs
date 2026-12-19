using System.Collections.ObjectModel;
using System.Windows.Input;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;
using Microsoft.Extensions.Logging;

namespace Hearthsheet.Presentation;

/// <summary>
/// Gameplay dashboard actions. Each command calls a domain operation (Character.TakeDamage,
/// RestService.Rest, …) and records the outcome; nothing here edits UI state directly.
/// </summary>
public sealed class PlayViewModel : Observable
{
    private const int MaxLogEntries = 200;
    private readonly CharacterViewModel _owner;
    private readonly RestService _rest;
    private readonly IDialogs _dialogs;
    private readonly ILogger _log;

    public PlayViewModel(CharacterViewModel owner, RestService rest, IDialogs dialogs, ILogger log)
    {
        _owner = owner;
        _rest = rest;
        _dialogs = dialogs;
        _log = log;

        Damage = new RelayCommand(p => Act($"Damage {Amount(p)}", c => c.TakeDamage(Amount(p))), p => Amount(p) > 0);
        Heal = new RelayCommand(p => Act($"Heal {Amount(p)}", c => c.Heal(Amount(p))), p => Amount(p) > 0);
        SetHp = new RelayCommand(() => Act($"Set HP {HpInput}", c =>
        {
            c.SetHitPoints(HpInput);
            return $"HP set to {c.Combat.CurrentHp}.";
        }));
        AddTempHp = new RelayCommand(() => Act($"Temp HP {HpInput}", c =>
        {
            c.GrantTemporaryHitPoints(HpInput);
            return $"Temporary HP now {c.Combat.TemporaryHp}.";
        }), () => HpInput > 0);
        DeathSave = new RelayCommand<DeathSaveResult>(r => Act($"Death save {r}", c => c.RecordDeathSave(r)));
        ShortRest = new RelayCommand(DoShortRest);
        LongRest = new RelayCommand(DoLongRest);
        RollAttack = new RelayCommand(DoRollAttack, p => p is Attack);
        UseResource = new RelayCommand(DoUseResource, p => p is Resource);
        SpendResource = new RelayCommand<ResourceSpend>(s => Act($"Spend {s.Amount} {s.Resource.Name}", c => c.SpendResource(s.Resource, s.Amount)),
            s => s.Amount > 0 && s.Resource.Current >= s.Amount);
        ConvertSlotToPoints = new RelayCommand(p =>
        {
            if ((p as SlotChoice ?? ConvertChoice) is not { } s) return;
            Act($"Font of Magic: slot {s.Level} to points", c => c.ConvertSlotToPoints(s.Level, s.Pact));
        }, p => p is SlotChoice || ConvertChoice is not null);
        CreateSpellSlot = new RelayCommand(p =>
        {
            var level = p is SlotChoice s ? s.Level : p is int i ? i : 0;
            Act($"Font of Magic: create level {level} slot", c => c.CreateSpellSlot(level));
        }, p => p is SlotChoice or int);
        RestoreResource = new RelayCommand<Resource>(r => Act($"Restore {r.Name}", c =>
        {
            c.RestoreResource(r);
            return $"{r.Name}: {r.Current}/{r.Maximum}.";
        }));
        ToggleSlot = new RelayCommand<SlotPip>(p => Act($"Slot level {p.Level}", c =>
        {
            if (p.IsExpended) c.RestoreSpellSlot(p.Level);
            else c.ExpendSpellSlot(p.Level);
            return $"Level {p.Level} slots: {c.Spellcasting.SlotLevel(p.Level).Available}/{c.Spellcasting.SlotLevel(p.Level).Maximum} available.";
        }));
        TogglePactSlot = new RelayCommand<SlotPip>(p => Act("Pact slot", c =>
        {
            if (p.IsExpended) c.RestorePactSlot();
            else c.ExpendPactSlot();
            return $"Pact slots: {c.Spellcasting.PactSlots.Available}/{c.Spellcasting.PactSlots.Maximum} available.";
        }));
        CastSpell = new RelayCommand(p => DoCastSpell(p, asRitual: false), p => p is Spell);
        CastRitual = new RelayCommand(p => DoCastSpell(p, asRitual: true), p => p is Spell { Ritual: true });
        DropConcentration = new RelayCommand(() => Act("Drop concentration", c => $"Stopped concentrating on {c.EndConcentration()}."), () => Character.Spellcasting.Concentration.Length > 0);
        ChangeExhaustion = new RelayCommand(p => Act("Exhaustion", c =>
        {
            c.ExhaustionLevel += p as string == "-1" ? -1 : 1;
            return $"Exhaustion level {c.ExhaustionLevel}.";
        }));
        RemoveEffect = new RelayCommand<Effect>(e => Act($"Remove effect {e.Name}", c =>
        {
            c.Effects.Remove(e);
            return $"Effect ended: {e.Name}.";
        }));
        ToggleInspiration = new RelayCommand(() => Act("Inspiration", c =>
        {
            c.Identity.Inspiration = !c.Identity.Inspiration;
            return c.Identity.Inspiration ? "Gained inspiration." : "Used inspiration.";
        }));

        QuickAddItem = new RelayCommand(() => QuickAdd("Add item", null, (c, r) =>
        {
            c.Items.Add(new Item { Name = r.Name, Description = r.Description });
            return $"Added item: {r.Name}.";
        }));
        QuickAddFeature = new RelayCommand(p => QuickAdd(p as string == "Trait" ? "Add trait" : "Add feature",
            Lookups.FeatureSources.Cast<object>().ToList(), (c, r) =>
            {
                c.Features.Add(new Feature { Name = r.Name, Source = (FeatureSource)r.Kind!, Description = r.Description });
                return $"Added {r.Kind}: {r.Name}.";
            }, p as string == "Trait" ? FeatureSource.Trait : FeatureSource.Class));
        QuickAddProficiency = new RelayCommand(() => QuickAdd("Add proficiency", Lookups.ProficiencyCategories.Cast<object>().ToList(), (c, r) =>
        {
            c.Proficiencies.Add(new Proficiency { Name = r.Name, Category = (ProficiencyCategory)r.Kind! });
            return $"Added {r.Kind} proficiency: {r.Name}.";
        }, ProficiencyCategory.Weapon, withDescription: false));
        QuickAddSpell = new RelayCommand(DoQuickAddSpell);
        QuickAddEffect = new RelayCommand(() => QuickAdd("Add effect", Lookups.EffectExpiries.Cast<object>().ToList(), (c, r) =>
        {
            c.Effects.Add(new Effect { Name = r.Name, Expiry = (EffectExpiry)r.Kind!, Description = r.Description });
            return $"Effect added: {r.Name}.";
        }, EffectExpiry.Manual));
        QuickAddResource = new RelayCommand(() => QuickAdd("Add resource (recovers on)", Lookups.RecoveryTimings.Cast<object>().ToList(), (c, r) =>
        {
            c.Resources.Add(new Resource { Name = r.Name, Recovery = (RecoveryTiming)r.Kind!, Maximum = 1, Current = 1, Notes = r.Description });
            return $"Resource added: {r.Name} (edit maximum in Details or on the dashboard).";
        }, RecoveryTiming.LongRest));
    }

    private Character Character => _owner.Character;

    public ObservableCollection<string> ActivityLog { get; } = [];

    /// <summary>Amount typed into the HP box, used by Set HP / Temp HP and the custom Damage/Heal buttons.</summary>
    public int HpInput { get; set => Set(ref field, Math.Clamp(value, 0, 9999)); } = 5;

    public IEnumerable<AttackRow> Attacks => _owner.Attacks;

    public IEnumerable<Spell> PreparedSpells => Character.Spellcasting.Spells
        .Where(s => s.Prepared || s.Level == 0).OrderBy(s => s.Level).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase);

    public ICommand Damage { get; }
    public ICommand Heal { get; }
    public ICommand SetHp { get; }
    public ICommand AddTempHp { get; }
    public ICommand DeathSave { get; }
    public ICommand ShortRest { get; }
    public ICommand LongRest { get; }
    public ICommand RollAttack { get; }
    public ICommand UseResource { get; }
    public ICommand RestoreResource { get; }
    /// <summary>Spends several uses at once; parameter <see cref="ResourceSpend"/>.</summary>
    public ICommand SpendResource { get; }
    public ICommand ToggleSlot { get; }
    public ICommand TogglePactSlot { get; }
    public ICommand CastSpell { get; }
    public ICommand CastRitual { get; }
    public ICommand DropConcentration { get; }
    public ICommand ChangeExhaustion { get; }
    public ICommand RemoveEffect { get; }
    public ICommand ToggleInspiration { get; }
    public ICommand QuickAddItem { get; }
    public ICommand QuickAddFeature { get; }
    public ICommand QuickAddProficiency { get; }
    public ICommand QuickAddSpell { get; }
    public ICommand QuickAddEffect { get; }
    public ICommand QuickAddResource { get; }

    internal void Refresh()
    {
        Raise(nameof(PreparedSpells));
        Raise(nameof(Attacks));
        Raise(nameof(SorceryPool));
        Raise(nameof(SlotsToConvert));
        Raise(nameof(ConvertChoice));
    }

    /// <summary>The managed Sorcery Points pool, or null; Font of Magic shows only with one.</summary>
    public Resource? SorceryPool => SorceryPoints.Pool(Character);

    /// <summary>Slots Font of Magic can turn into points: every level with one available, pact slots included.</summary>
    /// <remarks>The same list instance until its contents change, so a WPF ComboBox keeps its selection across refreshes.</remarks>
    public IReadOnlyList<SlotChoice> SlotsToConvert
    {
        get
        {
            var slots = Character.Spellcasting.Slots.Where(s => s.Available > 0).Select(s => new SlotChoice(s.Level, false, $"Level {s.Level}"));
            var pact = Character.Spellcasting.PactSlots;
            List<SlotChoice> now = [.. slots, .. pact.Available > 0 ? [new SlotChoice(pact.Level, true, $"Pact level {pact.Level}")] : Array.Empty<SlotChoice>()];
            if (!now.SequenceEqual(_slotsToConvert)) _slotsToConvert = now;
            return _slotsToConvert;
        }
    }

    private IReadOnlyList<SlotChoice> _slotsToConvert = [];
    private SlotChoice? _convertChoice;

    /// <summary>The slot "Slot → points" converts: the last pick while it is still available, else the first. Null (a list reset) is ignored.</summary>
    public SlotChoice? ConvertChoice
    {
        get => _convertChoice is { } c && SlotsToConvert.Contains(c) ? c : SlotsToConvert.FirstOrDefault();
        set { if (value is not null) _convertChoice = value; }
    }

    /// <summary>Slot levels Font of Magic can create, with their cost.</summary>
    public IReadOnlyList<SlotChoice> SlotsToCreate { get; } =
        [.. Enumerable.Range(1, 5).Select(l => new SlotChoice(l, false, $"Level {l} ({SorceryPoints.SlotCost(l)} points)"))];

    /// <summary>Font of Magic: a slot (parameter <see cref="SlotChoice"/>) into points.</summary>
    public ICommand ConvertSlotToPoints { get; }
    /// <summary>Font of Magic: points into a slot (parameter <see cref="SlotChoice"/> or its level).</summary>
    public ICommand CreateSpellSlot { get; }

    /// <summary>A button's CommandParameter ("5") or, with no parameter, the typed amount.</summary>
    private int Amount(object? parameter) =>
        parameter is string s && int.TryParse(s, out var n) ? n : parameter is int i ? i : HpInput;

    private void Act(string action, Func<Character, string> operation)
    {
        _log.LogDebug("Gameplay action: {Action}", action);
        Record(operation(Character));
    }

    public void Record(string message)
    {
        ActivityLog.Insert(0, $"{DateTime.Now:HH:mm}  {message}");
        while (ActivityLog.Count > MaxLogEntries) ActivityLog.RemoveAt(ActivityLog.Count - 1);
    }

    private async Task QuickAdd(string title, IReadOnlyList<object>? kinds, Func<Character, QuickAddResult, string> add,
        object? defaultKind = null, bool withDescription = true)
    {
        var result = await _dialogs.QuickAddAsync(title, kinds, defaultKind, withDescription);
        if (result is null) return;
        Act(title, c => add(c, result));
    }

    private async Task DoShortRest()
    {
        if (!await _dialogs.ShortRestAsync(this, Character)) return;
        Act("Short Rest", c => Describe(_rest.Rest(c, RestKind.Short)));
    }

    private async Task DoRollAttack(object? parameter)
    {
        if (parameter is not Attack attack) return;
        var vm = new AttackRollViewModel(Character, attack, Random.Shared);
        if (await _dialogs.AttackRollAsync(vm)) Record(vm.LogLine);
    }

    /// <summary>The built-in spell list, logging each add; its "Custom spell…" falls back to the typed-in quick add.</summary>
    private async Task DoQuickAddSpell()
    {
        var picker = new SpellPickerViewModel(Character);
        picker.SpellAdded += s => Record($"Added spell: {s.Name}.");
        if (await _dialogs.SpellPickerAsync(picker)) await QuickAddCustomSpell();
    }

    private Task QuickAddCustomSpell() => QuickAdd("Add spell (level)", Lookups.SpellLevels.Cast<object>().ToList(), (c, r) =>
    {
        c.Spellcasting.Spells.Add(new Spell { Name = r.Name, Level = (int)r.Kind!, Prepared = true, Description = r.Description });
        return $"Added spell: {r.Name}.";
    }, 1);

    /// <summary>
    /// A spell with an attack or damage opens the roll dialog first, where a leveled spell picks its slot level;
    /// Done casts it at that level and logs the roll, Cancel casts nothing. Other spells cast straight away.
    /// </summary>
    private async Task DoCastSpell(object? parameter, bool asRitual)
    {
        if (parameter is not Spell spell) return;
        _log.LogDebug("Gameplay action: {Action}", $"{(asRitual ? "Ritual" : "Cast")} {spell.Name}");
        var rolls = spell.SpellAttack || !string.IsNullOrWhiteSpace(spell.Damage);
        var metamagic = !asRitual && AttackRollViewModel.OffersMetamagic(Character);
        var vm = rolls || metamagic ? AttackRollViewModel.ForSpell(Character, spell, Random.Shared, asRitual) : null;
        // Without a slot to pick, cast now: the cast reports a missing slot instead of a pointless roll.
        if (vm is null || (spell.Level > 0 && !asRitual && !vm.HasCastLevels))
        {
            Record(Character.CastSpell(spell, asRitual: asRitual));
            return;
        }
        if (!await _dialogs.AttackRollAsync(vm)) return;
        Record(Character.CastSpell(spell, vm.HasCastLevels ? vm.CastLevel : null, asRitual, vm.SelectedMetamagic));
        if (vm.HasRolls) Record(vm.LogLine);
        if (vm is { IsHealing: true, ApplyToSelf: true, Total: { } healed }) Record(Character.Heal(healed));
        // Eldritch Blast's later beams: one roll each, already cast; Cancel skips the rest.
        for (var beam = 2; beam <= CharacterRules.Beams(Character, spell); beam++)
        {
            var next = AttackRollViewModel.ForSpell(Character, spell, Random.Shared, beam: beam);
            if (!await _dialogs.AttackRollAsync(next)) break;
            Record(next.LogLine);
        }
    }

    private async Task DoUseResource(object? parameter)
    {
        if (parameter is not Resource r) return;
        var roll = r.Current == 0 || string.IsNullOrWhiteSpace(r.Roll) ? null : ResourceFormula.TryResolve(Character, r.Roll);
        if (roll is null)
        {
            var unreadable = r.Current > 0 && !string.IsNullOrWhiteSpace(r.Roll);
            Act($"Use {r.Name}", c =>
                !c.UseResource(r) ? $"{r.Name} has no uses left."
                : $"Used {r.Name} ({r.Current}/{r.Maximum} left).{(unreadable ? $" Couldn't read the roll \"{r.Roll.Trim()}\"." : "")}");
            return;
        }

        var vm = new ResourceUseViewModel(Character, r, roll, Random.Shared);
        if (await _dialogs.UseResourceAsync(vm) && vm.Total is int t)
            Act($"Use {r.Name}", c => c.UseResourceWithRoll(r, t));
    }

    private async Task DoLongRest()
    {
        if (!await _dialogs.ConfirmAsync("Take a long rest? HP, hit dice, spell slots and long-rest resources will be restored.", "Long Rest"))
            return;
        Act("Long Rest", c => Describe(_rest.Rest(c, RestKind.Long)));
    }

    /// <summary>Spends one hit die during a short rest. Used by the short rest dialog.</summary>
    public void SpendHitDie(int size, int roll) => Act($"Spend hit die ({roll})", c =>
    {
        var healed = c.SpendHitDie(size, roll);
        return $"Spent a hit die (rolled {roll}): healed {healed}.";
    });

    private static string Describe(RestReport report)
    {
        var title = report.Kind == RestKind.Long ? "Long rest" : "Short rest";
        if (!report.Completed) return $"{title} not completed: {string.Join(" ", report.NeedsAttention)}";
        var text = $"{title}: {string.Join(" ", report.Changes)}";
        return report.NeedsAttention.Count > 0 ? $"{text} Check: {string.Join(" ", report.NeedsAttention)}" : text;
    }
}

public sealed record QuickAddResult(string Name, object? Kind, string Description);

/// <summary>The parameter for <see cref="PlayViewModel.SpendResource"/>.</summary>
public sealed record ResourceSpend(Resource Resource, int Amount);

/// <summary>A spell slot level for the Font of Magic pickers; <see cref="Pact"/> for the Warlock's pact slot.</summary>
public sealed record SlotChoice(int Level, bool Pact, string Label);
