# Tutorial: your first character

Hearthsheet keeps one D&D 5e character in one place and shows it three ways. This walk-through takes you from an empty app to playing a session. If you're new to D&D itself, the [beginner's guide](beginners-guide.md) explains what the numbers mean.

![Hearthsheet on first launch, with no characters yet and a link to this tutorial](images/empty-start.png)

## One character, three views

- **Character sheet** looks like the familiar three-page 5e sheet. Every box can be edited, and it prints to letter pages.
- **Details** shows the same character sorted into sections (Identity, Abilities & Saves, Skills, Combat, Features, Equipment, Spells and more). It's the comfortable place to fill things in.
- **Play** is your dashboard at the table: hit points, death saves, rests, spell slots, resources, conditions and a session log.

All three show the same character, so a change in one view appears in the others straight away. Switch views with the tabs at the top, or with Ctrl+1, Ctrl+2 and Ctrl+3.

The toolbar along the top has the everyday commands as buttons: **New character**, **Save**, **Print sheet**, **Sync now** and **Help**. Everything else (import and export, zoom, the theme, your account, updates) is under **⋯ More**. On a narrow window the buttons shrink to icons; hover one to see its name.

![The Character sheet view of a level 3 wizard](images/sheet-view.png)

## Creating a character

Click **New character** in the toolbar (Ctrl+N on the desktop), **+ New** above the character list, or **Create character** when nothing is open.

![The New character dialog, filled in for a level 3 elf wizard](images/new-character.png)

- **Character name** is the only thing you must fill in.
- **Class** offers the built-in classes. Picking one fills in its hit die, saving throws, starting hit points and spell slots for you. You can also type a class that isn't listed and fill those in yourself.
- **Level**, **Species** and **Background** can all be changed later.

Click **Create**, and the new character opens in **Details**. Nothing here is final: every value can be edited afterwards.

## Filling in the character

Work down the sections in **Details**:

![The Details view, showing ability scores and saving throws](images/details-view.png)


- **Ability Scores & Saves**: enter your six scores. Modifiers, saving throws and skill bonuses are worked out for you.
- **Skills**: mark the skills you're proficient in (or have expertise in).
- **Combat**: base armor class, speed and hit points.
- **Proficiencies, Features, Equipment and Spells**: add what your class, species and background give you. Hearthsheet doesn't include rules text, so type in your own notes, or look the wording up on the [D&D 5e wikidot](https://dnd5e.wikidot.com).
- **Spells from the list**: **+ From list** in Spells opens the built-in spell list, showing what your classes can cast. Filter by level, school or name and **Add** as many as you like. Each one arrives with its level, school, casting time, range, components and duration, and many with their damage, save or healing already set up for casting in Play.

Totals such as armor class, attack bonuses and spell save DC update as you go. Equipped and attuned items, features and effects can add bonuses through their **modifiers**.

## Playing a session

Switch to **Play** when the game starts.

![The Play view mid-session: 5 damage taken, a spell slot spent and Frightened marked](images/play-view.png)

- **Hit points**: type an amount and press **Damage** or **Heal**. Temporary hit points are used up first. **Set HP** sets the number directly.
- **Death saves**: at 0 hit points, record each **Success** or **Failure**, or a **Natural 20** or **Natural 1**.
- **Spell slots and casting**: **Cast** a prepared spell and pick the slot level. Hearthsheet spends the slot and keeps track of concentration.
- **Sorcery Points and Metamagic**: a Sorcerer from level 2 gets a Sorcery Points resource that follows their level. Next to it, Font of Magic turns a slot into points or points into a slot; created slots show as dashed pips and fade on a long rest. Tick the Metamagic options you know in Details → Spells, and the cast dialog offers them with their cost.
- **Eldritch Invocations**: from Warlock level 2, tick the ones you know in Details → Spells → Eldritch Invocations. Each becomes a feature on your sheet, where you can add notes, and brings the spell it grants. At-will spells (Mage Armor with Armor of Shadows) cast without a slot, Agonizing Blast adds your Charisma modifier to each Eldritch Blast beam, and Beguiling Influence makes you proficient in Deception and Persuasion. The app doesn't enforce prerequisites or once-per-rest limits.
- **Attacks**: press **Roll** next to an attack, enter your d20 and damage dice (or **Roll for me**). Hearthsheet adds your bonuses, doubles the dice on a critical hit and totals each damage type, and the result goes in the session log.
- **Resources**: class features with limited uses (rage, ki, channel divinity and so on) have a **Use** button. In Details → Resources, give a resource a **Roll** such as `1d10 + fighter level` (dice, numbers, `level`, a class level, `proficiency` or an ability) and a **Result** (**Heal me**, **Temporary HP** or **Just show**). **Use** then opens a roll window, and hovering a resource on Play shows its notes and roll.
- **Conditions and effects**: tick conditions as they happen, and add active effects that change your numbers for a while.
- **Quick add**: pick up an item, a spell or a feature mid-session without leaving Play. **+ Spell** opens the built-in spell list; **Custom spell…** there lets you type one in.
- **Session log**: lists what you did this session.

## Rests and levelling up

- **Short Rest…** lets you spend hit dice, rolling them yourself or with **Roll for me**, then **Finish short rest**.
![The Short rest dialog](images/short-rest.png)

- **Long Rest** restores hit points, spell slots and the resources that come back on a long rest.
- **Level up…** walks you through the next level: pick the class (multiclassing is supported) and roll or take the average for hit points.

## Saving, backups and sharing

- Changes save by themselves a couple of seconds after you make them. **Save** in the toolbar (Ctrl+S) saves right away.
- Hearthsheet keeps a daily backup of your characters.
- **Export…** under the character list (or **⋯ More → Export character…**) writes a portable .dndchar file you can back up or share, and **Import…** reads one back.
- **Print sheet** in the toolbar (Ctrl+P) prints the three-page sheet.

## Using more than one device

If you want the same characters on another computer or in the web app, sign in with **Sign in…** in the toolbar (or **⋯ More → Sign in…**). Your characters stay on this computer too, and everything keeps working offline.

## Getting help

**Help** in the toolbar (also under **⋯ More**) opens this tutorial, the beginner's guide and the legal notes at any time, and links to the D&D 5e wikidot for looking up rules.

![The Help menu](images/help-menu.png)

## Light and dark

Choose **⋯ More → Light**, **Dark** or **Match system**. Match system follows your computer's or browser's setting and is the default. The character sheet stays white in dark mode, like paper on a dark desk, and always prints white.

## Keyboard shortcuts (desktop)

- Ctrl+N: new character
- Ctrl+S: save
- Ctrl+P: print the sheet
- Ctrl+1, Ctrl+2, Ctrl+3: Character sheet, Details, Play
- Ctrl++ and Ctrl+−: zoom in and out (or Ctrl+mouse wheel). Ctrl+0 resets the zoom.
