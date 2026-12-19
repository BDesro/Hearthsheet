# Built-in spell catalog — design

## Why

Every spell is typed in by hand today, and since 1.10.6 a spell can also carry damage, an attack or save, healing and upcast dice. That's a lot of setup for each new spell. A built-in list of published spells, filtered to what the character's classes can cast, turns adding a spell into a pick from a list.

## Goals

- Bundle every non-UA spell listed on the D&D 5e wikidot (about 500): name, level, school, casting time, range, components (V/S/M letters only), duration, concentration, ritual, and the classes whose list includes it.
- Mechanics (damage dice and type, spell attack, save ability, healing, + ability modifier, upcast dice) for:
  - every SRD 5.1 spell, taken from the SRD (CC-BY 4.0, already credited in NOTICE.md);
  - about 40 popular non-SRD spells, filled in by hand and each checked against its own wikidot page.
- A spell picker in both apps. By default it shows only spells the character's classes can cast; a toggle shows all. It filters by level and school and has a name search. Adding a spell copies it onto the character with everything filled in, and it stays fully editable.

## Non-goals

- No description or "At higher levels" text: they stay empty for the player, as NOTICE.md requires.
- No material-component wording, only the letter M.
- No modifiers on catalog spells (for example Mage Armor's AC). These can be added later if wanted.
- No subclass bonus lists (domain, oath, patron spells). Those spells are reachable through "show all".
- Catalog spells aren't linked or updated after they're added: an added spell is the player's copy.
- No UA spells.

## Anti-goals

- Copying any rules or description text from a book or site.
- Silently wrong mechanics. A blank field is better than a guessed number, so non-SRD spells outside the curated list stay blank.

## Approaches considered

| | What | Verdict |
|---|---|---|
| A | Table facts only, no mechanics | Leaves even Fireball needing setup. |
| B | A + SRD mechanics | Covers the core damage and healing spells; newer favourites stay blank. |
| **B+** | B + about 40 hand-checked popular non-SRD spells | **Chosen by Beau**: covers Toll the Dead, Booming Blade, Hex and the like, while every number is still checked against a source. |
| C | Mechanics for every spell from the prose | About 500 page reads and a high risk of numbers misread from prose. |

## Design

**Data.** `src/Hearthsheet.Core/Content/spells.json` is an embedded resource, kept separate from code as NOTICE.md asks. It is one array of entries:
`{ name, level, school, castingTime, range, components, duration, concentration, ritual, classes[], damage?, upcastDamage?, spellAttack?, save?, healing?, addAbilityModifier? }`.
`SpellCatalog` (Core/Content) loads it once and returns `IReadOnlyList<CatalogSpell>`, plus `ToSpell()`, which makes a `Spell`.

**Building the data (one-off, done once by Claude).**
1. Read wikidot `/spells` (all levels) and the class list pages (`/spells:artificer`, `bard`, `cleric`, `druid`, `paladin`, `ranger`, `sorcerer`, `warlock`, `wizard`). Drop names ending in "(UA)".
2. SRD mechanics come from the 5e-bits SRD spell dataset (`5e-SRD-Spells.json`). The mapping:
   - `damage_at_slot_level[base]` → damage
   - the per-level step → upcast dice, but only when each level adds the same dice
   - `damage_at_character_level[1]` → the cantrip's base dice; the app's tier scaling does the rest
   - `heal_at_slot_level` with "+ MOD" → healing + add ability modifier
   - `dc.dc_type` → save
   - `attack_type` → spell attack
   SRD generic names are matched to the wikidot names: Acid Arrow ↔ Melf's Acid Arrow, Arcane Hand ↔ Bigby's Hand, Hideous Laughter ↔ Tasha's Hideous Laughter, and so on.
3. The curated non-SRD list is filled from each spell's wikidot page (about 40 reads), for example: Toll the Dead, Word of Radiance, Ice Knife, Absorb Elements, Shadow Blade, Synaptic Static, Life Transference, Healing Spirit, Steel Wind Strike, Erupting Earth, Booming Blade, Green-Flame Blade, Mind Sliver, Spirit Shroud, Tasha's Caustic Brew, Hex, Armor of Agathys, Arms of Hadar, Hunger of Hadar, Witch Bolt, Chromatic Orb, Destructive Wave, Hail of Thorns, Ensnaring Strike, Lightning Arrow, Thunderclap, Frostbite, Infestation, Primal Savagery, Create Bonfire, Magic Stone, Dragon's Breath, Catapult, Earth Tremor, Snilloc's Snowball Swarm, Melf's Minute Meteors, Vitriolic Sphere, Sickening Radiance, Dawn, Wall of Light.
   The script lives in the scratchpad. Only the JSON output is committed: regenerating it isn't a routine task.

**Class access.**
- A character can cast a spell when any of its class entries matches the spell's `classes`.
- Fighter with the Eldritch Knight subclass and Rogue with the Arcane Trickster subclass use the Wizard list.
- Blood Hunter, Kamen Rider and non-casters have no list.
- When a spell is added and exactly one of the character's casting classes has it, `Spell.Class` is set to that class (this only matters for multiclass casters).

**Picker (Presentation `SpellPickerViewModel`, dialog in WPF and Web).**
- Filters: "My classes only" (default on, disabled with a note when the character has no list), level (All / Cantrip / 1–9), school (All / eight schools), and name search.
- Each row shows name, level, school, a C or R marker for concentration or ritual, and the classes. Rows already on the character are marked and can't be added twice.
- "Add" adds one spell and keeps the dialog open, so the player can add several. "Close" ends.
- Entry points:
  - **Details > Spells**: a new "+ From list" button next to "+ Add spell".
  - **Play quick add**: "+ Spell" opens the picker, which has a "Custom spell…" button that falls back to today's quick-add dialog.
- A spell added from the list is marked Prepared (same as Play quick add today).

**Legal.**
- Update NOTICE.md and docs/user/legal.md: spell names and mechanical facts from the published books, cross-checked against the wikidot; SRD-derived mechanics under the existing SRD 5.1 credit.
- Rephrase the "contains none of its content" line about the wikidot accordingly: facts, not text.

## Constraints

- Core stays free of WPF, SQLite and network references. The JSON loads with System.Text.Json, which is already used.
- No new packages.
- Web bundle growth: the JSON is about 100 KB, which is acceptable.
- Every new input needs an accessible name, and state isn't shown by colour alone (the "already added" mark is text).
- No save-format change: added spells are plain `Spell`s.

## Downloads needing Beau's OK

Building the data reads about 11 wikidot list pages, about 40 wikidot spell pages, and one JSON file from the 5e-bits/5e-database repository on GitHub, all into the scratchpad. Nothing from them runs as code.

## Left to the builder

- The exact picker layout in each app.
- The test set:
  - the catalog loads, has no UA entries, and every entry has a level and a school;
  - class filtering, including the Eldritch Knight and Arcane Trickster mapping;
  - `ToSpell` carries the mechanics through;
  - the upcast step is derived only when the per-level steps are uniform;
  - the generic-name mapping covers the named SRD spells.
