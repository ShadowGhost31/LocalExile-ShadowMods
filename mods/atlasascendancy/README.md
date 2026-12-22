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

**The Cartographer:** 2% increased Maps found (start). Precise Coordinates: maps you open lose their Thorns and "no
regeneration" modifier effects. Unchanging Borders: 12% chance for the Map Device not to consume a regular non-unique
map. Charted Route: Map Bosses have 25% chance to drop an additional Map. Surveyed Ground: 25% increased Maps found.
Clean Canvas: 15% increased quantity of Scarabs found. Creator's Design: Map Bosses drop an additional Scarab.

**The Voidbound:** 1% increased quantity of Items found (start). Ravenous Deep: maps you open get 1 additional random
modifier and 4% increased quantity of Items found. Price of Knowledge: Map Bosses have 60% more Life, drop 3 additional
Currency Items and 30% more Items. Hairline Faults: corrupted maps you open have 8% increased Item Rarity per implicit
modifier. Eyes Beyond the Veil: 25% increased effect of Eldritch Altar upsides. Hollow Champions: rare monsters have 1
additional modifier and there are 20% more rare packs. Glutted Abyss: Map Bosses of maps with 6 or more explicit
modifiers drop 2 additional Currency Items and an additional Scarab.

Each tree has a start passive (free) and three branches of two passives. Numbers are balance placeholders and live in
`definitions.json`.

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
  per ascendancy and one `PassiveSkills` row per passive (row Id = passive id in `definitions.json`, graph ids
  45960–45966 and 45970–45976). `Metadata/AtlasSkillGraphs/AtlasSkillGraph.psg` is the stock 3.29.3d Atlas graph with
  one group per ascendancy appended, linked as in `definitions.json` and not connected to the Atlas tree. Both come
  from `definitions.json`: change a passive's name, text or links there and in both files together. The graph is a
  whole-file replacement, so another mod replacing the Atlas graph conflicts with this one.
- Installing the client data needs a LECE build that appends class-less `Ascendancy` rows and Atlas ascendancy
  `PassiveSkills` rows (LECE `DAT037`/`DAT038`). It changes the client's game data, so a server with it admits only
  clients with the same content, and its Gateway must skip class-less `Ascendancy` rows (LocalExile pull request
  [#2547](https://github.com/LocalExile/LocalExile/pull/2547), merged after v0.9.1-beta).
- The client half loads only on 3.29.3d (its data and the wheel are built for that client); on 3.29.3c use `/atlasasc`.
- The mod does not use Atlas Tree Expansion.

The server half requires LocalExile 0.9.1-beta or later; the client data also needs the Gateway change above.
