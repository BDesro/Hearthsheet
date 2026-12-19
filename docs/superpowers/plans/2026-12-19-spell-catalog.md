# Built-in Spell Catalog Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Bundle about 500 published non-UA spells (with SRD and curated mechanics) and add a class-filtered picker in both apps that copies a chosen spell onto the character.

**Architecture:** An embedded `spells.json` in Core is read by `SpellCatalog`, which handles loading, class access and `ToSpell`. Presentation's `SpellPickerViewModel` does filtering and adding. Each UI shows it in a dialog reached through a new `IDialogs.SpellPickerAsync`. The data is generated once by a scratchpad script and only the JSON is committed.

**Tech Stack:** .NET 10, System.Text.Json, WPF, Blazor WebAssembly, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-19-spell-catalog-design.md`

## Global Constraints

- Names and mechanical facts only: no description, "At higher levels" or material-component text (NOTICE.md).
- No UA spells (wikidot names ending "(UA)").
- Core stays free of WPF, SQLite and network references. No new packages.
- Every input needs `AutomationProperties.Name` (WPF) or an accessible label (web). State is never shown by colour alone.
- No save-format change: added spells are plain `Spell` objects.
- `.ps1`/`.cmd` stay CRLF. Work on `feature/spell-catalog` and open the PR into `dev`.

## Review Focus

- A character with no casting class (Fighter without a subclass): "My classes only" shows nothing useful. Expect the toggle to be off and disabled, with a note. Tested in Task 2.
- Class names typed in a different case or with spaces ("wizard ", "Eldritch knight"): expect case-insensitive, trimmed matching. Tested in Task 1.
- Adding a spell already on the character (same name, any case): expect it to be marked and refused rather than duplicated. Tested in Task 2.
- A multiclass Cleric/Wizard adding a spell both lists have: `Spell.Class` stays blank (ambiguous), not the first match. Tested in Task 1.
- Search with leading or trailing spaces, or a partial word ("fire"): expect a trimmed, case-insensitive substring match. Tested in Task 2.

---

### Task 0: Build `spells.json` (data, done by Claude, needs the approved downloads)

**Files:**
- Create: `src/Hearthsheet.Core/Content/spells.json`
- Scratch only (not committed): the generator script and downloaded pages, in the session scratchpad.

- [ ] **Step 1:** Download wikidot `/spells` and the nine class list pages (artificer, bard, cleric, druid, paladin, ranger, sorcerer, warlock, wizard), plus `5e-SRD-Spells.json` from 5e-bits/5e-database (2014 data), into a fresh scratchpad folder.
- [ ] **Step 2:** Write a script that parses the level tables into the entries the spec defines, drops "(UA)", adds `classes` from the class pages, derives concentration and ritual from the duration and casting-time cells, and reduces components to the letters "V, S, M".
- [ ] **Step 3:** Merge SRD mechanics using the spec's mapping and its generic-name table. Set `upcastDamage` only when every step between consecutive slot levels adds the same dice. Print the names whose SRD entry has damage but no uniform step, for a manual look.
- [ ] **Step 4:** Read the curated spells' wikidot pages (the spec's list of about 40) and add their mechanics by hand, one entry at a time.
- [ ] **Step 5:** Check the output:
  - roughly 480–540 entries
  - 0 names containing "(UA)"
  - every entry has a level from 0 to 9 and one of the eight schools
  - Fireball = `8d6 fire`, upcast `1d6`, save Dexterity
  - Cure Wounds = `1d8`, upcast `1d8`, healing, + ability modifier
  - Fire Bolt = `1d10 fire`, spell attack
- [ ] **Step 6:** Commit `spells.json`, with the counts in the commit message.

### Task 1: `SpellCatalog` in Core

**Files:**
- Create: `src/Hearthsheet.Core/Content/SpellCatalog.cs`
- Modify: `src/Hearthsheet.Core/Hearthsheet.Core.csproj` (add `<EmbeddedResource Include="Content\spells.json" />`)
- Test: `tests/Hearthsheet.Tests/SpellCatalogTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record CatalogSpell(string Name, int Level, string School, string CastingTime, string Range, string Components, string Duration, bool Concentration, bool Ritual, string[] Classes, string Damage, string UpcastDamage, bool SpellAttack, Ability? Save, bool Healing, bool AddAbilityModifier)`
  - `public static class SpellCatalog`:
    - `IReadOnlyList<CatalogSpell> All` (lazy, loaded once)
    - `IReadOnlySet<string> SpellListsFor(Character c)`: case-insensitive class names. Fighter + subclass "Eldritch Knight" or Rogue + "Arcane Trickster" give "Wizard".
    - `bool CanCast(Character c, CatalogSpell s)`
    - `Spell ToSpell(Character c, CatalogSpell s)`: Prepared = true. `Class` is set only when exactly one of the character's class entries has the spell and the character has more than one casting class; otherwise it is "".

- [ ] **Step 1: Write the failing tests**
  - `Catalog_Loads_NoUa_AndEveryEntryHasLevelAndSchool`: `All.Count > 400`, no name contains "(UA)", every `School` is in `["Abjuration","Conjuration","Divination","Enchantment","Evocation","Illusion","Necromancy","Transmutation"]`.
  - `Fireball_HasSrdMechanics`: Damage "8d6 fire", UpcastDamage "1d6", Save Dexterity, Classes contains "Wizard" and "Sorcerer".
  - `SpellLists_MapThirdCastersToWizard`: a Fighter with Subclass " eldritch knight " gives {"Wizard"}, and a plain Fighter gives an empty set.
  - `CanCast_IsCaseInsensitive`: a class named "wizard" can cast Fireball, and a Cleric can't.
  - `ToSpell_CopiesMechanics_AndSetsClassOnlyWhenUnambiguous`: Cleric/Wizard multiclass + Fireball → Class "Wizard"; Cleric/Wizard + the first catalog spell whose Classes has both "Cleric" and "Wizard" → Class "".
- [ ] **Step 2:** Run `dotnet test Hearthsheet.slnx --filter "FullyQualifiedName~SpellCatalogTests"`. Expected: build fails (no `SpellCatalog`).
- [ ] **Step 3:** Implement `SpellCatalog`. Read the embedded resource with `Assembly.GetManifestResourceStream` and deserialize with `JsonSerializer` (camelCase and string enums).
- [ ] **Step 4:** Run the same filter. Expected: all pass.
- [ ] **Step 5:** Commit.

### Task 2: `SpellPickerViewModel` in Presentation

**Files:**
- Create: `src/Hearthsheet.Presentation/SpellPickerViewModel.cs`
- Test: `tests/Hearthsheet.Tests/SpellPickerViewModelTests.cs`

**Interfaces:**
- Consumes: `SpellCatalog`, `CatalogSpell` (Task 1).
- Produces: `public sealed class SpellPickerViewModel(Character c) : Observable`, with:
  - `bool HasSpellLists`
  - `bool MyClassesOnly` (defaults to `HasSpellLists`; setting it true while `!HasSpellLists` is ignored)
  - `int? Level` (null is all)
  - `string? School` (null is all)
  - `string Search`
  - `IReadOnlyList<SpellPickerRow> Rows`
  - `ICommand Add` (parameter `SpellPickerRow`; can execute when `!row.AlreadyAdded`)
  - `string? LastAdded`
- `public sealed class SpellPickerRow(CatalogSpell spell) : Observable` with `Spell`, `LevelText` ("Cantrip" or "1st"…"9th"), `Tags` ("C", "R", "C R" or ""), `ClassesText`, and `bool AlreadyAdded`. `AlreadyAdded` is true when the character has a spell with the same name, case-insensitive.

- [ ] **Step 1: Write the failing tests**
  - `Defaults_ToMyClasses`: a Wizard sees Fireball and doesn't see Cure Wounds.
  - `NoCaster_ShowsAll_AndToggleStaysOff`: a plain Fighter has `HasSpellLists` false; setting `MyClassesOnly = true` leaves it false; Rows contains Cure Wounds.
  - `Filters_LevelSchoolAndTrimmedSearch`: Level 3, School "Evocation", Search "  FIRE " → Rows includes Fireball, and every row is level 3 Evocation.
  - `Add_CopiesSpell_ThenMarksRowAdded`: Add(Fireball row) → the character has one Fireball, the row is `AlreadyAdded`, `Add.CanExecute(row)` is false, and `LastAdded` is "Added Fireball.".
  - `ExistingSpell_IsMarked`: a character that already has "fireball" → that row is `AlreadyAdded`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SpellPickerViewModelTests"`. Expected: build fails.
- [ ] **Step 3:** Implement. `Rows` is recomputed and raised whenever a filter changes. The sort is level, then name.
- [ ] **Step 4:** Run. Expected: pass.
- [ ] **Step 5:** Commit.

### Task 3: Dialog contract and entry points

**Files:**
- Modify: `src/Hearthsheet.Presentation/IDialogs.cs` (add `/// <returns>True to open the custom quick-add instead.</returns> Task<bool> SpellPickerAsync(SpellPickerViewModel vm);`)
- Modify: `src/Hearthsheet.Presentation/CharacterViewModel.cs`. Add `ICommand AddSpellFromList`, which opens the picker and ignores its result.
- Modify: `src/Hearthsheet.Presentation/PlayViewModel.cs`. `QuickAddSpell` opens the picker. Each spell added is logged ("Added spell: X."). When the picker returns true, run today's quick-add flow. Move the current lambda into a private `QuickAddCustomSpell()`.
- Modify: `src/Hearthsheet.Web/WebDialogs.cs` (add `DialogKind.SpellPicker`; `SpellPickerAsync` → `Ask(DialogKind.SpellPicker, "Add spell", "", vm) is true`)
- Modify: `src/Hearthsheet.App/Dialogs.cs` (stub that returns `Task.FromResult(false)` until Task 4)
- Modify: every test fake implementing `IDialogs` (grep `: IDialogs` in tests)
- Test: `tests/Hearthsheet.Tests/WebDialogsTests.cs` and the existing Play tests' fake

- [ ] **Step 1: Write the failing tests**
  - `QuickAddSpell_OpensPicker_AndLogsAdds`: the fake dialog adds Fireball through `vm.Add` and returns false → the activity log contains "Added spell: Fireball.", and QuickAddAsync was not called.
  - `QuickAddSpell_CustomFallsBackToQuickAdd`: the fake returns true → QuickAddAsync is called once.
  - In `WebDialogsTests`: `SpellPickerAsync` queues a `DialogKind.SpellPicker` request whose `Data` is the vm.
- [ ] **Step 2:** Run the tests. Expected: they fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the full `dotnet test Hearthsheet.slnx`. Expected: all pass.
- [ ] **Step 5:** Commit.

### Task 4: WPF and Web dialogs, and buttons

**Files:**
- Create: `src/Hearthsheet.App/Views/SpellPickerDialog.xaml` (+ `.xaml.cs`)
- Create: `src/Hearthsheet.Web/Components/SpellPickerDialog.razor`
- Modify: `src/Hearthsheet.App/Dialogs.cs` (replace the stub)
- Modify: `src/Hearthsheet.Web/Components/Modal.razor` (render the `SpellPicker` kind)
- Modify: `src/Hearthsheet.App/Views/DetailsView.xaml` and `src/Hearthsheet.Web/Components/DetailsView.razor` ("+ From list" next to "+ Add spell", bound to `AddSpellFromList`)
- Modify: `docs/user/` help page for spells, if one covers adding spells (grep "Add spell")

- [ ] **Step 1:** Build the dialog in both apps:
  - **Filters:** "My classes only" checkbox (disabled with the hint "No spell list for this character's classes" when `!HasSpellLists`), Level select (All, Cantrip, 1–9), School select (All plus the eight), Search box.
  - **List:** one row per spell, showing name, LevelText, School, Tags, ClassesText, and an "Add" button. When the spell is already on the character the button reads "Added" and is disabled.
  - **Bottom:** "Custom spell…" (closes and returns true) and "Close" (returns false). `LastAdded` appears as a status line.
- [ ] **Step 2:** Run `dotnet build Hearthsheet.slnx`. Expected: success with no new warnings.
- [ ] **Step 3:** Check it by hand in the web preview on Hearthsheet-Test (Beau signs in):
  - a Wizard sees Fireball and not Cure Wounds
  - adding Fireball fills Details with 8d6 fire / 1d6 / Dexterity
  - "Custom spell…" opens the old dialog
- [ ] **Step 4:** Commit.

### Task 5: Legal text and release notes prep

**Files:**
- Modify: `NOTICE.md` and `docs/user/legal.md`. Spell names and mechanical facts are from the published books and checked against the D&D 5e wikidot. SRD-derived spell mechanics fall under the existing SRD 5.1 credit. Rephrase the "contain none of its content" sentence to "contains no text from it; spell facts were cross-checked against it".
- Test: `tests/Hearthsheet.Tests/HelpDocsTests.cs` must still pass.

- [ ] **Step 1:** Edit both files.
- [ ] **Step 2:** Run `dotnet test Hearthsheet.slnx`. Expected: all pass.
- [ ] **Step 3:** Commit, push and open a PR into `dev`.
