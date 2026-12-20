# Atlas Ascendancy

> **Status: server half.** Points, the choice, allocation, refunds, changes and the map effects work, through the
> `/atlasasc` chat command. The Atlas passive tree does not show the ascendancy yet (the client half, [PLAN.md](PLAN.md)
> sections 5-6). The mod ships disabled.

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
  ascendancy refunds all three Atlas trees; the first change is free, later ones cost 10 Orbs of Unmaking or 50,000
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
  Atlas passive tree header; it opens a panel to choose or change the ascendancy. A LECE build with the Atlas ascendancy
  service also shows the chosen ascendancy as a wheel in the Atlas tree: click a highlighted passive to allocate it, or
  use the Atlas tree's refund mode (Atlas Refund Points) or gold respec mode to refund one. Other LECE builds, or client
  data without the wheel, fall back to the panel, which then lists the passives itself. The mod talks to the server on
  its own channel (`AtlasAscendancyContract.cs`, PLAN.md 6.5); the server leaves LECE's own handshake to LocalExile and
  sends nothing to a client that has not spoken on that channel.
- TODO: the client data is not shipped yet. The wheel needs `Ascendancy` and `PassiveSkills` rows whose ids are the
  passive ids in `definitions.json`, and the passive tree graph with them; delivering them needs LECE L6 (PLAN.md 6.2,
  8.1), and a server that installs them will admit only clients with the same LECE content.
- The mod does not use Atlas Tree Expansion.

Requires LocalExile 0.9.1-beta or later.
