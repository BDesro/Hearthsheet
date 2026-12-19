# Sorcery Points: design

## Intent

A Sorcerer player should not have to build and babysit a "Sorcery Points" counter. At the table they spend points on
Metamagic most turns, convert between points and spell slots when they run low, and level up every few sessions.
Today that means one click per point, hand-editing slots for Font of Magic (and remembering to remove created slots
after a long rest), a log that says "Used Sorcery Points (5/7 left)" instead of what the points bought, and raising the
pool's maximum by hand on each level. The goal is to make each of those a single action, the way the spell catalog
removed spell setup.

The table plays **2014 rules** (multiclass slots and concentration follow 2014; keep it so).

## Goals

1. **Managed pool.** A Sorcerer of level 2 or higher has a "Sorcery Points" resource whose maximum is their Sorcerer
   level, created and kept in step by the app.
2. **Spend several at once.** Using any resource can spend more than 1 in one action, logged once.
3. **Font of Magic.** One action turns a spell slot into points; one turns points into a slot. Created slots vanish on a
   long rest.
4. **Metamagic at cast time.** The character's known Metamagic options appear when casting; ticking them spends the
   points and the log names them.
5. **Sorcerous Restoration.** At Sorcerer 20, a short rest regains 4 points (up to the maximum).

## Non-goals

- Managed pools for other classes (Ki, Rage, Channel Divinity…). The mechanism should allow them later; none are added now.
- Automating what a Metamagic option does (Empowered rerolls, Twinned's second target, Heightened's disadvantage).
  The app spends the points and records the choice; the player applies the effect.
- Action-economy or once-per-turn enforcement (bonus actions, one Font of Magic conversion per turn).
- 2024 rules (different Font of Magic table and Metamagic list).

## Anti-goals

- **No rules or description text** (NOTICE.md). Metamagic options are bundled as names and point costs only.
- **Never silently destroy the player's data.** A managed pool the app stops managing becomes an ordinary resource; it is
  not deleted.
- **Never store a derived value as authoritative.** Like spell slot maximums today, the pool's maximum is written by the
  recompute and overwritten by it; current points are the player's state.

## Constraints

- Gameplay lives on the `Character` aggregate (`Character.Play.cs`); view models call domain methods.
- Persistence is reflection-serialized JSON; the new fields need no migration, and older files load with them at their
  defaults. The schema goes to version 5 anyway so older apps refuse these characters instead of dropping the new fields
  on save (decided at review).
- Every WPF input has `AutomationProperties.Name`; state is never shown by colour alone. Both WPF and web UIs share the
  Presentation view models; both get every UI change here.
- Dependencies: none new.

## Approaches considered

- **A. Managed resource (chosen by the user).** Sorcery Points stays an ordinary `Resource` row; the app creates it and
  sets its maximum during the same recompute that already keeps spell slots in step. Spending several at once is added
  to resources generally. Pros: one familiar place in Play, Details and the sheet; the same pattern fits Ki and Rage later.
  Cost: the app must recognise "its" row, so renames and deletes need a rule (below).
- **B. Dedicated field** on `Spellcasting`, like `PactSlots`, with a derived maximum. Pros: conversions sit beside the
  slots. Cons: one-off; Ki and Rage would each need their own; two different pool UIs.

## Design

### 1. Managed pool

- `Resource` gains `Source` (string, default ""). A non-empty `Source` marks a pool the app manages; for this feature it
  is `"Sorcerer"`.
- The class lookup is trimmed and case-insensitive (same as elsewhere): the Sorcerer level is the sum of levels of class
  entries named "Sorcerer".
- **Recompute** runs wherever spell slots are recomputed today: `CharacterFactory.RecomputeSlots` (internal, in
  `SrdCatalog.cs`), called from class defaults, `LevelUp`, and `CharacterSession` when a class entry is added or removed or its
  `Level`/`Caster` changes. Add class `Name` changes to the triggers, since a renamed entry can start or stop being a
  Sorcerer.
- **Existing characters** *(builder-check call)*: when a `CharacterSession` opens a character, run the **pool part only**
  (not the slot recompute, which would rewrite slot maximums on load). So an existing Sorcerer 5 gets the pool the first
  time it is opened, with Current = Maximum.
  - Sorcerer level ≥ 2 and no resource with `Source == "Sorcerer"`: if an unmanaged resource is named "Sorcery Points"
    (trimmed, case-insensitive; e.g. one the player made by hand, or a pool released earlier), adopt it by setting its
    `Source`, keeping its Current. Otherwise add one — Name "Sorcery Points", Maximum = Current = Sorcerer level,
    Recovery LongRest. *(Planning call: never create a second pool beside the player's own.)*
  - Sorcerer level ≥ 2 and the row exists: set Maximum = Sorcerer level; clamp Current to it.
  - *(builder-check call)* Only `LevelUp` adds the new points to Current (the difference in maximum), matching a level-up
    granting a new slot. A hand edit of the level only sets the maximum and clamps; it can't tell a level-up from a typo
    (typing 1 → 20 must not grant 19 points), and the next long rest fills the pool anyway.
  - *(builder-check call)* More than one row with `Source == "Sorcerer"` (e.g. created on two devices before a sync):
    manage the first, leave the others alone as they are.
  - Sorcerer level < 2 and the row exists: clear its `Source` (it becomes a plain resource the player can delete).
- The player may rename the row or edit its notes; it stays managed (identified by `Source`, not name). A maximum typed by
  hand is overwritten at the next recompute, the same as spell slot maximums.
- If the player deletes the row, it comes back at the next recompute (next level up or class change). Ruling: this is the
  same behaviour as deleting a recomputed slot count, and a Sorcerer always has the pool.

### 2. Spending several at once (all resources)

- `Character.UseResource(Resource, int amount = 1)` already exists (returns bool, doesn't log; the log text is built in
  `PlayViewModel.DoUseResource`). Spending N uses it: refused if `Current < amount` with a log line ("Sorcery Points has
  only 2 left."), otherwise one log line: "Used 3 Sorcery Points (4/7 left)."
- The existing one-click Use stays as is (amount 1), including the roll dialog for resources with a Roll.
- Play adds a way to spend more than one on resources whose Maximum is above 1. **Left to the builder:** the exact control
  (a small amount box beside Use, or a "Use…" that asks for the amount), as long as it is one action, keyboard-usable and
  named for screen readers, and hover-only rules don't apply (Play is not the printed sheet).

### 3. Font of Magic (2014 rules)

Both actions are on the `Character` and appear in Play beside the managed pool, only when the character has one (and is
therefore Sorcerer 2+).

- **Slot → points.** Pick an available slot level (1–9, regular slots; Pact slots also count, since 2014 Font of Magic
  allows any spell slot). Expend one slot of that level and gain that many points, capped at the pool's maximum. Refused
  if the pool is already full. Log: "Converted a level 3 slot into 3 sorcery points (7/7)." If the cap wastes points, say
  so: "(1 point lost to the cap)".
- **Points → slot.** Pick a slot level 1–5. Cost: level 1 → 2 points, 2 → 3, 3 → 5, 4 → 6, 5 → 7. Refused if the pool
  has too few points. Spend the points and add one **created slot** of that level. Log: "Created a level 3 slot for 5
  sorcery points (2/7 left)."
- **Created slots.** `SpellSlotLevel` gains `Created` (int, 0–20, default 0). `Available = Maximum + Created − Expended`
  (never below 0); `Expended` may go up to `Maximum + Created` (today's setter clamps it to 0–20 on its own, and
  `Available` ignores anything but `Maximum`: both change, and `Available` must be raised when `Created` changes). The Play
  slot display and the Sheet's slot pips both need checking for counts above the maximum.
- *(builder-check call)* A created slot is a regular spell slot (2014), so Points → slot always adds to the regular slot
  levels, also for a Sorcerer/Warlock multiclass. Slot → points accepts regular and pact slots. A Sorcerer 2+ always has
  regular slots (Sorcerer is a full caster), so there is no "no slot row" case. Casting spends from the level as today, with no
  preference between created and regular slots (they are indistinguishable once made). The slot recompute clamps
  `Expended` to `Maximum + Created`.
- A **long rest** sets every `Created` to 0 (in the existing `SpellSlotRecovery` step, before/alongside clearing
  `Expended`). Short rests leave them.
- Display: wherever slots show "available / maximum", created slots show as extra, e.g. "3 / 2 (+1 created)", so the
  number above the maximum is explained in text, not colour.

### 4. Metamagic

- **Bundled list** (names and costs only, a data file in `Core/Content` like spells.json, with a NOTICE.md line):
  Careful 1, Distant 1, Empowered 1, Extended 1, Heightened 3, Quickened 2, Subtle 1, Twinned (spell level; 1 for a
  cantrip), and Tasha's Seeking 2, Transmuted 1.
- **Known options.** `Spellcasting` gains `Metamagic`, a list of option names the character knows. Edited in Details →
  Spells as checkboxes from the built-in list, shown only when the character has a managed Sorcery Points pool. No count
  limit is enforced (the app doesn't know feats like Metamagic Adept); a hint states the usual 2 / 3 / 4 at Sorcerer 3 / 10 /
  17.
- **At cast time.** There is no general cast dialog today: `PlayViewModel.DoCastSpell` opens the roll dialog
  (`AttackRollViewModel` via `IDialogs.AttackRollAsync`) only for spells with an attack or damage, and casts the rest
  directly. When the character knows at least one option and the pool has points, casting **any** spell (rituals
  excepted: Metamagic doesn't apply to ritual casting in practice, and the ritual path stays as is) opens a dialog that
  shows the known options as checkboxes with their cost and the total, e.g. "3 sorcery points". **Left to the builder:**
  whether that is the roll dialog extended with a Metamagic section (still showing slot level, and rolls when the spell
  has them) or a sibling dialog for roll-less spells; either way one view model owns the Metamagic state.
  - **Twinned costs the spell's own level** (1 for a cantrip), not the level it is cast at (2014 PHB). An upcast Haste
    still costs 3. *(Corrected after the builder check.)*
  - 2014 rule: one option per casting, except Empowered, which can be added to another. The dialog enforces this
    (ticking a second non-Empowered option unticks the first).
  - Done is unavailable, with a visible reason, when the total exceeds the pool's current points.
  - Done spends the slot (as today) and the points in one action. `Character.CastSpell` builds the cast log text today, so
    it gains the chosen options (a parameter) and spends the points itself, keeping the gameplay on the aggregate. The
    log line names them:
    "Haste (Twinned, 3 sorcery points): cast at level 3 (2/7 left)." (exact wording left to the builder, but the option
    names and the points spent must be in it).
  - Cancel spends nothing.
- A spell cast with no options ticked behaves exactly as today.

### 5. Sorcerous Restoration

- A new rest step: on a short rest, a character with Sorcerer level ≥ 20 regains 4 sorcery points (capped). Long rests
  already refill the pool through `ResourceRecovery`.

## Testing expectations

Core rules get unit tests (pool creation/update/release, spend-N, both conversions and their refusals, created slots
across casting and rests, Metamagic cost and the one-option rule, restoration). Presentation tests cover the cast
dialog's Metamagic state and the Play actions' logging. A hands-on check in the web preview (the user signs in) covers
the Play controls and the cast dialog.

## Left to the builder

- Exact controls and layout for spend-N, the two Font of Magic actions and the Metamagic section of the cast dialog, in
  both WPF and web, following the existing dialog and Play card patterns.
- Where the Details Metamagic checkboxes sit within the Spells section.
- Log wording beyond what is fixed above.
- Whether the character sheet (print) shows anything new; nothing new is required there.
