# Control Panel

## Renaming groups

There is a new **Rename button** under the group name. 

Select the group to rename, edit the name in the group name text box, then click Rename.
Any block toolbars referencing the group will be updated automatically, 
so there will be no broken slots.

![Block group renaming](BlockRenaming.png "Rename Group")

## Block filter

There is a **dropdown list** below the block search field.
You can filter the block list for various **common situations**,
by **block group** and by **block type**. 

The default filter mode is identical to the default SE behavior
except of fixing the bug with initial scroll position of the block list.

_The block filter is reset to default mode each time you open
the Terminal UI to prevent confusion._

![Block filters](BlockFilters.png "Block Filters")

## Default block names

There is a **checkbox** right next to the block filter dropdown.

It **toggles showing the default block names** instead of the player defined custom ones.
This is really useful to find blocks by their type, regardless of how they were renamed.

Enabling this feature will **not** rename your blocks back to their default name.
All it does is changing the list to show the default names until it is enabled.
You can still see the custom block names in the tooltips as you hover over the
blocks in the list.

_The default name checkbox is cleared each time you open the Terminal UI to prevent confusion._

![Show/hide default block names](DefaultBlockNames.png "Show/Hide Default Block Names")

## Block context menu

**Right-clicking** a block in the Terminal list opens a **context menu** with quick actions
for that block, without having to scroll through its settings panel.

The menu can include (each item can be toggled individually in the configuration):

- **Open Inventory** — switch straight to the inventory screen for this block _(blocks with inventory only)_
- **Turn ON / Turn OFF** — toggle the block on or off _(functional blocks only)_
- **Show in Terminal / Hide from Terminal** — control whether the block appears in the list
- **Show on HUD / Hide from HUD** — toggle the block's HUD marker
- **Enable / Disable Use Conveyor** — toggle conveyor connection _(reactors, refineries, gas generators, etc.)_
- **Block actions** — all relevant terminal actions for the block, sorted alphabetically. Only the actions that make sense for the block's current state are shown (e.g. "Turn On" is hidden when the block is already on).
- **Toggles** — additional on/off properties exposed by the block or its mods.

![Block context menu](BlockContextMenu.png "Block context menu")

## Double-click action

You can configure a **double-click shortcut** that triggers whenever you double-click a block
in the Terminal list. Available actions:

| Setting | What happens |
|---|---|
| None _(default)_ | No action |
| Open Inventory | Opens the inventory screen for that block |
| Toggle ON/OFF | Turns the block on or off |
| Toggle Show on HUD | Toggles the block's HUD marker |
| Toggle Terminal | Shows or hides the block in the Terminal list |

The double-click action is configured in the plugin settings (see [Configuration](Configuration.md)).

<!-- TODO: add screenshot of the double-click setting in the config dialog -->

## Faster list editing with double-click

Several block-specific terminal panels now support **double-clicking items** in their lists as a
shortcut for the most common action, instead of having to click the item and then press a button:

| Block | List | Double-click does |
|---|---|---|
| **Conveyor Sorter** | Available filters | Adds the item to active filters |
| **Conveyor Sorter** | Active filters | Removes the item |
| **Jump Drive** | GPS entries / Beacons | Selects the entry as jump target |
| **Jump Drive** | Selected target | Removes the selected target |
| **Event Controller** | Available blocks | Adds the block to the selection |
| **Event Controller** | Selected blocks | Removes the block |
| **Turret Control Block** | Available tools | Adds the tool to the selection |
| **Turret Control Block** | Selected tools | Removes the tool |

## Page Up and Page Down

**Page Up** and **Page Down** scroll the list, table, text or panel under the mouse
by one page, the one the mouse wheel would scroll, including the block properties
and the inventory lists. This works on every page of the Terminal, not only on
the Control Panel.
