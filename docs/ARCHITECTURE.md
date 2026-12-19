# Architecture

## 1. Technology stack

**.NET 10 + WPF**, with SQLite (Microsoft.Data.Sqlite) and System.Text.Json.

| Need | Why WPF fits |
|---|---|
| Recreating a dense, paper-like sheet that is also editable | Precise layout (Grid, rounded Borders, styles) with real TextBoxes and CheckBoxes in place |
| Zoom | `LayoutTransform` scales the vector-rendered sheet with no blur and no re-layout code |
| Printing | The same page visuals go to the printer through `XpsDocumentWriter`, so there's no second print layout |
| Data binding | Two-way bindings plus `INotifyPropertyChanged` are what keeps three views in sync with one model |
| High DPI, accessibility | Per-monitor-v2 DPI via `app.manifest`; UI Automation peers for screen readers and keyboard navigation |
| Local database, packaging, updating | Ordinary .NET: SQLite in-process, a self-contained folder installed by an Inno Setup installer, a small updater exe |

Alternatives considered:

- **WinUI 3.** Its printing and zoom story is weaker and its packaging heavier, and it would add no capability this app needs.
- **Avalonia.** Cross-platform, which isn't a requirement, and a larger dependency.
- **Electron or web UI.** Heavy runtime, weaker native printing and DPI handling.
- **WinForms.** Poor data binding and scaling.

MAUI has no real Windows advantage over WPF.

**Dependencies are kept deliberately small.** The only packages are Microsoft.Data.Sqlite, Microsoft.Extensions.Logging and Microsoft.Extensions.Configuration (JSON provider), plus xUnit for tests. There is no MVVM toolkit (a 40-line `RelayCommand` and the domain's `Observable` base cover it), no DI container (one composition root in `App.xaml.cs`), and no logging framework (one file sink behind the standard `ILogger`). Cloud sync talks to Supabase with plain `HttpClient`; it adds no packages.

## 2. Projects and layers

```text
src/
  Hearthsheet.Core            Domain + application layer. No UI, no I/O besides file import/export.
    Domain/                Character aggregate and its parts; gameplay operations
    Rules/                 Derived values (CharacterRules) and rest steps (RestService)
    Application/           CharacterSession (change tracking), CharacterLibrary (create, duplicate, import/export), ICharacterRepository
    Serialization/         JSON format, schema version check, portable .dndchar files
    Content/               SRD 5.1 facts: class table, spell-slot progressions, CharacterFactory
    Sync/                  Cloud sync algorithm and cloud contracts
  Hearthsheet.Presentation    UI-neutral view models: CharacterViewModel, PlayViewModel, rows, RelayCommand, Lookups, IDialogs
  Hearthsheet.Cloud           Supabase auth, character store and HTTP client; the secret-store contract. No platform code
  Hearthsheet.Infrastructure  Windows / I/O concerns
    Persistence/           SqliteCharacterRepository
    Logging/               ILoggerProvider writing rolling daily files, secret redaction
    Security/              Windows Credential Manager secret store
    Updates/               GitHub release source, UpdateService
    AppPaths.cs            Per-user data locations, daily database backup
  Hearthsheet.Updater         Tiny console exe that swaps the install folder after the app exits
  Hearthsheet.App             WPF: views, main/sync/update view models, dialogs, converters, composition root
  Hearthsheet.Web             Blazor WebAssembly PWA: index.html/_headers (strict CSP, no inline script/style), startup
                              ChangeTrackingSelfCheck, MemoryLogProvider (Cloud) for Download diagnostics
tests/Hearthsheet.Tests       xUnit: domain, rests, persistence, import/export, updates, installer
```

Dependencies point inward: App → Presentation, Infrastructure → Cloud → Core, Web → Presentation and Cloud, and Presentation → Core. Core has no reference to WPF, SQLite or the network, so all rules are unit-testable. Cloud and Presentation have no WPF, SQLite or Windows code, so a web app can share them.

## 3. Domain model: one source of truth

```text
Character (aggregate root, Guid Id)
├── Identity         name, player, Classes[] (name, subclass, level, hit die, hit dice left, caster type, spellcasting ability), background, species, alignment, XP, inspiration
├── Biography        age … hair, personality/ideals/bonds/flaws, appearance, backstory, allies, treasure, notes
├── AbilityScores    six base scores
├── SavingThrows[6]  proficient + extra bonus
├── Skills[18]       None / Half / Proficient / Expertise + extra bonus
├── Combat           base AC, initiative bonus, base speed, base max HP, current/temp HP, death saves, stable
├── Attacks[]        name, ability (or none), proficient, bonus, damage text; or a WeaponId (+ dice override) that derives them
├── Proficiencies[]  category (armor/weapon/tool/language/other) + name; weapon entries decide weapon proficiency by name or type
├── Features[]       name, source (class/subclass/species/background/feat/trait/custom), description, Modifiers[] (always on)
├── Items[]          qty, weight, equipped, attunement, description, Modifiers[]
├── Weapons[]        id, types, ability, damage dice/type, notes, Effects[] (to-hit, damage, type): every bonus comes from effects
├── WondrousItems[]  same shape as Items, listed separately
├── Currency         cp/sp/ep/gp/pp
├── Spellcasting     class, concentration, Slots[1..9] (max/expended), Spells[]
├── Resources[]      current/max, recovers on (manual/short/long), optional partial amount
├── Conditions[]     the 14 standard conditions
├── ExhaustionLevel
└── Effects[]        name, duration text, expiry (manual/any rest/long rest), Modifiers[]
```

**Stored vs derived.** Only authoritative values are stored. Everything else is a pure function in `Rules/CharacterRules.cs` and is never persisted, so it can't go stale: ability modifiers, proficiency bonus, save and skill totals, effective AC/speed/max HP, initiative, passive Perception, spell DC and attack, attack bonuses and carried weight.

**Modifiers** are the single mechanism for bonuses, penalties, temporary buffs and overrides. A `Modifier` has a `Target` key (`ac`, `save.all`, `skill.stealth`, `ability.str`, …; see `StatTargets`), a `Kind` and a `Value`:

- `Bonus` adds to the value.
- `Set` replaces the base value; the highest `Set` wins, then bonuses apply.

Modifiers are active on features, on effects, and on items and wondrous items that are equipped (and attuned, if the item requires attunement). Weapon attacks also read `attack`/`damage` targets qualified by ability or weapon type (`attack.str`, `damage.melee`). This covers Bless-style bonuses, a Ring of Protection, Gauntlets of Ogre Power and ad-hoc DM rulings, without a general rules engine. Per-skill and per-save `Bonus` fields cover one-off permanent adjustments.

**Behaviour lives on the aggregate** (`Character.Play.cs`): `TakeDamage` (temp HP first, massive-damage death, failures at 0 HP), `Heal`, `SetHitPoints`, `GrantTemporaryHitPoints` (non-stacking), `RecordDeathSave`, `SpendHitDie`, `UseResource`, `ExpendSpellSlot`, `CastSpell` (lowest available slot, concentration swap, free cantrips and rituals), and conditions. These keep invariants together, for example dropping to 0 HP adds *Unconscious* and healing removes it. Property setters clamp to legal ranges, which also sanitizes imported data.

## 4. How the three views stay in sync

```text
 Details edit / Sheet edit / Play button
            │ (two-way binding or command → domain method)
            ▼
   Character model (Observable objects + ObservableCollections)
            │ PropertyChanged / CollectionChanged
            ▼
   ChangeTracker ─► CharacterSession.Changed ─┬─► CharacterViewModel.Refresh()  (derived values → all views)
                                              └─► ShellViewModel autosave timer (dirty flag, save after 2 s idle)
```

- The domain classes themselves raise change notifications, so every view binds straight to the same objects. No view has its own copy of character state.
- `ChangeTracker` walks the object graph by reflection, subscribing to nested objects and to items as they are added or removed. The domain doesn't need parent pointers.
- `CharacterViewModel` is shared by all three views. It adds only derived values and thin "row" view models (for example `SkillRow` = the stored `SkillEntry` + its computed total). Refreshes are coalesced: the first change posts one refresh through the UI's post action (the WPF dispatcher on the desktop), so a long rest that touches dozens of values refreshes once. It lives in `Hearthsheet.Presentation` and asks its questions through `IDialogs`, so any UI can host it.
- Dashboard actions are `PlayViewModel` commands that call domain methods or `RestService`, then log the result. They never manipulate controls.

## 5. Rests

`RestService` runs an ordered list of `IRestStep`s. The defaults (SRD 5.1 behaviour) are:

| Step | Short rest | Long rest |
|---|---|---|
| `LongRestHitPoints` | — | HP to max, temp HP cleared, death saves reset |
| `LongRestHitDice` | — | regain half total (min 1), largest die first |
| `SpellSlotRecovery` | Pact Magic slots | all slots, including Pact Magic slots |
| `ResourceRecovery` | short-rest resources | short- and long-rest resources; partial `RecoveryAmount` honoured; manual resources reported under *Needs attention* |
| `ExhaustionRecovery` | — | −1 level |
| `EffectExpiration` | effects that end on any rest | + long-rest effects and concentration |

Guards: the dead can't rest, and a long rest at 0 HP gives no benefit. Hit-die spending is interactive (in the short rest dialog, using a physical roll or an in-app roll) and goes through `Character.SpendHitDie` before the rest steps run.

To change rest rules (another edition, a variant or a homebrew rule), replace or add steps where `RestService.CreateDefault()` is composed. The UI doesn't change.

## 6. Persistence

- **SQLite, one row per character**, with the character stored as a JSON document plus denormalized `name` and `description` columns for the list. Documents fit this model: the character is always loaded and saved whole, and it's the same shape as the export file, so a single migration path serves both.
- **Crash safety.** WAL journaling plus upsert-in-one-statement makes every save atomic, so an interrupted write leaves the previous version intact. Export files are written to a temp file and then atomically renamed.
- **Backups.** One `SQLite backup API` copy per day at startup; the last 10 are kept.
- **Autosave** runs 2 s after the last change, and on switching characters, closing the app and before installing an update. Ctrl+S saves immediately.
- **Versioning.** The `meta.db_version` row covers table-level changes. Each row's `schema_version` covers the character document. A corrupt row fails only that character's load (with a message pointing at backups); the list and the other characters keep working.
- **Swapping the store.** `ICharacterRepository` (List/Load/Save/Delete) is the only persistence contract Core knows.

## 7. Versioning and schema changes

- App version: `<Version>` in `Directory.Build.props`, shown in the status bar and used by the updater.
- Character schema version: `CharacterJson.CurrentSchemaVersion` (currently **5**; versions 2, 4 and 5 only added fields, so older documents read unchanged apart from the version 3 class migration).
- Schema 3 (multiclassing) moved class, subclass, level, hit die, hit dice left and the spellcasting ability into `identity.classes[]`. `CharacterJson.Deserialize` migrates older documents into one entry (caster type from the SRD class, else Full when an ability was set, else None). `Normalize` keeps at least one entry, clamps hit dice left to the entry's level and trims total level to 20.

The only migration so far is 2 → 3 (above). To change the model incompatibly, bump the schema version and, in `CharacterJson.Deserialize`, rewrite the raw `JsonObject` from shape *n* to *n+1* before typed deserialization, so old shapes never need C# types. Files or rows from a *newer* schema are refused with an "update the application" message rather than being half-read.

**Upgrades never run without a backup.** Each database upgrade step (`UpgradeToN`) runs in one transaction. Before any of them runs, and the first time the app starts on a higher `CurrentSchemaVersion` (tracked in `meta.last_schema_version`), `SqliteCharacterRepository` writes `backups/pre-upgrade-db{n}-schema{m}-{timestamp}.db`. The daily rotation never deletes these. If that backup fails, nothing is upgraded and startup reports the error. There are no downgrade paths: newer data is refused, not converted.

## 8. Import / export

A `.dndchar` file is UTF-8 JSON:

```json
{ "format": "dndsheet.character", "schemaVersion": 1, "appVersion": "1.0.0",
  "exportedUtc": "…", "character": { … } }
```

Import treats the file as untrusted:

- 10 MB size cap and JSON max depth 32.
- The format marker must be present.
- Newer schemas are rejected; older ones are migrated.
- Typed deserialization only (no polymorphic type names, so the file cannot choose which types get created).
- Setters clamp every numeric field, and `Normalize()` repairs structure (exactly 6 saves, 18 skills, 9 slot levels, unique conditions).
- Per-list entry caps.
- The imported character always gets a **new id**, so importing can never overwrite an existing character.

## 9. Updates

```text
dev → main pull request merged → Release workflow (reads <Version>; if X.Y.Z is newer than the latest release tag: tests, scripts/publish.ps1, gh release create with GITHUB_TOKEN, which creates the tag)
   → GitHub Release: Hearthsheet-Setup.exe (first install) + Hearthsheet-X.Y.Z-win-x64.zip (updates) + SHA256SUMS.txt (both)
   → App: UpdateService.CheckAsync   (GET api.github.com/repos/BDesro/Hearthsheet/releases; newest stable release with an X.Y.Z tag)
   → user confirms; character saved
   → DownloadAndStageAsync           (download via asset API; size caps; SHA-256 must match SHA256SUMS; zip extracted with zip-slip protection;
                                      staged Hearthsheet.dll ProductVersion must equal the release version)
   → LaunchInstaller                 (copies Hearthsheet.Updater.exe out of the install folder, starts it, app exits)
   → Hearthsheet.Updater                (waits for the app's PID → backs up install folder → replaces it → on any failure restores the backup → restarts the app)
```

- No `git pull` and no developer credentials in the shipped app. The update repository is public, so the update path needs no token. Redirects are followed manually so every hop is checked: only HTTPS GitHub hosts are contacted. Secrets are never logged; a redaction filter also scrubs token-shaped strings from every log line as a backstop.
- User data lives outside the install folder, so replacing the folder wholesale is safe.
- **First install** is `Hearthsheet-Setup.exe` (`packaging/Hearthsheet.iss`, built by `scripts/publish.ps1` with Inno Setup 6), always at `releases/latest/download/Hearthsheet-Setup.exe`. It's per-user (`%LOCALAPPDATA%\Programs\Hearthsheet`, no admin), installs the same self-contained files as the zip, offers a desktop shortcut (ticked by default), clears the folder first so it upgrades an old zip install cleanly, and registers in *Settings → Apps* under a fixed `AppId`. Running it again over an install just reinstalls in place.
- The uninstaller lives in `Programs\Hearthsheet Uninstall`, outside the folder the updater replaces. Because in-app updates bypass Inno, the app writes its own version to the Apps entry's `DisplayVersion` at startup (`InstallRegistration`, only when the entry exists), and the uninstaller removes the install folder and `Hearthsheet.backup` wholesale. Uninstalling asks whether to also delete `%LOCALAPPDATA%\Hearthsheet` and the saved cloud sign-in (default: keep). A custom `Application:DataDirectory` is never deleted.
- **The web app** is published and deployed to Cloudflare Pages by the same release (`deploy-web` job, see [WEB.md](WEB.md)). Its service worker caches the hash-checked asset list for offline use; a new deploy installs in the background and the app shows "A new version is ready – reload". The reload saves and flushes first and never happens by itself.
- **Limitation.** The checksum file comes from the same release, so it protects against corruption and truncation, not against a compromised GitHub account. The next step is signing packages (Authenticode, or a minisign/ECDSA signature checked against a public key embedded in the app). `VerifyStagedPackage` is where that check belongs.

## 10. Logging, diagnostics and configuration

- The `ILogger` abstraction feeds `FileLoggerProvider`, which writes to a rolling daily file (14 days kept). Line format: `[HH:mm:ss.fff] [LEVEL] [Category] message`.
- Logged events include app lifecycle, config/data paths, database init and backup, character load/save/create/delete/import/export, every gameplay action, view opens, update checks/downloads/verification, and all errors with stack traces.
- **Verbose logging** is a per-user setting (`Logging:FileMinimumLevel: "Debug"` in `appsettings.user.json`), the same for every build; it only changes logging and grants nothing else.
- **Crash handling.** UI-thread exceptions are logged and shown as a friendly message while the app keeps running; the model stays consistent because operations are small and data is autosaved. Unobserved task and AppDomain exceptions are logged. Startup failures show where the log is.

## 11. Security summary

| Concern | Handling |
|---|---|
| Update packages | HTTPS + GitHub host allowlist, size caps, SHA-256 verification, zip-slip safe extraction, version check of the staged binaries, backup and rollback installer. The updater takes only a bare `.exe` file name to restart. |
| Imported files | Size and depth limits, format check, typed deserialization only, range clamping, structural repair, entry caps, fresh id |
| Database | Parameterized SQL only; per-user data folder |
| Logging | No object dumps of secrets; regex redaction backstop |
| Privilege | `asInvoker` manifest; per-user installer (`PrivilegesRequired=lowest`); no admin rights ever needed |
| Cloud account | Optional; Supabase Auth over HTTPS to one configured host; refresh session in Credential Manager only with "Stay signed in"; passwords never stored; tokens never logged (JWT redaction) |
| Cloud data | Row-level security per user; the public anon/publishable key only; pulled rows go through the import validation pipeline |

## 12. UI notes

- **Character sheet strategy.** It is a structured WPF layout at exact letter-page size (816×1056 DIP). It is not a PDF background with overlaid fields. It stays editable, crisp at any zoom, accessible, bound to real data, and prints 1:1. Hover-only add/remove buttons and borderless inputs keep printouts clean.
- **Accessibility.** Every input has an `AutomationProperties.Name`. Tab templates expose their content to UI Automation (`PART_SelectedContentHost`). There are focus rings, keyboard shortcuts, and no colour-only state (toggles also change fill and border).
- **Confirmation.** Deleting a character, a long rest, applying class defaults and removing a named entry all ask first. Blank placeholder entries are removed without asking. Prompts use the app's own `MessageDialog` (themed), not Windows' `MessageBox`; only the two startup-failure messages still use `MessageBox`.
- **Toolbar.** The main window's toolbar (`MainWindow.xaml`) has the everyday commands as buttons; Help ▾ and ⋯ More open flat `ContextMenu`s (no submenus: the `MenuItem` template is flat). Labels collapse to icons under 1100 DIP. On the web (`Shell.razor`), ⋯ More lists every command, so buttons hidden on narrow screens stay reachable.
- **Themes.** Light, Dark or Match system, per device. Desktop: the theme brushes live in `Themes/Light.xaml` and `Themes/Dark.xaml` (same keys; `Dark.xaml` also overrides a few `SystemColors` for Windows' own control parts). `ThemeManager` swaps the merged dictionary at runtime and sets the title bar; every reference to a theme brush is `DynamicResource` (a `StaticResource` would not switch), and controls whose Windows templates use fixed light colours (ComboBox, CheckBox, RadioButton, ScrollBar, ToolTip, menus) have their own templates in `Styles.xaml`. The choice is saved in `%LOCALAPPDATA%\Hearthsheet\ui.json` (`UiPreferences`), never in `appsettings.user.json`. Web: `app.css` has one token block per theme, and `js/theme.js` (loaded before Blazor, so no light flash) sets `data-theme` on `<html>` from `localStorage`. The character sheet pages always use the light tokens (paper on a dark desk, and what prints). `ThemeTests` checks that both themes have the same keys, that text pairs reach 4.5:1, and that no colour is hard-coded outside the theme files.

## 13. Testing

`dotnet test` runs 259 tests:

- **Domain rules:** modifiers, proficiency, skills including half proficiency and expertise, saves, modifier stacking and Set, item attunement, clamping.
- **Gameplay:** damage, temporary HP, massive damage, death saves in every combination, healing from 0, hit dice, resources, spell casting and upcasting, concentration.
- **Multiclassing:** schema 2 → 3 migration, multiclass and pact slot tables, per-class spell DC, hit-dice pools, level up and prerequisites, class defaults, slot recompute on a caster or level change and on adding or removing a class, spell retagging on a class rename.
- **Rests:** short vs long, partial and manual recovery, 0-HP rule, effect expiry, replaceable steps, class defaults.
- **Persistence:** CRUD, reopen, ordering, refusal of rows from a newer schema, a corrupt row isolated, backup restore, duplicate, library import and export.
- **Import/export:** round-trip, nine kinds of invalid or corrupt file, newer schema, deep nesting, clamping and repair.
- **Updates:** version parsing and ordering, release selection (drafts and pre-releases ignored), HTTP errors, redirects to trusted hosts, checksum mismatch and missing entry, wrong-version package, corrupt zip, host allowlist, checksum parsing.
- **Installer:** replace, rollback on mid-copy failure, refusing an invalid staging folder, argument validation.
- **Logging:** secret redaction.
- **Cloud sync:** local bookkeeping and the db upgrade; push/pull, conflicts, deletes vs edits, deferred changes to the open character, stale machines, account relinking and unreadable rows against an in-memory cloud; Supabase auth (remember me, token rotation, revoked and offline sessions, password reset) and store requests against a stub HTTP handler.

The UI was verified by driving the running app through Windows UI Automation. The installer was verified end to end by upgrading a published 1.0.0 package to 1.0.1 with the real `Hearthsheet.Updater.exe`.

## 14. Known limitations

- Conditions and exhaustion are tracked but apply no automatic mechanics (advantage and disadvantage are not modelled), because the rules differ between 2014 and 2024 editions.
- Damage is text: weapon attacks assemble a roll string by damage type, but there is no dice roller or resistance mechanics.
- Half-caster slot progression follows SRD 5.1 (no slots at level 1). "Apply class defaults" can be ignored for 2024-style rules.
- Multiclass characters list one entry per class. Subclass features and extra pact slots (for example Profane Soul) are entered by hand; nothing grants them automatically. With two or more classes the sheet shows a read-only class summary and hit dice (spent and recovered in Play, edited per class in Details); with two or more casters it also shows per-caster DC lines.
- No bundled spell, feature or item content (see NOTICE.md).
- A very long spell or feature list grows its sheet page beyond one printed page and is clipped when printing.
- The update checksum isn't a signature (see §9).
- Releases are unsigned, so SmartScreen warns once on the downloaded installer (the README shows *More info → Run anyway*). Packages are self-contained, so about 70 MB.
- No undo/redo; autosave plus daily backups are the safety net.
- Persistence calls are synchronous on the UI thread. They are fine for single-character documents, and could move to async if the store ever becomes remote.
- Cloud sync runs at startup, every few minutes and on close, not after each save; there are no live updates between devices.
- A free Supabase project pauses after about a week idle (a daily GitHub Actions request prevents it); while paused, sync reports "Cloud unavailable" and everything else works.
- A character deleted elsewhere more than 90 days ago can come back from a machine that was offline the whole time (tombstones are purged after 90 days).

## 15. Extension points

| To add… | Touch |
|---|---|
| A new stored field | Domain class property (clamped setter) → views bind to it → if the shape changes incompatibly, bump the schema and add a migration |
| A new derived value | A function in `CharacterRules`, and a property on `CharacterViewModel` |
| A new modifier target | A constant in `StatTargets`, then pass it to `Resolve` where the value is computed |
| A rest variant | An `IRestStep`, composed in `RestService.CreateDefault()` |
| Another view | A UserControl bound to `CharacterViewModel`; it gets sync and autosave for free |
| A different store | Implement `ICharacterRepository` and compose it in `App.xaml.cs` |
| Bundled content | A data file loaded by `Content/`, respecting NOTICE.md |
| Signed updates | Verify the signature in `UpdateService.VerifyStagedPackage` / `DownloadAndStageAsync` |

## 16. Cloud sync (optional)

Local SQLite stays the source of truth; sync is opt-in by signing in (setup and sync-pass design: `docs/CLOUD_SYNC.md`). The shipped `appsettings.json` points at the project's own Supabase
instance; a fork sets its own `Sync:Url` (the bare project URL) and `Sync:AnonKey`.

- **Local bookkeeping** (db version 2): `dirty`, `local_revision` (bumped on each save) and `cloud_revision` per row,
  a `pending_deletes` table, and `sync_account` / `sync_last_pull` in `meta`.
- **A pass** (`CloudSync`, one at a time): push tombstones for pending deletes → push dirty rows with a
  revision-conditional update → pull rows changed since the last pull (minus a 2-minute overlap). The pass never writes
  the open character; its remote changes are returned as deferred changes and applied on the UI thread.
- **Conflicts:** the cloud version wins, and the local one is saved as "Name (conflict copy, date)". An edit beats a delete.
- **Triggers:** startup, sign-in, every 5 minutes, "Sync now", and on close (5-second cap).
- **Server** (`supabase/migrations/0001_cloud_sync.sql`): one `characters` table, a trigger that owns `revision`/`updated_at`,
  per-user RLS, and a daily `pg_cron` purge of tombstones older than 90 days.
