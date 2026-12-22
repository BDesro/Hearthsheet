using Hearthsheet.Core.Content;
using Hearthsheet.Core.Rules;

namespace Hearthsheet.Core.Domain;

/// <summary>Gameplay operations. Every UI action routes through these so the rules live in one place.</summary>
public sealed partial class Character
{
    /// <summary>
    /// Applies damage: temporary HP absorb first, then current HP. Massive damage (overflow at or above
    /// max HP) kills outright; damage while at 0 HP causes death-save failures. While concentrating, the result
    /// names the CON save DC (half the damage, at least 10), or says concentration ended at 0 HP.
    /// </summary>
    public string TakeDamage(int amount, bool critical = false)
    {
        var concentrating = Spellcasting.Concentration;
        var result = ApplyDamage(amount, critical);
        if (amount <= 0 || concentrating.Length == 0) return result;
        if (Combat.CurrentHp > 0) return $"{result} Concentration save DC {Math.Max(10, amount / 2)} for {concentrating}.";
        EndConcentration();
        return $"{result} Concentration on {concentrating} ended.";
    }

    private string ApplyDamage(int amount, bool critical)
    {
        if (amount <= 0) return "No damage.";
        if (CharacterRules.IsDead(this)) return "Character is dead; damage ignored.";

        var max = CharacterRules.MaxHitPoints(this);
        var remaining = amount;
        var absorbed = Math.Min(Combat.TemporaryHp, remaining);
        Combat.TemporaryHp -= absorbed;
        remaining -= absorbed;
        var prefix = absorbed > 0 ? $"Temp HP absorbed {absorbed}. " : "";
        if (remaining == 0) return $"{prefix}Took {amount} damage.";

        if (Combat.CurrentHp == 0)
        {
            Combat.IsStable = false;
            if (remaining >= max)
            {
                Combat.DeathSaveFailures = 3;
                return $"{prefix}Took {remaining} damage at 0 HP: massive damage, character dies.";
            }
            Combat.DeathSaveFailures += critical ? 2 : 1;
            return $"{prefix}Took {remaining} damage at 0 HP: {(critical ? 2 : 1)} death save failure(s).";
        }

        var overflow = remaining - Combat.CurrentHp;
        Combat.CurrentHp = Math.Max(0, Combat.CurrentHp - remaining);
        if (Combat.CurrentHp > 0) return $"{prefix}Took {remaining} damage.";

        if (overflow >= max)
        {
            Combat.DeathSaveFailures = 3;
            return $"{prefix}Took {remaining} damage: massive damage, character dies.";
        }
        FallUnconscious();
        return $"{prefix}Took {remaining} damage and dropped to 0 HP.";
    }

    /// <summary>Heals up to max HP. Healing from 0 HP ends dying; the dead cannot be healed.</summary>
    public string Heal(int amount)
    {
        if (amount <= 0) return "No healing.";
        if (CharacterRules.IsDead(this)) return "Character is dead; healing has no effect.";
        var before = Combat.CurrentHp;
        RaiseHitPoints(before + amount);
        return $"Healed {Combat.CurrentHp - before} HP.";
    }

    /// <summary>Directly sets current HP (clamped to 0..max) while keeping dying/unconscious state consistent.</summary>
    public void SetHitPoints(int value)
    {
        var before = Combat.CurrentHp;
        Combat.CurrentHp = Math.Clamp(value, 0, CharacterRules.MaxHitPoints(this));
        if (before == 0 && Combat.CurrentHp > 0) Revive();
        else if (before > 0 && Combat.CurrentHp == 0) FallUnconscious();
    }

    // Healing never lowers HP that sits above max (e.g. after an effect raising max HP ended).
    private void RaiseHitPoints(int value)
    {
        if (Combat.CurrentHp < CharacterRules.MaxHitPoints(this)) SetHitPoints(value);
    }

    /// <summary>Temporary HP don't stack: the higher of current and new is kept.</summary>
    public void GrantTemporaryHitPoints(int amount) =>
        Combat.TemporaryHp = Math.Max(Combat.TemporaryHp, amount);

    public string RecordDeathSave(DeathSaveResult result)
    {
        if (!CharacterRules.IsDying(this)) return "Death saves only apply while dying.";
        switch (result)
        {
            case DeathSaveResult.CriticalSuccess:
                SetHitPoints(1);
                return "Natural 20: regained 1 HP.";
            case DeathSaveResult.CriticalFailure:
                Combat.DeathSaveFailures += 2;
                break;
            case DeathSaveResult.Failure:
                Combat.DeathSaveFailures += 1;
                break;
            default:
                Combat.DeathSaveSuccesses += 1;
                break;
        }
        if (CharacterRules.IsDead(this)) return "Third death save failure: character dies.";
        if (Combat.DeathSaveSuccesses >= 3)
        {
            Combat.IsStable = true;
            Combat.DeathSaveSuccesses = 0;
            Combat.DeathSaveFailures = 0;
            return "Third success: character is stable.";
        }
        return $"Death saves: {Combat.DeathSaveSuccesses} success, {Combat.DeathSaveFailures} failure.";
    }

    public void ResetDeathSaves()
    {
        Combat.DeathSaveSuccesses = 0;
        Combat.DeathSaveFailures = 0;
        Combat.IsStable = false;
    }

    /// <summary>Spends one die of the given size (from the first class entry with one left) with the given roll (1..size); heals roll + CON modifier (min 0).</summary>
    public int SpendHitDie(int size, int roll)
    {
        if (roll < 1 || roll > size)
            throw new ArgumentOutOfRangeException(nameof(roll), $"Roll must be between 1 and {size}.");
        var entry = Identity.Classes.FirstOrDefault(e => e.HitDie == size && e.HitDiceRemaining > 0)
                    ?? throw new InvalidOperationException($"No d{size} hit dice remaining.");
        if (CharacterRules.IsDead(this)) throw new InvalidOperationException("A dead character cannot spend hit dice.");

        entry.HitDiceRemaining--;
        var healing = Math.Max(0, roll + CharacterRules.AbilityModifier(this, Ability.Constitution));
        var before = Combat.CurrentHp;
        RaiseHitPoints(before + healing);
        return Combat.CurrentHp - before;
    }

    /// <summary>Font of Magic: expend one slot (a pact slot when <paramref name="pact"/>) for that many sorcery points, capped at the maximum.</summary>
    public string ConvertSlotToPoints(int slotLevel, bool pact = false)
    {
        if (SorceryPoints.Pool(this) is not { } pool) return "No sorcery points pool.";
        if (pool.Current >= pool.Maximum) return $"{pool.Name} is already full.";
        var kind = pact ? "pact slot" : "slot";
        if (pact)
        {
            if (Spellcasting.PactSlots.Level != slotLevel || !ExpendPactSlot()) return $"No level {slotLevel} pact slot available.";
        }
        else if (slotLevel is < 1 or > 9 || !ExpendSpellSlot(slotLevel)) return $"No level {slotLevel} slot available.";
        var gained = Math.Min(slotLevel, pool.Maximum - pool.Current);
        pool.Current += gained;
        var lost = slotLevel - gained;
        return $"Converted a level {slotLevel} {kind} into {slotLevel} sorcery point{(slotLevel == 1 ? "" : "s")} ({pool.Current}/{pool.Maximum})" +
               (lost > 0 ? $" ({lost} point{(lost == 1 ? "" : "s")} lost to the cap)." : ".");
    }

    /// <summary>Font of Magic: spend sorcery points for a created slot of level 1–5, which fades on a long rest.</summary>
    public string CreateSpellSlot(int slotLevel)
    {
        if (SorceryPoints.Pool(this) is not { } pool) return "No sorcery points pool.";
        if (slotLevel is < 1 or > 5) return "Font of Magic creates slots of level 1 to 5.";
        var cost = SorceryPoints.SlotCost(slotLevel);
        if (pool.Current < cost) return $"A level {slotLevel} slot costs {cost} sorcery points; {pool.Current} left.";
        pool.Current -= cost;
        Spellcasting.SlotLevel(slotLevel).Created++;
        return $"Created a level {slotLevel} slot for {cost} sorcery points ({pool.Current}/{pool.Maximum} left).";
    }

    /// <summary>Spends several uses in one action ("Used 3 Sorcery Points (4/7 left)."); refused, spending nothing, if too few are left.</summary>
    public string SpendResource(Resource resource, int amount)
    {
        if (amount <= 0) return "Nothing spent.";
        return UseResource(resource, amount)
            ? $"Used {amount} {resource.Name} ({resource.Current}/{resource.Maximum} left)."
            : $"{resource.Name} has only {resource.Current} left.";
    }

    public bool UseResource(Resource resource, int amount = 1)
    {
        if (amount <= 0 || resource.Current < amount) return false;
        resource.Current -= amount;
        return true;
    }

    /// <summary>Spends one use and applies the rolled total per the resource's Result (negative totals apply as 0).</summary>
    public string UseResourceWithRoll(Resource resource, int total)
    {
        if (resource.Result == ResourceResult.Heal && CharacterRules.IsDead(this)) return "Character is dead; healing has no effect.";
        if (!UseResource(resource)) return $"{resource.Name} has no uses left.";
        var applied = Math.Max(0, total);
        var text = $"Used {resource.Name} ({resource.Current}/{resource.Maximum} left): rolled {total}.";
        switch (resource.Result)
        {
            case ResourceResult.Heal:
                return $"{text} {Heal(applied)}";
            case ResourceResult.TemporaryHp:
                GrantTemporaryHitPoints(applied);
                return $"{text} Temporary HP now {Combat.TemporaryHp}.";
            default:
                return text;
        }
    }

    public void RestoreResource(Resource resource, int amount = 1) =>
        resource.Current = Math.Min(resource.Maximum, resource.Current + Math.Max(0, amount));

    /// <summary>Expends a slot of exactly the given level. Returns false when none is available.</summary>
    public bool ExpendSpellSlot(int level)
    {
        var slot = Spellcasting.SlotLevel(level);
        if (slot.Available <= 0) return false;
        slot.Expended++;
        return true;
    }

    public void RestoreSpellSlot(int level)
    {
        var slot = Spellcasting.SlotLevel(level);
        if (slot.Expended > 0) slot.Expended--;
    }

    public bool ExpendPactSlot()
    {
        if (Spellcasting.PactSlots.Available <= 0) return false;
        Spellcasting.PactSlots.Expended++;
        return true;
    }

    public void RestorePactSlot()
    {
        if (Spellcasting.PactSlots.Expended > 0) Spellcasting.PactSlots.Expended--;
    }

    /// <summary>
    /// Casts a spell: cantrips, rituals-as-rituals and an invocation's at-will spell at its own level are free; otherwise uses the lowest available slot at or
    /// above the requested level. Concentration spells replace any current concentration. A spell with
    /// modifiers puts them on the caster as an effect, which ends with the concentration or on a long rest.
    /// </summary>
    public string CastSpell(Spell spell, int? slotLevel = null, bool asRitual = false, IReadOnlyList<string>? metamagic = null)
    {
        // Metamagic is checked before anything is spent; the points go only once the slot is.
        var options = asRitual ? [] : metamagic ?? [];
        Resource? pool = null;
        var cost = 0;
        var name = spell.Name;
        if (options.Count > 0)
        {
            pool = SorceryPoints.Pool(this);
            if (pool is null) return "No sorcery points pool.";
            if (options.FirstOrDefault(o => MetamagicCatalog.Find(o) is null) is { } unknown) return $"Unknown Metamagic option: {unknown.Trim()}.";
            if (!MetamagicCatalog.IsValidCombination(options)) return "Only one Metamagic option per spell (Empowered can be added to another).";
            var chosen = options.Select(o => MetamagicCatalog.Find(o)!).ToList();
            cost = chosen.Sum(o => MetamagicCatalog.CostFor(o, spell));
            var names = string.Join(", ", chosen.Select(o => o.Name));
            if (pool.Current < cost) return $"{names} needs {cost} sorcery points; {pool.Current} left.";
            name = $"{spell.Name} ({names}, {cost} sorcery point{(cost == 1 ? "" : "s")})";
        }

        string result;
        if (spell.Level == 0 || (asRitual && spell.Ritual))
        {
            result = asRitual ? $"Cast {name} as a ritual." : $"Cast {name}.";
        }
        else if ((slotLevel ?? spell.Level) <= spell.Level && InvocationCatalog.AtWill(this, spell) is { } invocation)
        {
            result = $"Cast {name} at will ({invocation.Name}).";
        }
        else
        {
            var minimum = Math.Max(spell.Level, slotLevel ?? spell.Level);
            var slot = Spellcasting.Slots.Where(s => s.Level >= minimum && s.Available > 0).MinBy(s => s.Level);
            var pact = Spellcasting.PactSlots;
            // The pact slot wins a tie: it comes back on a short rest.
            var usePact = pact.Level >= minimum && pact.Available > 0 && (slot is null || pact.Level <= slot.Level);
            if (usePact)
            {
                pact.Expended++;
                result = $"Cast {name} using a level {pact.Level} pact slot.";
            }
            else if (slot is null) return $"No spell slot of level {minimum} or higher available for {spell.Name}.";
            else
            {
                slot.Expended++;
                result = $"Cast {name} using a level {slot.Level} slot.";
            }
        }
        if (pool is not null)
        {
            pool.Current -= cost;
            result += $" {pool.Name} {pool.Current}/{pool.Maximum} left.";
        }
        if (spell.Concentration)
        {
            var dropped = Spellcasting.Concentration;
            if (dropped != spell.Name) EndConcentration();
            Spellcasting.Concentration = spell.Name;
            if (dropped.Length > 0 && dropped != spell.Name) result += $" Dropped concentration on {dropped}.";
        }
        if (spell.Modifiers.Count > 0)
        {
            RemoveEffects(spell.Name); // recasting refreshes rather than stacks
            Effects.Add(new Effect
            {
                Name = spell.Name,
                Duration = spell.Duration,
                Expiry = EffectExpiry.LongRest,
                Modifiers = [.. spell.Modifiers.Select(m => new Modifier
                    { Target = m.Target, Kind = m.Kind, Value = m.Value, Ability = m.Ability, MaxAbility = m.MaxAbility })],
            });
            result += $" Effect added: {spell.Name}.";
        }
        return result;
    }

    /// <summary>Stops concentrating and ends the effect the concentrated spell put on the caster. Returns the spell's name.</summary>
    public string EndConcentration()
    {
        var name = Spellcasting.Concentration;
        Spellcasting.Concentration = "";
        if (name.Length > 0) RemoveEffects(name);
        return name;
    }

    private void RemoveEffects(string name)
    {
        foreach (var e in Effects.Where(e => e.Name == name).ToList()) Effects.Remove(e);
    }

    /// <summary>An incapacitating condition (or one that includes it) also ends concentration.</summary>
    public void AddCondition(Condition condition)
    {
        if (!Conditions.Contains(condition)) Conditions.Add(condition);
        if (condition is Condition.Incapacitated or Condition.Paralyzed or Condition.Petrified or Condition.Stunned or Condition.Unconscious)
            EndConcentration();
    }

    public void RemoveCondition(Condition condition) => Conditions.Remove(condition);

    private void FallUnconscious()
    {
        ResetDeathSaves();
        AddCondition(Condition.Unconscious);
    }

    private void Revive()
    {
        ResetDeathSaves();
        RemoveCondition(Condition.Unconscious);
    }
}
