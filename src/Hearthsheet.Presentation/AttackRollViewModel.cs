using System.Globalization;
using System.Windows.Input;
using Hearthsheet.Core.Domain;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Presentation;

/// <summary>One damage-dice entry: what to roll, what was typed, and whether it is a legal result.</summary>
public sealed class DamageBox : Observable
{
    private readonly Action _changed;
    private readonly string _untypedLabel;

    internal DamageBox(DamagePart part, Action changed, string untypedLabel = "damage")
    {
        _changed = changed;
        _untypedLabel = untypedLabel;
        Apply(part);
    }

    public DamagePart Part { get; private set; } = null!;
    public string Label { get; private set; } = "";
    public int Min { get; private set; }
    public int Max { get; private set; }
    /// <summary>"(1–8)", the range to type; with a flat bonus, "(roll 1–8, total 4–11)", since the box takes the dice alone.</summary>
    public string RangeText { get; private set; } = "";
    public int? Value { get; private set; }
    public string? Error { get; private set; }

    public string Input
    {
        get;
        set
        {
            if (!Set(ref field, value ?? "")) return;
            Validate();
            _changed();
        }
    } = "";

    /// <summary>Swaps in the crit-doubled (or normal) part, keeping what was typed.</summary>
    internal void Apply(DamagePart part)
    {
        Part = part;
        (Min, Max) = AttackMath.Range(part);
        var dice = string.Join(" + ", part.Dice.Select(d => $"{d.Count}d{d.Sides}"));
        var flat = part.Flat > 0 ? $" + {part.Flat}" : part.Flat < 0 ? $" − {-part.Flat}" : "";
        Label = $"{dice}{flat} {(part.Type.Length > 0 ? part.Type : _untypedLabel)}".TrimEnd();
        RangeText = part.Flat == 0 ? $"({Min}–{Max})" : $"(roll {Min}–{Max}, total {Min + part.Flat}–{Max + part.Flat})";
        Validate();
        Raise(string.Empty);
    }

    private void Validate()
    {
        Value = null;
        Error = null;
        var text = Input.Trim();
        if (text.Length > 0)
        {
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) Error = "Enter a whole number";
            else if (n < Min || n > Max) Error = $"Between {Min} and {Max}";
            else Value = n;
        }
        Raise(nameof(Value));
        Raise(nameof(Error));
    }
}

/// <summary>
/// The attack-roll dialog's state: the player rolls physical dice and types them in, or lets the app roll
/// whatever is still empty. Nothing here touches the character; the caller logs <see cref="LogLine"/>.
/// </summary>
public sealed class AttackRollViewModel : Observable
{
    private readonly Random _random;
    private readonly Func<int, IReadOnlyList<DamagePart>?> _partsAt;
    private IReadOnlyList<DamagePart>? _baseParts;
    private List<DamageBox> _boxes = [];
    private List<int> _boxPartIndex = [];
    private bool _critical;
    private bool _automaticCrit;
    private bool _manualCrit;
    private int? _lastUsed;

    public AttackRollViewModel(Character c, Attack attack, Random random)
        : this(new AttackRow(c, attack).DisplayName, CharacterRules.AttackBonus(c, attack), true, "",
            CharacterRules.DamageRoll(c, attack), _ => CharacterRules.DamageParts(c, attack), [], random)
    {
    }

    /// <summary>
    /// A spell: the d20 only for a spell attack, the save DC for a saving-throw spell. A leveled spell cast with a slot
    /// offers the available slot levels (<see cref="CastLevels"/>) and scales its damage to the one picked.
    /// </summary>
    public static AttackRollViewModel ForSpell(Character c, Spell spell, Random random, bool asRitual = false)
    {
        var save = spell.Save is { } a ? $"DC {CharacterRules.SpellSaveDc(c, spell)?.ToString() ?? "?"} {a} save" : "";
        IReadOnlyList<int> levels = asRitual ? [] : CharacterRules.CastLevels(c, spell);
        return new(spell.Name, CharacterRules.SpellAttackBonus(c, spell) ?? 0, spell.SpellAttack, save, spell.Damage,
            level => CharacterRules.SpellDamageParts(c, spell, level), levels, random, spell.Healing);
    }

    private AttackRollViewModel(string name, int attackBonus, bool hasAttackRoll, string saveText,
        string rawDamage, Func<int, IReadOnlyList<DamagePart>?> partsAt, IReadOnlyList<int> castLevels, Random random,
        bool isHealing = false)
    {
        IsHealing = isHealing;
        _untyped = isHealing ? "healing" : "damage";
        _random = random;
        Name = name;
        AttackBonus = attackBonus;
        HasAttackRoll = hasAttackRoll;
        SaveText = saveText;
        BonusText = hasAttackRoll ? CharacterRules.FormatModifier(AttackBonus) : "";
        RawDamage = rawDamage;
        _partsAt = partsAt;
        CastLevels = castLevels;
        CastLevel = castLevels.Count > 0 ? castLevels[0] : 0;
        LoadParts();
        RollForMe = new RelayCommand(DoRollForMe);
    }

    /// <summary>Slot levels to pick from; empty when nothing is picked (attacks, cantrips, rituals).</summary>
    public IReadOnlyList<int> CastLevels { get; }

    /// <summary>A healing spell: the dice are healing, and the total can be applied to this character.</summary>
    public bool IsHealing { get; }
    private readonly string _untyped;

    /// <summary>For a healing spell, Done also heals this character by <see cref="Total"/>.</summary>
    public bool ApplyToSelf { get; set => Set(ref field, value); }

    /// <summary>The sum of every rolled part, once all of them are in; null until then.</summary>
    public int? Total => IsComplete && HasStructuredDamage && D20Used() != 1 ? Totals().Sum(t => t.Total) : null;
    public bool HasCastLevels => CastLevels.Count > 0;

    /// <summary>The slot level the spell is cast with; changing it rescales the damage and clears the damage rolls.</summary>
    public int CastLevel
    {
        get;
        set
        {
            if (!Set(ref field, value)) return;
            LoadParts();
            Raise(nameof(Boxes));
            Changed();
        }
    }

    private void LoadParts()
    {
        // A part with no dice and no flat (a weapon with blank dice) has nothing to show or total.
        _baseParts = _partsAt(CastLevel)?.Where(p => p.Dice.Count > 0 || p.Flat != 0).ToList();
        _boxes = [];
        _boxPartIndex = [];
        if (_baseParts is null) return;
        var parts = CurrentParts();
        for (var i = 0; i < parts.Count; i++)
            if (parts[i].Dice.Count > 0)
            {
                _boxes.Add(new DamageBox(parts[i], Changed, _untyped));
                _boxPartIndex.Add(i);
            }
    }

    public string Name { get; }
    public int AttackBonus { get; }
    public string BonusText { get; }
    /// <summary>False for a spell with no attack roll: no d20, no crit.</summary>
    public bool HasAttackRoll { get; }
    /// <summary>E.g. "DC 15 Dexterity save"; empty when targets don't save.</summary>
    public string SaveText { get; }

    public RollMode Mode
    {
        get;
        set
        {
            if (!Set(ref field, value)) return;
            Raise(nameof(HasSecondD20));
            Changed();
        }
    }

    public bool HasSecondD20 => Mode != RollMode.Normal;

    public string D20First { get; set { if (Set(ref field, value ?? "")) Changed(); } } = "";
    public string D20Second { get; set { if (Set(ref field, value ?? "")) Changed(); } } = "";

    public string? D20Error =>
        Invalid(D20First) || (HasSecondD20 && Invalid(D20Second)) ? "Between 1 and 20" : null;

    public bool IsCritical
    {
        get => _critical;
        set
        {
            _automaticCrit = false;
            _manualCrit = true; // a manual tick or untick is never changed by later d20 edits
            SetCritical(value);
        }
    }

    public IReadOnlyList<DamageBox> Boxes => _boxes;

    public bool HasStructuredDamage => _baseParts is not null;
    public string RawDamage { get; }
    public string FallbackInput
    {
        get;
        set
        {
            if (!Set(ref field, value ?? "")) return;
            Raise(nameof(FallbackValue));
            Raise(nameof(FallbackError));
            Changed();
        }
    } = "";

    public int? FallbackValue =>
        int.TryParse(FallbackInput.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 9999 ? n : null;

    public string? FallbackError
    {
        get
        {
            var text = FallbackInput.Trim();
            if (text.Length == 0 || FallbackValue is not null) return null;
            return text.All(char.IsAsciiDigit) ? "Between 0 and 9999" : "Enter a whole number";
        }
    }

    public ICommand RollForMe { get; }

    public string ToHitText
    {
        get
        {
            if (D20Used() is not { } used) return "";
            if (used == 1) return "Natural 1: miss";
            var total = used + AttackBonus;
            return used == 20
                ? $"Natural 20: critical hit, {total} to hit"
                : $"{used} {(AttackBonus >= 0 ? "+" : "−")} {Math.Abs(AttackBonus)} = {total} to hit";
        }
    }

    /// <summary>"Fire 7 · Total 7"; blank until at least one damage roll is in (flat-only damage has no boxes and always shows).</summary>
    public string TotalsText
    {
        get
        {
            if (_boxes.Count > 0 && _boxes.All(b => b.Value is null)) return "";
            var totals = Totals();
            return totals.Count == 0 ? "" : string.Join(" · ",
                totals.Select(t => $"{Capitalize(t.Type.Length > 0 ? t.Type : _untyped)} {t.Total}")
                    .Append($"Total {totals.Sum(t => t.Total)}"));
        }
    }

    /// <summary>The d20 is resolved (or left blank) and all the damage is in.</summary>
    public bool IsComplete
    {
        get
        {
            var d20Blank = D20First.Trim().Length == 0 && (!HasSecondD20 || D20Second.Trim().Length == 0);
            if (!d20Blank && D20Used() is null) return false;
            if (D20Used() == 1) return true;
            return HasStructuredDamage ? _boxes.All(b => b.Value is not null) : FallbackValue is not null;
        }
    }

    public string LogLine
    {
        get
        {
            var used = D20Used();
            if (used == 1) return $"{Name}: natural 1 (miss)";
            var pieces = new List<string>();
            if (used is { } u) pieces.Add($"{u + AttackBonus} to hit{(IsCritical ? " (crit)" : "")}");
            else if (IsCritical) pieces.Add("crit");
            if (HasStructuredDamage)
            {
                var totals = Totals();
                if (totals.Count > 0) pieces.Add(string.Join(" + ", totals.Select(t => $"{t.Total} {(t.Type.Length > 0 ? t.Type : _untyped)}")));
            }
            else if (FallbackValue is { } f) pieces.Add($"{f} damage");
            if (SaveText.Length > 0) pieces.Add(SaveText);
            var line = pieces.Count == 0 ? $"{Name}: no roll" : $"{Name}: {string.Join(", ", pieces)}";
            return IsComplete ? line : line + " (partial)";
        }
    }

    private int? D20Used() => AttackMath.D20Used(Mode, Parse20(D20First), Parse20(D20Second));

    private static int? Parse20(string text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 20 ? n : null;

    private static bool Invalid(string text) => text.Trim().Length > 0 && Parse20(text) is null;

    private IReadOnlyList<DamagePart> CurrentParts() =>
        _baseParts is null ? [] : IsCritical ? AttackMath.ForCritical(_baseParts) : _baseParts;

    private IReadOnlyList<(string Type, int Total)> Totals()
    {
        var sums = new int?[_baseParts?.Count ?? 0];
        for (var i = 0; i < _boxes.Count; i++) sums[_boxPartIndex[i]] = _boxes[i].Value;
        return AttackMath.Totals(CurrentParts(), sums);
    }

    private static string Capitalize(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private void SetCritical(bool value)
    {
        if (!Set(ref _critical, value, nameof(IsCritical))) return;
        var parts = CurrentParts();
        for (var i = 0; i < _boxes.Count; i++) _boxes[i].Apply(parts[_boxPartIndex[i]]);
        Changed();
    }

    /// <summary>A d20 or damage entry changed: follow the d20 into or out of an automatic crit, then refresh the results.</summary>
    private void Changed()
    {
        var used = D20Used();
        if (used != _lastUsed)
        {
            _lastUsed = used;
            if (used == 20 && !_manualCrit)
            {
                _automaticCrit = true;
                SetCritical(true);
            }
            else if (used != 20 && _automaticCrit)
            {
                _automaticCrit = false;
                SetCritical(false);
            }
        }
        Raise(nameof(D20Error));
        Raise(nameof(ToHitText));
        Raise(nameof(TotalsText));
        Raise(nameof(IsComplete));
        Raise(nameof(Total));
        Raise(nameof(LogLine));
    }

    /// <summary>Rolls the d20s first so a natural 20 doubles the dice before they are rolled.</summary>
    private void DoRollForMe()
    {
        if (HasAttackRoll && Parse20(D20First) is null) D20First = _random.Next(1, 21).ToString(CultureInfo.InvariantCulture);
        if (HasAttackRoll && HasSecondD20 && Parse20(D20Second) is null) D20Second = _random.Next(1, 21).ToString(CultureInfo.InvariantCulture);
        foreach (var box in _boxes.Where(b => b.Value is null))
            box.Input = AttackMath.RollDice(box.Part, _random).ToString(CultureInfo.InvariantCulture);
    }
}
