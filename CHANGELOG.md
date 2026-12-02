# Changelog

## 0.6.0 (in progress)

- New seventh tier, next to the sixth. It opens at 16 Masteries (the game's and the sixth tier's together) and its levels raise new stats only.
- Collector: from its first level a glowing bird flies out to XP orbs beyond your reach and brings them back. Each level makes those orbs worth more (up to +25%); it carries 1 orb per trip, 2 from level 3, 3 from level 5.
- The bird flies like a real one: always forward (it can't hover), turning tighter when slow and in wide arcs when fast, banking by the angle the turn needs, looping around you while it waits, cruising high and swooping down to grab orbs. It beats its wings harder when climbing or slow and glides in dives. Like the Hoarder, it swells and turns golden as it fills up, with the game's own orb in its claws at its real size, showing what its load is worth: a blue until it carries a purple orb's worth of XP, then a purple, and a pink from a pink orb's worth. It gives up on an orb it can't reach after a few seconds and snatches orbs from above where the ground keeps it high. It keeps above the ground: it looks ahead along its path and pulls up early for rocks and rising ground, rising smoothly instead of popping up. Model birds flap: their wings bend at the shoulders. It grows in three stages (levels 1-2, 3-4, 5+). Put `bird-1.obj`/`bird-1.png` (and `-2`, `-3`) in `plugins/SpellBrigadeArcane/birds/` to give each stage a real model; `[General] BirdYaw` turns a model that faces the wrong way.
- The Collector's Mastery is coming soon (the Hoarder Charm monkey and altar were dropped: the bird does enough).
- Minionmancer: each level makes your summons' and turrets' hits deal more Damage (up to +30%). Its Mastery, Bloodthirst: each kill a summon or turret makes gives it a stack, +10% size and Damage, up to 5 stacks, until it expires. A Summon kill counts for your summon nearest the enemy, a Turret kill for your current turret.
- Gamble (replaces Overkill): a slot machine on the level-up shop. Pull the PULL lever right of the cards (or press G) and every offered stat card spins like a reel; the reels stop left to right and each card lands on its own result: a win moves it one rarity up (Common, Rare, Epic, Legendary; a Legendary's bonus goes ×1.5 instead), a loss one rarity down (a Common that loses fizzles and gives nothing). Win chances: 70% from Common, 50% from Rare, 35% from Epic, 25% on a Legendary. Each level gives 1 pull per mission (up to 5). Its Mastery, Loaded Dice: +15% on every win chance. New spells, infusions, variants and artifacts can't be gambled; cards can't be picked while they spin. `[General] GambleKey` changes the key.
- Overkill was removed; gold spent on it is refunded when the mod loads.
- Like Long Shot, Minionmancer's extra Damage only counts when you host or play alone; as a co-op client it only changes the damage numbers. Gamble works for every player with the mod (each player has their own cards).
- Taskmaster is shown as "coming soon" and can't be bought yet.
- `[Debug] TestLevels` accepts the new names, e.g. `Collector=6`.

## 0.5.2

- Fix: the game's 1.3 update re-stamps its save, and the mod took that for a save reset and dropped the sixth tier. A changed stamp now only counts as a reset when the game's bought enchantment levels went down too. If you lost your sixth tier, copy `config/SpellBrigadeArcane/save.json.reset-<number>` over `save.json` with the game closed.

## 0.5.1

- New icon: transparent outside the badge.

## 0.5.0

- First release: a sixth tier on the Enchantments screen with Volley, Reach, Attunement and Alchemy, each with its own Mastery.
