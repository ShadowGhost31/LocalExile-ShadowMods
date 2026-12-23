# Atlas Ascendancy

> **Status: in development, not released.** Points, the choice, allocation, refunds, changes and the map effects work
> on the server, through the `/atlasasc` chat command. The client half (the ascendancy wheel in the Atlas passive tree)
> needs LocalExile Client Extender features that are not released yet; until they are, it falls back to a temporary
> panel.

A separate ascendancy for the Atlas, with its own points. The finished mod shows it in the Atlas passive tree the way a
character's ascendancy is shown in the character tree.

- **Unlock:** complete the bonus objective of every regular Atlas map (no unique, Nightmare or item-only maps). You are
  told in chat, and choose between **The Cartographer** (order and control) and **The Voidbound** (risk and
  corruption).
- **Separate points:** up to 4, never taken from Atlas, Labyrinth, Bloodline or character ascendancy points. 2 come from
  completing the Atlas and 2 from having all 4 Voidstones socketed at the same time. Points come from Atlas progress, so
  accounts that already finished the Atlas get them on install, and they are never taken away. Points earned before the
  choice wait for it.
- **Separate from the character:** the character's ascendancy and Bloodline never change. The choice is per account and
  league; allocations are per Atlas tree (I/II/III), like Atlas passives.
- **Respec like a character ascendancy:** refunding a passive costs 5 Atlas Refund Points or 10,000 gold. Changing the
  ascendancy refunds all three Atlas trees; the first change is free, later ones cost 40 Orbs of Unmaking or 200,000
  gold. Passives that your points no longer cover are inactive and refund for free.
- **Effects** apply to maps you open, like the Atlas tree, and are fixed when the map opens. In a party, only the Atlas
  ascendancy of the player who opened the map applies.

## Chat commands

| Command | Does |
|---|---|
| `/atlasasc` or `/atlasasc status` | Points, progress, your choice and the passives on the active Atlas tree |
| `/atlasasc info [name]` | The ascendancies, or the passives of one with what they do |
| `/atlasasc choose <name>` | Choose an ascendancy (`cartographer` or `voidbound`) |
| `/atlasasc alloc <passive>` | Allocate a passive on the active Atlas tree (by name or key: `a1`, `b2`, ...) |
| `/atlasasc refund <passive> [respec\|gold]` | Refund a passive; pays Atlas Refund Points unless you say `gold` |
| `/atlasasc switch <name> confirm [orbs\|gold]` | Change the ascendancy; pays Orbs of Unmaking unless you say `gold` |

## The ascendancies

Each has a free start and eight passives, and four points to spend. Large passives carry the playstyle and a real
price; small ones are plain lines. They change only the Map, its monsters and its drops, never your character's
strength. All "more Items" lines of both ascendancies add up instead of multiplying.

### The Cartographer

You plan a voyage: how hard the Map is, how long you stay and how many portals you keep.

| Passive | Does |
|---|---|
| **Start** | Route: 4% increased Quantity of Items found in your Maps for each of the last 5 different Maps you opened. A Map that is still on your Route has 20% less Items, and the Route is lost. |
| **C1 Terra Incognita** | Maps you open have 2 additional random Modifiers. 3% increased Quantity of Items found in your Maps per Modifier. Modifiers of your Maps have 25% increased Effect. |
| **C2 Fair Wind** | 25% more Items found during the first 3 minutes in your Maps. After 3 minutes: 25% less Items found, and Monsters are 15% faster. |
| **C3 Triangulation** | Your Maps contain 3 Survey Beacons; stand next to one for 2 seconds to light it. 10% more Items found per lit Beacon. Monsters have 12% more Life and deal 8% more Damage per lit Beacon. |
| **C4 Point of No Return** | 35% more Items found in your Maps. Your Maps have only one Portal. |
| **C5 Trade Winds** | 20% more Gold found in your Maps. 10% less Currency found in your Maps. With Terra Incognita and Fair Wind: Fair Wind lasts 15 seconds longer per Map Modifier above 4. |
| **C6 Ship's Log** | Maps not on your Route contain an additional Shrine. Maps on your Route contain no Shrines. With Fair Wind and Triangulation: Fair Wind lasts 30 seconds longer per lit Beacon. |
| **C7 Glittering Shores** | 40% increased Rarity of Items found in your Maps. 30% reduced Quantity of Items found in your Maps. |
| **C8 Sealed Orders** | Bosses of your Maps drop an additional Scarab. Bosses of your Maps have 30% increased Life and 15% increased Damage. |

### The Voidbound

Rare monsters feed your **Void Hunger**: more items, more danger. A vessel above the mana globe shows it.

| Passive | Does |
|---|---|
| **Start** | Rare Monsters killed grant 1 Void Hunger and Unique Monsters 3, up to 10. Lose 1 Void Hunger every 8 seconds without such a kill. 2% more Items found and 2% more Damage taken per Void Hunger. |
| **A1 Insatiable** | Maximum Void Hunger is 20. Void Hunger is lost twice as fast. You do not regenerate Life while above 10 Void Hunger. |
| **A2 Blood Trail** | 60% increased number of Rare Monster packs in your Maps. Rare Monsters in your Maps have 1 additional Modifier. |
| **A3 Feast** | At maximum Void Hunger, Feast for 10 seconds: 50% more Items found. Monsters are 25% faster during the Feast. After it you have no Void Hunger and gain none for 20 seconds. |
| **A4 Only the Strong** | Rare Monsters in your Maps drop three times as many Items. Normal Monsters in your Maps drop nothing. Rare Monsters have 60% more Life and deal 30% more Damage. |
| **B1 Marked Prey** | A Void pack hunts you every 45 seconds, up to 8 per Map. Killing its leader grants 3 Void Hunger. A leader still alive after 20 seconds devours 5 Void Hunger and leaves. |
| **B2 Numb** | Void Hunger does not increase Damage taken. 4% less Recovery of Life and Energy Shield from all sources per Void Hunger. |
| **B3 Void Tears** | With at least 5 Void Hunger, Rare Monsters killed have 20% chance to leave a Void Tear for 8 seconds. Monsters killed inside it drop 40% more Items. It costs 3 Void Hunger; inside it you are 40% slower and lose 6% of Life per second. |
| **B4 Endless Hunger** | Void Hunger is not lost over time and is kept between Maps. Only completed Maps grant Void Hunger, 1 each. Death burns all Void Hunger. |

What the lines do not say:

- **Point of No Return** gives the Map its own portal model. Town, boss and fragment portals stay as they are.
- **Marked Prey** brings three monsters of its own: the Void Devourer (the leader), Void Hounds and a Void Watcher.
- **Numb** does not reduce instant recovery yet (on hit, on kill, on block, instant flasks and leech). It lowers
  regeneration, shield recharge and flask or leech recovery over time. The rest waits for LocalExile pull request
  [#2528](https://github.com/LocalExile/LocalExile/pull/2528).
- Dangers of the Map apply to everyone in it, and kills by the party count.

Texts and links live in `definitions.json`, numbers in `Server/AscTuning.cs`; change both together.

## Settings

- **Free Atlas Ascendancy Refunds** (`freeRespec`, off): refunds and changes cost nothing.

## Saved data

One key per account and league, `atlasascendancy.state`, in the account's stash data. If it cannot be read (damaged,
or saved by a newer version of the mod), the mod changes nothing: `/atlasasc` says so, nothing is overwritten, and the
Gateway log has one line each time the player enters an area. To start that account over, remove the key while the server is stopped; the points
come back from Atlas progress, the choice and allocations do not.

## Compatibility

- The server half works with any client and needs no LocalExile change. Its state is one key per account and league
  (`atlasascendancy.state`); it never changes the Atlas keys, Atlas points or `AtlasPointRules.PointsHook`.
- Map effects add to a map's Atlas stats when it opens, so they stack with Atlas passives and other mods that add map
  modifiers.
- The client half (`Client/`, a LECE native client mod, optional) adds a button with the points spent and earned to the
  Atlas passive tree header. With the experimental LECE native chooser, the first choice is offered when an eligible
  player opens the Atlas tree, and the header button opens the same window again, to choose or to change. A change is
  then confirmed in the game's own confirmation window, which shows both prices and what you have. The mod's own panel
  is only the fallback, for hosts without the chooser or when one of those windows cannot open. A LECE build with the
  Atlas ascendancy
  service also shows the chosen ascendancy as a wheel in the Atlas tree: click a highlighted passive to allocate it, or
  use the Atlas tree's refund mode (Atlas Refund Points) or gold respec mode to refund one. Where that service also draws
  the game's own ascendancy button and points box, the button on the wheel's edge opens and closes the wheel (it starts
  closed), the Atlas header shows "N Ascendancy Points Left" (hidden at 0), and the header button no longer shows the
  points. Other LECE builds, or client data without the wheel, fall back to the panel, which then lists the passives
  itself. The mod talks to the server on
  its own channel (`AtlasAscendancyContract.cs`, PLAN.md 6.5); the server leaves LECE's own handshake to LocalExile and
  sends nothing to a client that has not spoken on that channel.
- Client data (`client-assets/`, 3.29.3d only): `patches/atlasascendancy.datpatch.json` appends one `Ascendancy` row
  per ascendancy and one `PassiveSkills` row per passive (row Id = passive id in `definitions.json`). `Metadata/AtlasSkillGraphs/AtlasSkillGraph.psg` is the stock 3.29.3d Atlas graph with
  one group per ascendancy appended, linked as in `definitions.json` and not connected to the Atlas tree. Both come
  from `definitions.json`: change a passive's name, text or links there and in both files together. The graph is a
  whole-file replacement, so another mod replacing the Atlas graph conflicts with this one.
- Installing the client data needs a LECE build that appends class-less `Ascendancy` rows and Atlas ascendancy
  `PassiveSkills` rows (LECE `DAT037`/`DAT038`), and one
  that lets a mod bring its own node frames (`DAT039`). It changes the client's game data, so a server with it admits only
  clients with the same content, and its Gateway must skip class-less `Ascendancy` rows (LocalExile pull request
  [#2547](https://github.com/LocalExile/LocalExile/pull/2547), merged after v0.9.1-beta).
- `patches/atlasascendancy-world.datpatch.json` adds the Void monsters, the portal, the black hole and the beacon. When
  the server does not have them, it uses stock stand-ins. The models and textures are the mod's own.
- The vessel is drawn by LECE's overlay, which needs the DirectX 12 or Vulkan renderer. It hides behind the windows LECE
  reports (inventory, passive trees, menu, Map Device).
- The client half loads only on 3.29.3d (its data and the wheel are built for that client); on 3.29.3c use `/atlasasc`.
- The mod does not use Atlas Tree Expansion.

The server half requires LocalExile 0.9.1-beta or later; the client data also needs the Gateway change above.
