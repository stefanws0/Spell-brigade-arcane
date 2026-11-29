# Changelog

## 0.6.0 (in progress)

- New seventh tier, next to the sixth. It opens at 16 Masteries (the game's and the sixth tier's together) and its levels raise new stats only.
- Collector: levels make XP orbs your bird brings worth up to 25% more. Mastery: a glowing bird flies out to XP orbs beyond your reach and brings them back, up to 3 per trip. Charming a Hoarder (the orb thief) and its altar are still to come.
- Taskmaster, Minionmancer and Overkill are shown as "coming soon" and can't be bought yet.
- `[Debug] TestLevels` accepts the new names, e.g. `Collector=6`.

## 0.5.2

- Fix: the game's 1.3 update re-stamps its save, and the mod took that for a save reset and dropped the sixth tier. A changed stamp now only counts as a reset when the game's bought enchantment levels went down too. If you lost your sixth tier, copy `config/SpellBrigadeArcane/save.json.reset-<number>` over `save.json` with the game closed.

## 0.5.1

- New icon: transparent outside the badge.

## 0.5.0

- First release: a sixth tier on the Enchantments screen with Volley, Reach, Attunement and Alchemy, each with its own Mastery.
