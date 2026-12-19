# Sorcery Points Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Sorcerers get a managed Sorcery Points pool, multi-point spending, Font of Magic conversions with created slots, Metamagic at cast time, and Sorcerous Restoration.

**Architecture:** Pool and conversion rules live in Core (`Rules/SorceryPoints.cs` plus methods on the `Character` aggregate) and are hooked into the existing slot recompute and rest pipeline. Metamagic options are a bundled JSON data file. Presentation extends `PlayViewModel` and `AttackRollViewModel`, which both the WPF and web UIs bind to.

**Tech Stack:** .NET 10, WPF, Blazor WebAssembly, xUnit; no new packages.

**Spec:** `docs/superpowers/specs/2026-12-19-sorcery-points-design.md`

## Global Constraints

- Rules are 2014. Font of Magic slot costs: level 1 → 2, 2 → 3, 3 → 5, 4 → 6, 5 → 7 points. Created slots are levels 1–5 only. Twinned costs the spell's own level, or 1 for a cantrip.
- Metamagic options are bundled as names and costs only (NOTICE.md), in a data file under `src/Hearthsheet.Core/Content/`.
- Class names are matched trimmed and case-insensitively. The managed pool is identified by `Resource.Source == "Sorcerer"`, never by its name, except when adopting an existing row.
- Gameplay changes go through `Character` methods that return the log text; view models never change state directly.
- All new fields are additive with defaults, so `CurrentSchemaVersion` is not bumped.
- Every WPF input needs `AutomationProperties.Name`, and state is never shown by colour alone. Both UIs get every UI change.
- Work on `feature/sorcery-points` and PR into `dev`. Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- A character file saved before this change (no `Source`, `Created` or `Metamagic`) loads with defaults and behaves as before. Pinned in Task 1 (`OldJson_LoadsWithDefaults`).
- A player-made "Sorcery Points" resource is adopted rather than duplicated. So is a pool released by dropping below Sorcerer 2 and then re-raised. Pinned in Task 1.
- A class level edit while created slots are unused must not erase them, and `Expended` stays within `Maximum + Created`. Pinned in Task 3 (`Recompute_KeepsCreatedSlots`).
- Slot → points with the pool nearly full caps the points and says how many were lost; with the pool full, it refuses without spending the slot. Pinned in Task 3.
- Metamagic the character can't afford never casts the spell or spends the slot. Pinned in Task 4 (`CastSpell_RefusesUnaffordableMetamagic_SpendingNothing`).

---

### Task 1: Managed pool

**Files:**
- Modify: `src/Hearthsheet.Core/Domain/CharacterParts.cs`: add `Resource.Source`.
- Create: `src/Hearthsheet.Core/Rules/SorceryPoints.cs`
- Modify: `src/Hearthsheet.Core/Content/SrdCatalog.cs`: in `CharacterFactory.RecomputeSlots`, call `Sync(c)`; in `LevelUp`, call `Sync(c, grantNewPoints: true)` instead of letting `RecomputeSlots` handle it.
- Modify: `src/Hearthsheet.Core/Application/CharacterSession.cs`: call `SorceryPoints.Sync(character)` in the constructor (pool part only). In `OnClassChanged`, call `CharacterFactory.RecomputeSlots` also when `Name` changes.
- Test: `tests/Hearthsheet.Tests/SorceryPointsTests.cs`

**Interfaces:**
- Produces: `Resource.Source` (string, default `""`).
- Produces: `public static class SorceryPoints` with:
  - `const string Source = "Sorcerer"`
  - `int SorcererLevel(Character c)`
  - `Resource? Pool(Character c)`: the first row with `Source == "Sorcerer"`
  - `void Sync(Character c, bool grantNewPoints = false)`
  - `int SlotCost(int slotLevel)`: 2/3/5/6/7 for levels 1–5; throws `ArgumentOutOfRangeException` otherwise

- [ ] **Step 1: Write the failing tests.** Each test checks:
  - `Sorcerer1_HasNoPool`
  - `Sorcerer2_CreatesFullPool`: Name "Sorcery Points", 2/2, LongRest, Source "Sorcerer".
  - `HandEdit_SetsMaximum_AndClampsWithoutGranting`: 5/5, set level 3 → 3/3, back to 5 → 3/5.
  - `LevelUp_GrantsTheNewPoint`: a Sorcerer 4 at 1/4 levels up → 2/5.
  - `Multiclass_CountsOnlySorcererLevels`: " sorcerer " 3 + Wizard 5 → max 3.
  - `DroppingBelow2_ReleasesWithoutDeleting`: the row stays and its Source becomes "".
  - `Raising_AdoptsTheReleasedOrHandMadeRow`: one row only, Current kept, clamped to the new max.
  - `RenamedPool_StaysManaged`
  - `DeletedPool_ReturnsOnNextRecompute`
  - `DuplicateManagedRows_ManagesFirstOnly`
  - `Session_GivesAnExistingSorcererAPool_WithoutTouchingSlots`: set a slot max by hand, open the session, and the slot is unchanged.
  - `OldJson_LoadsWithDefaults`: serialize, strip the new properties from the `JsonObject`, deserialize, and check the defaults.
  - `SlotCost_Table`
- [ ] **Step 2:** Run `dotnet test Hearthsheet.slnx --filter "FullyQualifiedName~SorceryPointsTests"`. Expected: it fails to compile (`SorceryPoints` is missing).
- [ ] **Step 3:** Implement. `Sync`: level < 2 clears `Source` on every managed row. Otherwise it takes the first managed row, else adopts an unmanaged row named "Sorcery Points", else adds one. It then sets `Maximum`, adds the increase to `Current` only when `grantNewPoints`, and clamps `Current`.
- [ ] **Step 4:** Run the same filter, then the full `dotnet test Hearthsheet.slnx`. Expected: all pass.
- [ ] **Step 5:** Commit: "Sorcery Points: a managed pool that follows Sorcerer level".

### Task 2: Spend several at once

**Files:**
- Modify: `src/Hearthsheet.Core/Domain/Character.Play.cs`
- Modify: `src/Hearthsheet.Presentation/PlayViewModel.cs`
- Test: `tests/Hearthsheet.Tests/GameplayTests.cs` and `CharacterViewModelTests.cs`

**Interfaces:**
- Produces: `public string Character.SpendResource(Resource r, int amount)`
  - `"Used 3 Sorcery Points (4/7 left)."`
  - `"Sorcery Points has only 2 left."` on refusal
  - `"Nothing spent."` for amount ≤ 0
- Produces: `PlayViewModel.SpendResource`, an `ICommand` taking `(Resource, int)`. Use a small record `ResourceSpend(Resource Resource, int Amount)` as the parameter so both UIs can bind it.

- [ ] **Step 1: Write the failing tests.**
  - `SpendResource_SpendsAndLogsOnce`
  - `SpendResource_RefusesMoreThanLeft_SpendingNothing`
  - `PlaySpendResource_RecordsOneLine`
- [ ] **Step 2:** Run the tests. Expected: they fail to compile.
- [ ] **Step 3:** Implement on top of the existing `UseResource(Resource, int)`.
- [ ] **Step 4:** Run the full suite. Expected: all pass.
- [ ] **Step 5:** Commit: "Resources: spend several in one action".

### Task 3: Created slots, Font of Magic, Sorcerous Restoration

**Files:**
- Modify: `src/Hearthsheet.Core/Domain/CharacterParts.cs`: `SpellSlotLevel.Created`. `Expended` clamps to `0..Maximum+Created`, and `Available = Max(0, Maximum + Created − Expended)`. Setting `Maximum` or `Created` raises `Available`.
- Modify: `src/Hearthsheet.Core/Content/SrdCatalog.cs`: `RecomputeSlots` clamps `Expended` to `Maximum + Created`.
- Modify: `src/Hearthsheet.Core/Rules/Resting.cs`:
  - `SpellSlotRecovery` sets `Created = 0` on a long rest. The report says "Created slots faded: N." when N > 0.
  - Add `SorcerousRestoration : IRestStep`, registered after `ResourceRecovery` in `CreateDefault`.
- Modify: `src/Hearthsheet.Core/Domain/Character.Play.cs`
- Test: `tests/Hearthsheet.Tests/SorceryPointsTests.cs` and `RestTests.cs`

**Interfaces:**
- Produces: `SpellSlotLevel.Created` (int, 0–20).
- Produces: `public string Character.ConvertSlotToPoints(int slotLevel, bool pact = false)`
  - `"Converted a level 3 slot into 3 sorcery points (7/7)."`, plus `" (1 point lost to the cap)"` when capped
  - Refusals: no pool, pool full, no slot of that level
- Produces: `public string Character.CreateSpellSlot(int slotLevel)`
  - `"Created a level 3 slot for 5 sorcery points (2/7 left)."`
  - Refusals: no pool, level outside 1–5, too few points
- Produces: `SorcerousRestoration`. At Sorcerer level ≥ 20 a short rest gains up to 4 points: "Sorcerous Restoration: Sorcery Points 3 → 7/20."

- [ ] **Step 1: Write the failing tests.**
  - `CreatedSlot_AddsAvailable_AndCastingSpendsIt`
  - `LongRest_ClearsCreatedSlots_ShortRestKeepsThem`
  - `Recompute_KeepsCreatedSlots`
  - `SlotToPoints_ExpendsSlot_AndCapsWithNote`
  - `SlotToPoints_RefusesWhenFull_SpendingNoSlot`
  - `SlotToPoints_AcceptsPactSlots`
  - `PointsToSlot_CostsTable_AndRefusesLevel6`
  - `PointsToSlot_RefusesWhenShort_SpendingNothing`
  - `Restoration_OnlyAt20_OnlyShortRest`
- [ ] **Step 2:** Run the tests. Expected: they fail to compile.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the full suite. Expected: all pass, including the existing slot, rest and gameplay tests.
- [ ] **Step 5:** Commit: "Font of Magic: convert slots and points; created slots fade on a long rest; Sorcerous Restoration".

### Task 4: Metamagic data and casting

**Files:**
- Create: `src/Hearthsheet.Core/Content/metamagic.json`: 10 entries `{ "name", "cost" }`, with Twinned as `"cost": 0, "costsSpellLevel": true`. Embed it with a `LogicalName`, like spells.json.
- Create: `src/Hearthsheet.Core/Content/MetamagicCatalog.cs`, with a source-generated JSON context like `SpellCatalogJsonContext`.
- Modify: `src/Hearthsheet.Core/Domain/CharacterParts.cs`: add `Spellcasting.Metamagic` (`ObservableCollection<string>`).
- Modify: `src/Hearthsheet.Core/Domain/Character.Play.cs`: `CastSpell` gains a metamagic parameter.
- Test: `tests/Hearthsheet.Tests/MetamagicTests.cs`

**Interfaces:**
- Produces: `public sealed record MetamagicOption { string Name; int Cost; bool CostsSpellLevel }`, using init properties like `CatalogSpell`.
- Produces: `public static class MetamagicCatalog` with:
  - `IReadOnlyList<MetamagicOption> All`
  - `MetamagicOption? Find(string name)`: trimmed, case-insensitive
  - `int CostFor(MetamagicOption o, Spell s)`: Twinned → `Math.Max(1, s.Level)`
  - `bool IsValidCombination(IReadOnlyCollection<string> names)`: at most one option that isn't Empowered
- Produces: `CastSpell(Spell spell, int? slotLevel = null, bool asRitual = false, IReadOnlyList<string>? metamagic = null)`. With options chosen, the method:
  1. validates the combination and checks the pool can pay, before touching any slot;
  2. on failure returns the refusal and spends nothing;
  3. otherwise spends the slot as today, then the points.

  The returned text starts `"Cast Haste (Twinned, 3 sorcery points) using a level 3 slot."` and ends with `" Sorcery Points 2/7 left."`.

- [ ] **Step 1: Write the failing tests.**
  - `Catalog_HasTenOptions_NoUaNoText`
  - `Twinned_CostsSpellLevel_NotCastLevel`: an upcast Haste costs 3, Fire Bolt costs 1.
  - `Combination_AllowsEmpoweredPlusOne_Only`
  - `CastSpell_WithMetamagic_SpendsSlotAndPoints_AndNamesThem`
  - `CastSpell_RefusesUnaffordableMetamagic_SpendingNothing`
  - `CastSpell_WithoutMetamagic_Unchanged`: the existing gameplay tests still pass.
- [ ] **Step 2:** Run the tests. Expected: they fail to compile.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the full suite. Expected: all pass.
- [ ] **Step 5:** Commit: "Metamagic: bundled options and costs, spent and named when casting".

### Task 5: Presentation

**Files:**
- Modify: `src/Hearthsheet.Presentation/AttackRollViewModel.cs`
- Modify: `src/Hearthsheet.Presentation/PlayViewModel.cs`
- Modify: `src/Hearthsheet.Presentation/Rows.cs`: `SpellLevelRow.Pips` includes created pips; `SlotPip` gains `IsCreated`.
- Modify: `src/Hearthsheet.Presentation/CharacterViewModel.cs`
- Test: `AttackRollViewModelTests.cs`, `CharacterViewModelTests.cs`, `PlayViewModel` tests (wherever Play is tested today)

**Interfaces:**
- Produces on `AttackRollViewModel`:
  - `IReadOnlyList<MetamagicChoice> Metamagic`, where `MetamagicChoice : Observable` has `Name`, `Cost` and `IsSelected`. Selecting a second non-Empowered option unselects the first.
  - `int MetamagicCost`
  - `int PointsLeft`
  - `bool CanAffordMetamagic`
  - `string MetamagicText`: "3 sorcery points (5 left)" / "Not enough sorcery points: 3 needed, 2 left"
  - `IReadOnlyList<string> SelectedMetamagic`
  - `ForSpell` fills `Metamagic` from the character's known options when it has a pool with points and the cast isn't a ritual.
- Produces on `PlayViewModel`:
  - `DoCastSpell` opens the dialog for any non-ritual spell when Metamagic is offered, including spells with no roll; such spells use the same view model with no boxes.
  - Done passes `vm.SelectedMetamagic` to `CastSpell` and is refused while `!vm.CanAffordMetamagic`.
  - `Resource? SorceryPool`
  - `IReadOnlyList<int> SlotLevelsToConvert`: levels with an available regular or pact slot
  - `ICommand ConvertSlotToPoints`: parameter `int` level, plus a pact variant or a tagged parameter (builder's call)
  - `ICommand CreateSpellSlot`: parameter `int` level
- Produces on `CharacterViewModel`:
  - `IReadOnlyList<MetamagicToggle> MetamagicOptions`, where a toggle's `IsKnown` adds or removes the name in `Spellcasting.Metamagic`
  - `bool HasSorceryPool`

- [ ] **Step 1: Write the failing tests.**
  - `Metamagic_OfferedOnlyWithPoolPointsAndNotRitual`
  - `Metamagic_SecondOptionReplacesFirst_EmpoweredCombines`
  - `Metamagic_CostAndAffordability`
  - `CastWithMetamagic_FromPlay_LogsTheNames`
  - `RolllessSpell_OpensDialog_WhenMetamagicOffered`
  - `PlayFontOfMagic_CommandsLog`
  - `Pips_ShowCreatedSlots`
  - `MetamagicToggles_EditTheKnownList`
- [ ] **Step 2:** Run the tests. Expected: they fail to compile.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the full suite. Expected: all pass.
- [ ] **Step 5:** Commit: "Presentation: Metamagic in the cast dialog, Font of Magic and multi-spend in Play".

### Task 6: WPF and web UI, docs

**Files:**
- Modify: WPF `PlayView.xaml`, `AttackRollDialog.xaml`, `DetailsView.xaml`, and `SheetView.xaml` if its pips need it.
- Modify: web `PlayView.razor`, `AttackRollDialog.razor`, `DetailsView.razor`, `SheetView.razor` and `app.css`.
- Modify: `docs/user/tutorial.md`: a short "Sorcery Points and Metamagic" bullet.
- Modify: `NOTICE.md` and `docs/user/legal.md`: one line saying the Metamagic option names and costs are bundled as mechanical facts.

What to build:
- **Play, Resources card:**
  - A spend-several control for resources with `Maximum > 1`, bound to `SpendResource`. Its WPF and web labels are "Spend N" or similar, named for screen readers.
  - Beside `SorceryPool`, "Slot → points" (a level picker of `SlotLevelsToConvert`) and "Points → slot" (levels 1–5, each showing its cost).
- **Play, slot pips:** created slots appear as extra pips with a text marker (title and aria-label "created slot"), not colour alone.
- **Cast dialog:** a Metamagic section (checkboxes with costs, `MetamagicText`). Done is disabled with the reason shown when the character can't afford it. For roll-less spells, the dice and totals rows are hidden.
- **Details → Spells:** Metamagic checkboxes, shown only when `HasSorceryPool`, with the hint "Usually 2 at Sorcerer 3, 3 at 10, 4 at 17."
- **Sheet:** the slot pips count created slots in their accessible text.

- [ ] **Step 1:** Build both UIs: `dotnet build Hearthsheet.slnx` with no errors and no new warnings.
- [ ] **Step 2:** Run the full suite (`HelpDocsTests` included). Expected: all pass.
- [ ] **Step 3:** Hands-on check in the web preview (`web-debug`; the user signs in if needed). Use a throwaway Sorcerer 5:
  1. The pool shows 5/5.
  2. Spend 2.
  3. Points → slot at level 1.
  4. A created pip appears.
  5. Slot → points works.
  6. Tick Twinned in Details.
  7. Cast Haste with Twinned: the log names it.
  8. A long rest clears the created slot.

  Delete the character afterwards. The WPF app is not run by hand, because it syncs real data.
- [ ] **Step 4:** Commit: "Sorcery Points and Metamagic in Play, Details, the sheet and the cast dialog".
- [ ] **Step 5:** Push and open a PR into `dev`.
