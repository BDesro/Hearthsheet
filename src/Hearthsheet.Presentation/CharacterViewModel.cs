using System.Collections;
using System.Collections.ObjectModel;
using System.Windows.Input;
using Hearthsheet.Core.Application;
using Hearthsheet.Core.Content;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;
using Microsoft.Extensions.Logging;

namespace Hearthsheet.Presentation;

/// <summary>
/// The one view model for an open character, shared by the Sheet, Details and Play views. Stored values
/// bind straight to <see cref="Character"/>; derived values are computed here from CharacterRules and
/// refreshed whenever the session reports a change, so all views always show the same state.
/// </summary>
public sealed class CharacterViewModel : Observable, IDisposable
{
    private readonly CharacterSession _session;
    private readonly IDialogs _dialogs;
    private readonly ILogger _log;
    private readonly Action<Action> _postToUi;
    private bool _refreshQueued;

    public CharacterViewModel(CharacterSession session, RestService rest, IDialogs dialogs, ILogger log, Action<Action> postToUi)
    {
        _session = session;
        _dialogs = dialogs;
        _log = log;
        _postToUi = postToUi;
        var c = session.Character;

        Abilities = [.. AbilityInfo.All.Select(a => new AbilityRow(c, a))];
        Saves = [.. c.SavingThrows.Select(s => new SaveRow(c, s))];
        Skills = [.. c.Skills.Select(s => new SkillRow(c, s))];
        SpellLevels = [.. Enumerable.Range(0, 10).Select(l => new SpellLevelRow(l, l == 0 ? null : c.Spellcasting.SlotLevel(l)))];
        Conditions = [.. Enum.GetValues<Condition>().Select(x => new ConditionToggle(c, x))];

        CycleSkillProficiency = new RelayCommand<SkillRow>(row => row.Model.Proficiency = row.Proficiency switch
        {
            ProficiencyLevel.None => ProficiencyLevel.Proficient,
            ProficiencyLevel.Proficient => ProficiencyLevel.Expertise,
            _ => ProficiencyLevel.None,
        });
        AddAttack = new RelayCommand(() => c.Attacks.Add(new Attack { Name = "New attack" }));
        AddItem = new RelayCommand(() => c.Items.Add(new Item { Name = "New item" }));
        AddWondrousItem = new RelayCommand(() => c.WondrousItems.Add(new Item { Name = "New wondrous item" }));
        AddWeapon = new RelayCommand(() =>
        {
            var weapon = new Weapon { Name = "New weapon" };
            c.Weapons.Add(weapon);
            c.Attacks.Add(new Attack { WeaponId = weapon.Id });
        });
        AddWeaponEffect = new RelayCommand(p => (p as Weapon)?.Effects.Add(new WeaponEffect { Name = "New effect" }));
        AddFeature = new RelayCommand(() => c.Features.Add(new Feature { Name = "New feature" }));
        AddProficiency = new RelayCommand(p => c.Proficiencies.Add(new Proficiency
        {
            Category = p is ProficiencyCategory cat ? cat : ProficiencyCategory.Other,
            // A weapon entry starts blank for picking types; a placeholder would show up as a custom type.
            Name = p is ProficiencyCategory.Weapon ? "" : "New proficiency",
        }));
        AddSpell = new RelayCommand(p => c.Spellcasting.Spells.Add(new Spell { Name = "New spell", Level = p is int l ? l : 0 }));
        AddSpellFromList = new RelayCommand(async () =>
        {
            if (await _dialogs.SpellPickerAsync(new SpellPickerViewModel(c))) AddSpell.Execute(1); // "Custom spell…": a blank row to fill in
        });
        AddResource = new RelayCommand(() => c.Resources.Add(new Resource { Name = "New resource" }));
        AddEffect = new RelayCommand(() => c.Effects.Add(new Effect { Name = "New effect" }));
        AddModifier = new RelayCommand(p => (p switch
        {
            Item i => i.Modifiers,
            Effect e => e.Modifiers,
            Feature f => f.Modifiers,
            Spell s => s.Modifiers,
            _ => null,
        })?.Add(new Modifier { Target = StatTargets.ArmorClass, Value = 1 }));
        RemoveEntry = new RelayCommand(RemoveEntryWithConfirmation, p => p is not null);
        ApplyClassDefaults = new RelayCommand(async () =>
        {
            if (!await _dialogs.ConfirmAsync("Apply class defaults to every class entry? This fills blank hit dice, caster types and spellcasting abilities from the " +
                                  "built-in classes, takes saving throws from the first class, sets average maximum HP, refills hit dice and recomputes spell slots.", "Apply class defaults"))
                return;
            CharacterFactory.ApplyClassDefaults(c);
            _log.LogInformation("Class defaults applied: {Class}", CharacterRules.ClassAndLevelText(c));
        });

        AddClass = new RelayCommand(() => DoLevelUp(null), CanLevelUp);
        LevelUp = new RelayCommand(() => DoLevelUp(c.Identity.Classes[0].Name), CanLevelUp);
        MoveClassUp = new RelayCommand<ClassLevel>(e => MoveClass(e, -1));
        MoveClassDown = new RelayCommand<ClassLevel>(e => MoveClass(e, 1));

        Play = new PlayViewModel(this, rest, dialogs, log);
        _session.Changed += OnSessionChanged;
        SyncCollections();
    }

    public Character Character => _session.Character;
    public CharacterSession Session => _session;
    public PlayViewModel Play { get; }

    public IReadOnlyList<AbilityRow> Abilities { get; }
    public IReadOnlyList<SaveRow> Saves { get; }
    public IReadOnlyList<SkillRow> Skills { get; }
    public IReadOnlyList<SpellLevelRow> SpellLevels { get; }
    public IReadOnlyList<ConditionToggle> Conditions { get; }
    public ObservableCollection<AttackRow> Attacks { get; } = [];
    public ObservableCollection<WeaponRow> Weapons { get; } = [];

    // Derived values.
    public int ProficiencyBonus => CharacterRules.ProficiencyBonus(Character);
    public int ArmorClass => CharacterRules.ArmorClass(Character);
    public int Initiative => CharacterRules.Initiative(Character);
    public int Speed => CharacterRules.Speed(Character);
    public int MaxHitPoints => CharacterRules.MaxHitPoints(Character);
    public bool MaxHpModified => MaxHitPoints != Character.Combat.MaxHp;
    public int PassivePerception => CharacterRules.PassivePerception(Character);
    public int HitDiceTotal => CharacterRules.HitDiceTotal(Character);
    public string HitDiceText => string.Join(" · ", CharacterRules.HitDicePools(Character).Select(p => $"{p.Remaining} / {p.Total} d{p.Size}"));
    public bool IsMulticlass => Character.Identity.Classes.Count > 1;
    public string HitDiceTotalText => "Total " + string.Join(" + ", CharacterRules.HitDicePools(Character).Select(p => $"{p.Total}d{p.Size}"));
    public string HitDiceRemainingText => string.Join(" · ", CharacterRules.HitDicePools(Character).Select(p => $"{p.Remaining}d{p.Size}"));
    /// <summary>One "Wizard · INT · DC 15 · +7 · up to 2nd" line per casting entry (the class's highest learnable spell level).</summary>
    public IReadOnlyList<string> CasterLines =>
        [.. Character.Identity.Classes.Where(e => e.SpellcastingAbility is not null).Select(e =>
            $"{e.Name} · {e.SpellcastingAbility!.Value.Abbreviation()} · DC {CharacterRules.SpellSaveDc(Character, e)} · {CharacterRules.FormatModifier(CharacterRules.SpellAttackBonus(Character, e)!.Value)}"
            + (e.Caster == CasterType.None ? "" : SrdCatalog.MaxSpellLevel(e) is > 0 and var max ? $" · up to {Ordinal(max)}" : " · no slots yet"))];

    private static string Ordinal(int n) => n + (n switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
    /// <summary>The entry the sheet's ability picker edits: the primary caster, or the first class until one casts.</summary>
    public ClassLevel SpellcastingEntry => CharacterRules.PrimaryCaster(Character) ?? FirstClass;
    public string ClassSummary => CharacterRules.ClassSummary(Character);
    public string ClassLevelHeader => $"Class & Level · total {TotalLevel}";
    /// <summary>One pip per pact slot, filled while available.</summary>
    public IReadOnlyList<SlotPip> PactPips
    {
        get
        {
            var pact = Character.Spellcasting.PactSlots;
            return [.. Enumerable.Range(0, pact.Maximum).Select(i => new SlotPip(pact.Level, i >=pact.Maximum - pact.Expended))];
        }
    }

    public string SpellSaveDc => CharacterRules.SpellSaveDc(Character)?.ToString() ?? "—";
    public string SpellAttackBonus => CharacterRules.SpellAttackBonus(Character) is { } b ? CharacterRules.FormatModifier(b) : "—";
    public string CarriedWeightText => $"{CharacterRules.CarriedWeight(Character):0.#} / {CharacterRules.CarryingCapacity(Character)} lb";
    public bool IsDying => CharacterRules.IsDying(Character);
    public bool IsDead => CharacterRules.IsDead(Character);
    public bool IsStable => Character.Combat.IsStable && Character.Combat.CurrentHp == 0 && !IsDead;
    public string VitalStatus => IsDead ? "Dead" : IsStable ? "Stable" : IsDying ? "Dying" : "";
    public string Title => string.IsNullOrWhiteSpace(Character.Identity.Name) ? "Unnamed character" : Character.Identity.Name;
    public string Summary => $"{Character.Identity.Species} {CharacterRules.ClassAndLevelText(Character)}".Trim();
    /// <summary>The class entry the single-class editors bind to.</summary>
    public ClassLevel FirstClass => Character.Identity.Classes[0];
    public IReadOnlyList<string> WeaponTypeOptions => CharacterRules.WeaponTypeOptions(Character);
    /// <summary>True when two or more class entries cast, so spells carry a class and their own DC.</summary>
    public int TotalLevel => CharacterRules.TotalLevel(Character);
    public bool IsOverLevelCap => TotalLevel > 20;
    /// <summary>Spell Class column choices: the entries that cast.</summary>
    public IReadOnlyList<string> CasterNames => [.. Character.Identity.Classes.Where(e => e.SpellcastingAbility is not null).Select(e => e.Name)];
    private bool CanLevelUp() => TotalLevel < 20;
    public bool IsMultiCaster => Character.Identity.Classes.Count(e => e.SpellcastingAbility is not null) >= 2;
    public bool HasSpellcasting => Character.Identity.Classes.Any(e => e.SpellcastingAbility is not null) || Character.Spellcasting.Spells.Count > 0;

    public ICommand CycleSkillProficiency { get; }
    public ICommand AddAttack { get; }
    public ICommand AddItem { get; }
    public ICommand AddWondrousItem { get; }
    public ICommand AddWeapon { get; }
    public ICommand AddWeaponEffect { get; }
    public ICommand AddFeature { get; }
    public ICommand AddProficiency { get; }
    public ICommand AddSpell { get; }
    /// <summary>Opens the built-in spell list.</summary>
    public ICommand AddSpellFromList { get; }

    /// <summary>A Sorcerer 2+ (the app manages their Sorcery Points); Details offers Metamagic only then.</summary>
    public bool HasSorceryPool => SorceryPoints.Pool(Character) is not null;

    /// <summary>Every built-in Metamagic option, ticked when the character knows it.</summary>
    public IReadOnlyList<MetamagicToggle> MetamagicOptions =>
        field ??= [.. MetamagicCatalog.All.Select(o => new MetamagicToggle(Character, o))];

    /// <summary>A Warlock 2+, or anyone who already knows an invocation (Eldritch Adept).</summary>
    public bool HasInvocations => InvocationCatalog.WarlockLevel(Character) >= 2 || InvocationOptions.Any(o => o.IsKnown);

    /// <summary>"2 known; a level 5 Warlock knows 3."</summary>
    public string InvocationText => $"{InvocationOptions.Count(o => o.IsKnown)} known"
        + (InvocationCatalog.WarlockLevel(Character) is >= 2 and var level ? $"; a level {level} Warlock knows {InvocationCatalog.KnownAt(level)}." : ".");

    /// <summary>Every built-in Eldritch Invocation, ticked when the character has it as a feature.</summary>
    public IReadOnlyList<InvocationToggle> InvocationOptions =>
        field ??= [.. InvocationCatalog.All.Select(o => new InvocationToggle(Character, o, _dialogs))];
    public ICommand AddResource { get; }
    public ICommand AddEffect { get; }
    public ICommand AddModifier { get; }
    public ICommand RemoveEntry { get; }
    public ICommand ApplyClassDefaults { get; }
    public ICommand AddClass { get; }
    public ICommand LevelUp { get; }
    public ICommand MoveClassUp { get; }
    public ICommand MoveClassDown { get; }

    /// <param name="className">The class the dialog starts on; null starts blank, for adding a new class.</param>
    private async Task DoLevelUp(string? className)
    {
        if (await _dialogs.LevelUpAsync(Character, className) is not { } choice) return;
        var (name, options) = choice;
        var report = CharacterFactory.LevelUp(Character, name, options);
        if (!report.Completed)
        {
            await _dialogs.InfoAsync(string.Join(Environment.NewLine, report.NeedsAttention));
            return;
        }
        var lines = report.Changes.ToList();
        var check = report.Warnings.Concat(report.NeedsAttention).ToList();
        if (check.Count > 0) lines.Add("Check: " + string.Join(" ", check));
        var text = string.Join(Environment.NewLine, lines);
        await _dialogs.InfoAsync(text);
        _log.LogInformation("Level up {Class}: {Report}", name, text);
        Play.Record(text);
    }

    private void MoveClass(ClassLevel entry, int by)
    {
        var classes = Character.Identity.Classes;
        var to = classes.IndexOf(entry) + by;
        if (to >= 0 && to < classes.Count) classes.Move(classes.IndexOf(entry), to);
    }

    /// <summary>Coalesces bursts of model changes (e.g. a long rest touches dozens of values) into one refresh.</summary>
    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        _postToUi(Refresh);
    }

    private void Refresh()
    {
        _refreshQueued = false;
        SyncCollections();
        foreach (var row in Abilities) row.Refresh();
        foreach (var row in Saves) row.Refresh();
        foreach (var row in Skills) row.Refresh();
        foreach (var row in Attacks) row.Refresh();
        foreach (var row in Weapons) row.Refresh();
        foreach (var row in SpellLevels) row.Refresh();
        foreach (var row in Conditions) row.Refresh();
        foreach (var row in InvocationOptions) row.Refresh();
        Raise(string.Empty);
        Play.Refresh();
    }

    private void SyncCollections()
    {
        Sync(Attacks, Character.Attacks, r => r.Model, a => new AttackRow(Character, a));
        Sync(Weapons, Character.Weapons, r => r.Model, w => new WeaponRow(Character, w));
        foreach (var level in SpellLevels)
            Sync(level.Spells, Character.Spellcasting.Spells.Where(s => s.Level == level.Level).ToList(), s => s, s => s);
    }

    /// <summary>Makes <paramref name="rows"/> mirror <paramref name="models"/> by identity without rebuilding
    /// unchanged rows (rebuilding would steal keyboard focus from an editor in the list).</summary>
    private static void Sync<TModel, TRow>(ObservableCollection<TRow> rows, IList<TModel> models, Func<TRow, TModel> modelOf, Func<TModel, TRow> create)
        where TModel : class
    {
        for (var i = rows.Count - 1; i >= 0; i--)
            if (!models.Contains(modelOf(rows[i]))) rows.RemoveAt(i);
        for (var i = 0; i < models.Count; i++)
        {
            if (i < rows.Count && ReferenceEquals(modelOf(rows[i]), models[i])) continue;
            var existing = rows.Select((r, idx) => (r, idx)).FirstOrDefault(x => ReferenceEquals(modelOf(x.r), models[i]));
            if (existing.r is not null) rows.Move(existing.idx, i);
            else rows.Insert(i, create(models[i]));
        }
    }

    private async Task RemoveEntryWithConfirmation(object? entry)
    {
        var c = Character;
        (IList? list, string name) = entry switch
        {
            AttackRow r => (c.Attacks, r.Name),
            Attack a => (c.Attacks, a.Name),
            WeaponRow r => (c.Weapons, r.Model.Name),
            WeaponEffect e => (c.Weapons.Select(w => w.Effects).FirstOrDefault(list => list.Contains(e)), e.Name),
            Item i => (c.Items.Contains(i) ? c.Items : c.WondrousItems, i.Name),
            Feature f => (c.Features, f.Name),
            Proficiency p => (c.Proficiencies, p.Name),
            ClassLevel e => (c.Identity.Classes.Count > 1 ? c.Identity.Classes : null, e.Name),
            Spell s => (c.Spellcasting.Spells, s.Name),
            Resource r => (c.Resources, r.Name),
            Effect e => (c.Effects, e.Name),
            Modifier m => ((IList?)c.Items.Concat(c.WondrousItems).Select(i => i.Modifiers).Concat(c.Effects.Select(e => e.Modifiers))
                .Concat(c.Features.Select(f => f.Modifiers)).Concat(c.Spellcasting.Spells.Select(s => s.Modifiers)).FirstOrDefault(list => list.Contains(m)), $"{m.Target} modifier"),
            _ => (null, ""),
        };
        if (list is null) return;
        var model = entry switch { AttackRow r => r.Model, WeaponRow r => r.Model, _ => entry };
        // Confirm only when there's something to lose; blank placeholder entries go without asking.
        if (!string.IsNullOrWhiteSpace(name) && !name.StartsWith("New ", StringComparison.Ordinal)
            && !await _dialogs.ConfirmAsync($"Remove “{name}”?"))
            return;
        list.Remove(model);
        if (model is Weapon weapon)
            foreach (var attack in c.Attacks.Where(a => a.WeaponId == weapon.Id).ToList()) c.Attacks.Remove(attack);
        _log.LogDebug("Removed {Type}: {Name}", model!.GetType().Name, name);
    }

    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        _session.Dispose();
    }
}

/// <summary>A Details checkbox: whether the character knows this Metamagic option.</summary>
public sealed class MetamagicToggle(Character c, MetamagicOption option) : RowBase
{
    public string Name => option.Name;
    public string Label => option.CostsSpellLevel ? $"{option.Name} (spell level)" : $"{option.Name} ({option.Cost} point{(option.Cost == 1 ? "" : "s")})";

    public bool IsKnown
    {
        get => c.Spellcasting.Metamagic.Any(m => m.Trim().Equals(option.Name, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value == IsKnown) return;
            if (value) c.Spellcasting.Metamagic.Add(option.Name);
            else foreach (var m in c.Spellcasting.Metamagic.Where(m => m.Trim().Equals(option.Name, StringComparison.OrdinalIgnoreCase)).ToList())
                c.Spellcasting.Metamagic.Remove(m);
            Raise(nameof(IsKnown));
        }
    }
}

/// <summary>A Details checkbox: whether the character knows this Eldritch Invocation (has it as a feature).</summary>
public sealed class InvocationToggle(Character c, Invocation invocation, IDialogs dialogs) : RowBase
{
    public string Name => invocation.Name;

    /// <summary>"Sculptor of Flesh (Warlock 7; Polymorph once per long rest)".</summary>
    public string Label
    {
        get
        {
            var facts = string.Join("; ", new[]
            {
                invocation.Level > 0 ? $"Warlock {invocation.Level}" : "",
                invocation.Requires,
                invocation.Spell.Length > 0 ? $"{invocation.Spell} {(invocation.AtWill ? "at will" : "once per long rest")}" : "",
            }.Where(f => f.Length > 0));
            return facts.Length > 0 ? $"{Name} ({facts})" : Name;
        }
    }

    public bool IsKnown
    {
        get => InvocationCatalog.Knows(c, Name);
        set
        {
            if (value == IsKnown) return;
            if (value) InvocationCatalog.Learn(c, invocation);
            else _ = Forget();
            Raise(nameof(IsKnown));
        }
    }

    /// <summary>Asks first when the feature holds something the player typed.</summary>
    private async Task Forget()
    {
        var features = InvocationCatalog.FeaturesFor(c, Name).ToList();
        if (features.All(f => f.Description.Length == 0 && f.Modifiers.Count == 0)
            || await dialogs.ConfirmAsync($"Remove “{Name}” with its notes and modifiers?"))
            foreach (var f in features) c.Features.Remove(f);
        Raise(nameof(IsKnown));
    }
}
