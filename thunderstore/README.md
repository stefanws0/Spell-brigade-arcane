# Arcane Row

Two new tiers on the Enchantments screen, bought with your normal gold. Every enchantment has five levels and a
Mastery, like the game's own.

## Sixth tier (opens at 12 Masteries)

| Enchantment | Levels | Mastery |
|---|---|---|
| Volley | Projectile Speed, up to +30% | Spells that fire several Projectiles fire 1 more |
| Reach | Spell Range, up to +30% | Long Shot: up to 20% more Damage the farther away the enemy is |
| Attunement | Elemental Damage, up to +25% | Prism: +4% Elemental Damage for each different Element on your Spells |
| Alchemy | Health Potions heal up to +50% and drop up to +25% more often | Potion Belt: a potion picked up at full Health is saved and drunk when you drop below 30% |

## Seventh tier (opens at 16 Masteries, the sixth tier's count too)

| Enchantment | Levels | Mastery |
|---|---|---|
| Collector | A bird flies out to XP orbs beyond your reach and brings them back. The orbs it brings are worth up to +25%, and it carries 2 per trip from level 3 and 3 from level 5 | Magpie: the bird also fetches Health Potions, and every 12 s it dives onto the nearest elite or boss and marks it for 5 s. Every hit on a marked enemy is a critical hit |
| Gamble | A slot machine on the level-up shop, 1 pull per mission for each level (up to 5) | Loaded Dice: every pull is 15% more likely to win |
| Taskmaster | Side objectives go up to 25% faster; objectives with only a timer get that much more time | Objective Upgrades: every side objective gets a helper (see below) |
| Minionmancer | Coming soon | Coming soon |

**Gamble:** pull the lever right of the level-up cards (or press G). Every stat card spins like a reel and lands one
rarity up or one down. Win chances are 70% from Common, 50% from Rare, 35% from Epic and 25% on a Legendary. A
Legendary that wins goes x1.5; a Common that loses is worth nothing. New spells, infusions, variants and artifacts
can't be gambled.

**Taskmaster's Objective Upgrades:**

- Capture: a circle that is half full pulses every 3 s, hurting and knocking back the enemies around it.
- Sacrifice: every 4 s the altar drags nearby enemies toward it on glowing tethers.
- Herding: charmed llamas follow 1.5x as fast and stay in the pen (left to the Llama Pen mod if you have it).
- Push: six crabs stand around the zone and kick a core in when it comes near.
- Collect: the shy green mushrooms walk to you instead of running away, and spawn three times as often.
- Hunt: killing the hunt target gives you a golden frenzy, 15 s of +40% fire rate and +25% move speed.
- Petrified Enemies: every statue you smash sends out a stone wave that turns nearby enemies to stone for 3 s (not bosses).
- Clean: your spell hits inside the sludge zone clean it.
- Order: correct pillars are linked by lightning that zaps enemies, and the first wrong pillar of each event is forgiven.

Middle-click an enchantment to refund its last level. The game's Refund All refunds both tiers too.

## Good to know

- The mod keeps its own save file and never changes your game save. If you remove the mod, use Refund All first to
  get your gold back.
- With a gamepad, refund these tiers with Refund All; the single-level refund button only works on the game's own
  enchantments.

## Co-op

**Co-op hasn't been tested with real players yet.** Everyone who wants the tiers needs the mod; players without it
play as normal. Each player has their own Collector bird and their own Gamble pulls. Right now Long Shot's extra
Damage, the Magpie's critical hits and Taskmaster's objective upgrades only count when you host or play alone.

## Settings

`BepInEx/config/com.stefanws0.spellbrigadearcane.cfg`, under `[General]`:

- `GambleKey` (default G): the key that pulls the Gamble lever.
- `GambleVolume` (default 0.8): how loud the slot machine is.
- `LongShot` (default on): Long Shot changes the game's damage code with one small patch. Turn it off if a game
  update makes it misbehave; the rest of the mod keeps working.

## Source and changelog

The code is at https://github.com/stefanws0/Spell-brigade-arcane. What changed in each version is in the
Changelog tab on this page.
