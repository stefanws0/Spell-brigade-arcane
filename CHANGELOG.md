# Changelog

## 0.6.0 (in progress)

- New seventh tier, next to the sixth. It opens at 16 Masteries (the game's and the sixth tier's together) and its levels raise new stats only.
- Collector: from its first level a glowing bird flies out to XP orbs beyond your reach and brings them back. Each level makes those orbs worth more (up to +25%); it carries 1 orb per trip, 2 from level 3, 3 from level 5.
- The bird flies like a real one: always forward (it can't hover), turning tighter when slow and in wide arcs when fast, banking by the angle the turn needs, looping around you while it waits, cruising high and swooping down to grab orbs. It beats its wings harder when climbing or slow and glides in dives. Like the Hoarder, it swells and turns golden as it fills up, with the game's own orb in its claws at its real size, showing what its load is worth: a blue until it carries a purple orb's worth of XP, then a purple, and a pink from a pink orb's worth. It gives up on an orb it can't reach after a few seconds and snatches orbs from above where the ground keeps it high. It keeps above the ground (it pulls up early for rising ground). Model birds flap: their wings bend at the shoulders. It grows in three stages (levels 1-2, 3-4, 5+). Put `bird-1.obj`/`bird-1.png` (and `-2`, `-3`) in `plugins/SpellBrigadeArcane/birds/` to give each stage a real model; `[General] BirdYaw` turns a model that faces the wrong way.
- Hoarder Charm (the Collector's Mastery): once per stage, your hit that would take a Hoarder (the orb thief) below 30% Health charms it instead, with the game's own Dark charm. An altar appears where it was charmed: a stone monkey idol facing you (`plugins/SpellBrigadeArcane/altar/altar.obj` + `altar.png`), with up to 3 of the game's orbs circling in its offering bowl showing what it holds: one blue for a little, then more blues, purples and pinks by the XP inside, up to 3 pinks. Without the model it is a stone pedestal. The charmed Hoarder shows hearts over its head (the charmed lamas' hearts), stops hurting players, walks to orbs and pulls them into its sack (it grows like a wild one), and follows you when there are none. Its sack holds up to 75 XP; when it is full the Hoarder runs it to the altar and goes back out. Smash the altar with your spells (it becomes a breakable target once it holds XP) to spill everything inside with 20% extra; it rises again 8 seconds later. Floating text shows the sack, the altar's contents and its Health. The Collector bird leaves the orb the Hoarder is going for alone. If it dies, its stash drops where it falls as usual. Steering and cashing in need you to be the host; as a client the charmed Hoarder just fights for you.
- Minionmancer: each level makes your summons' and turrets' hits deal more Damage (up to +30%). Its Mastery, Bloodthirst: each kill a summon or turret makes gives it a stack, +10% size and Damage, up to 5 stacks, until it expires. A Summon kill counts for your summon nearest the enemy, a Turret kill for your current turret.
- Overkill: each level makes your hits on elites and bosses deal more Damage (up to +25%). Its Mastery, Trophy Hunter: every elite or boss you kill is a trophy, +3% Damage on all your hits for the rest of the mission (up to 20 trophies, +60%). Trophies count your own kills, including your summons' and turrets'.
- Like Long Shot, the extra Damage of both only counts when you host or play alone; as a co-op client it only changes the damage numbers.
- Taskmaster is shown as "coming soon" and can't be bought yet.
- `[Debug] TestLevels` accepts the new names, e.g. `Collector=6`. With `TestHotkeys` on, Ctrl+M spawns a Hoarder at 40% Health in front of you (host or solo).

## 0.5.2

- Fix: the game's 1.3 update re-stamps its save, and the mod took that for a save reset and dropped the sixth tier. A changed stamp now only counts as a reset when the game's bought enchantment levels went down too. If you lost your sixth tier, copy `config/SpellBrigadeArcane/save.json.reset-<number>` over `save.json` with the game closed.

## 0.5.1

- New icon: transparent outside the badge.

## 0.5.0

- First release: a sixth tier on the Enchantments screen with Volley, Reach, Attunement and Alchemy, each with its own Mastery.
