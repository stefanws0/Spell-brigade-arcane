# Changelog

## 0.6.0 (in progress)

- New seventh tier, next to the sixth. It opens at 16 Masteries (the game's and the sixth tier's together) and its levels raise new stats only.
- Collector: from its first level a glowing bird flies out to XP orbs beyond your reach and brings them back. Each level makes those orbs worth more (up to +25%); it carries 1 orb per trip, 2 from level 3, 3 from level 5.
- The bird flies like a real one: always forward (it can't hover), turning tighter when slow and in wide arcs when fast, banking by the angle the turn needs, looping around you while it waits, cruising high and swooping down to grab orbs. It beats its wings harder when climbing or slow and glides in dives. Like the Hoarder, it swells and turns golden as it fills up, with one orb glow in its claws that grows with each orb. It keeps above the ground (it pulls up early for rising ground). Model birds flap: their wings bend at the shoulders. It grows in three stages (levels 1-2, 3-4, 5+). Put `bird-1.obj`/`bird-1.png` (and `-2`, `-3`) in `plugins/SpellBrigadeArcane/birds/` to give each stage a real model; `[General] BirdYaw` turns a model that faces the wrong way.
- Hoarder Charm (the Collector's Mastery): once per stage, your hit that would take a Hoarder (the orb thief) below 30% Health charms it instead, with the game's own Dark charm. An altar appears where it was charmed. The charmed Hoarder keeps hunting orbs; stand at the altar and it drops its stash there with 20% extra. If it dies, its stash drops where it falls as usual. Steering and cashing in need you to be the host; as a client the charmed Hoarder just fights for you.
- Taskmaster, Minionmancer and Overkill are shown as "coming soon" and can't be bought yet.
- `[Debug] TestLevels` accepts the new names, e.g. `Collector=6`. With `TestHotkeys` on, Ctrl+M spawns a Hoarder at 40% Health in front of you (host or solo).

## 0.5.2

- Fix: the game's 1.3 update re-stamps its save, and the mod took that for a save reset and dropped the sixth tier. A changed stamp now only counts as a reset when the game's bought enchantment levels went down too. If you lost your sixth tier, copy `config/SpellBrigadeArcane/save.json.reset-<number>` over `save.json` with the game closed.

## 0.5.1

- New icon: transparent outside the badge.

## 0.5.0

- First release: a sixth tier on the Enchantments screen with Volley, Reach, Attunement and Alchemy, each with its own Mastery.
