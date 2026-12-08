# Changelog

## 0.7.7

- Collector Mastery: the bird's dive no longer fizzles when its target stands beside a rock or ledge. It used to hang above the enemy until the dive timed out, and no mark was made.

## 0.7.6

- The Collector and Taskmaster now make sound, borrowed from the game's own effects: the bird's dive and its golden mark, the golden frenzy, a crab goalkeeper's kick, the capture circle's pulse, the altar's lure and a charmed mushroom. New setting CueVolume (0 = silent).

## 0.7.5
- The Collector's dive brakes and turns in when it overshoots, instead of circling a tough enemy until it gives up.
- Crab goalkeeper kicks are back to their tested strength.
- Golden frenzy (Taskmaster, Hunt): the gold circle under the wizard now turns and breathes, and gold ripples run out from under the wizard while it lasts.
- Golden frenzy buff icon with a timer above the health bar. With Trinkets 0.1.39 or newer it sits in the Trinkets buff row; without Trinkets, Arcane draws the same kind of icon itself.
- Petrified (Taskmaster): enemies coming out of stone animate again (they used to slide around frozen in their pose).

## 0.7.4

- Crab goalkeepers (Taskmaster, Push) are calmer: they wait 15 s after the objective starts, only kick a core while a player is near it (within 12 m), only from 4.5 m outside the zone (was 7), move slower (2.4 s per trip, was 1.6) and wait 3 s between kicks of the same core (was 1.2). The kick is a bit softer to match the shorter reach.

## 0.7.3

- Changelog wording cleaned up. No code changes.

## 0.7.2

- Performance: the Collector bird's wing flap no longer copies its whole mesh onto the game's heap every frame (that filled about 30 MB/s and made the game's garbage collector run far more often). Its glow tint is only set when it changes.
- Collector Mastery (Magpie): a health potion in reach now goes before any orb, also when the bird is already chasing orbs (it used to keep fetching orbs and leave the potion).
- Collector Mastery dive: the bird now also dives while it is out fetching with empty claws. Late in a run there are orbs everywhere and it was almost never idle, so the dive rarely happened.
- Taskmaster: the game's effect prefabs are indexed at mission start instead of in the middle of the first objective (a one-off 100+ ms hitch).

## 0.7.1

- Performance: no more whole-level searches during a run (they cost a dropped frame on slower hosts). Summons, turrets and health potions are tracked as the game spawns them, players come from the game's own player list, and the Enchantments screen is only looked for in the hub.
- Enchantments screen: on smaller or narrower screens the seventh column no longer runs under the details text. The grid shrinks just enough to fit, and refits when the window size changes.
- Crab goalkeepers: the kick now lands when the crab reaches the core (it used to fly off before the crab got there). The crabs scuttle out in little hops, crouch and lunge into the kick, scuttle back, and shuffle sideways while they wait. The gold kick burst is smaller and sits between crab and core.
- Co-op step 1 (not yet tested with two players). Why: the game runs every player's spells on every PC and only the host's copy really damages enemies; objectives run on the host. So a joined player's Long Shot, Minionmancer, Speed/Range levels and Taskmaster did nothing real.
- CoopSync (one Netcode named message "SpellBrigadeArcane.Run", client to host): a joined player tells the host this mission's Long Shot, Minionmancer %, per-spell Speed/Range and Taskmaster (levels and Mastery). A host without the mod never sees it.
- On the host: Long Shot scales that player's hits from their own wizard's position; Minionmancer levels scale their Summon and Turret hits; their Speed and Range go on the host's copy of their spells.
- Taskmaster for a friend's pick: the host runs the objective upgrades when ANY player has the Mastery, uses the highest level bonus, counts that player's hits (Hunt levels, Clean paint) like the owner's, and "owner nearby" checks (Capture, Collect) use their wizard when the host has no Taskmaster. The upgrades' extra visuals are still drawn on the host's PC only.
- Still on the player's own PC only: Bloodthirst stacks and Magpie's sure crits (popup only for a joined player).

## 0.7.0

- Collector Mastery, Magpie: the bird also fetches health potions, and every 12 s it dives onto the nearest elite or boss within 25 m and marks it for 5 s (a gold circle). Every hit you land on a marked enemy is a critical hit.
- Taskmaster is for sale in the seventh tier. Each level makes side objectives go faster (up to +25%): capture circles fill faster while you stand in them, altar sacrifices count for more, herded llamas walk faster, cores push harder, the sludge zone needs less cleaning and your hits on the hunt target count for more. Objectives with only a timer (items, statues, pillars) get that much more time instead.
- Taskmaster Mastery, Objective Upgrades: every side objective gets a helper.
  - Capture, circle pulse: a circle that is half full pulses every 3 s, hurting and knocking back enemies around it.
  - Sacrifice, altar lure: every 4 s the altar drags nearby enemies toward it on glowing tethers, in the altar's own colour.
  - Herding: charmed llamas follow 1.5x as fast and stay in the pen once they reach it (left to the Llama Pen mod when that is installed).
  - Push, crab goalkeepers: six crabs stand around the zone; when a core comes near it, the nearest one dashes out and kicks it in.
  - Collect, friendly mushrooms: the shy mushrooms that run away come to you instead, and spawn three times as often.
  - Hunt, golden frenzy: the hunt target gets a ring, and killing it gives you 15 s of +40% fire rate and +25% move speed, shown as a gold circle under you (every player with the upgrade gets it in co-op).
  - Petrified Enemies, stone wave: every statue you smash sends out a ring (7 m) that turns nearby enemies to stone for 3 s (bosses are immune).
  - Clean, paint with spells: your hits inside the sludge zone clean a splash of sludge.
  - Order, lightning fence + spare mistake: correct pillars are linked by lightning that zaps enemies, and the first wrong pillar of each Order event is forgiven (gold flash, the order keeps its progress and the fence stays). A second wrong pillar resets as usual and takes the fence down.
  - The game has no Nest objective yet (only its name), so its upgrade waits for it.
- Co-op: the upgrades run on the host for the host's own Taskmaster; a co-op client gets none of them.
- Test hotkeys (`[Debug] TestHotkeys`): Alt+1 to Alt+0 spawn a side objective with its upgrade on (host; a running objective is ended first): Alt+1 Herding, Alt+2 Push, Alt+3 Capture, Alt+4 Sacrifice, Alt+5 Collect, Alt+6 Nest, Alt+7 Hunt, Alt+8 Petrified Enemies, Alt+9 Clean, Alt+0 Order.

## 0.6.0

- New seventh tier, next to the sixth. It opens at 16 Masteries (the game's and the sixth tier's together) and its levels raise new stats only. This release sells two of its four enchantments: Collector and Gamble. Taskmaster and Minionmancer are shown as "coming soon".
- Collector: from its first level a bird flies out to XP orbs beyond your reach and brings them back. Each level makes those orbs worth more (up to +25%); it carries 1 orb per trip, 2 from level 3, 3 from level 5. It flies like a real bird (always forward, banking into turns, swooping down for orbs, pulling up early for rocks), grows in three stages and turns golden as it fills up, with the orb it carries in its claws. Its Mastery level is coming soon and can't be bought yet.
- Gamble: a slot machine on the level-up shop. Pull the lever right of the cards (or press G) and every offered stat card spins like a reel; the reels stop left to right and each card lands one rarity up or down. Win chances: 70% from Common, 50% from Rare, 35% from Epic, 25% on a Legendary. A Legendary that wins goes x1.5; a Common that loses becomes a dud worth nothing. A card the game has no higher (or lower) version of plays its top (bottom) rarity the same way. Each level gives 1 pull per mission (up to 5). Its Mastery, Loaded Dice: +15% on every win chance. Reel sounds, a jackpot coin shower and a summary line under the cards. New spells, infusions, variants and artifacts can't be gambled. `[General] GambleKey` changes the key, `[General] GambleVolume` the volume.
- For other mods: `SpellBrigadeArcane.GambleApi` (`CanGamble`, `PullsLeft`, `AddPull(source)`), e.g. a pickup that gives an extra pull.
- Own emblems for Collector and Gamble.
- Overkill was removed; gold spent on it is refunded when the mod loads.
- `[Debug] TestLevels` accepts the new names, e.g. `Collector=6`.

## 0.5.2

- Fix: the game's 1.3 update re-stamps its save, and the mod took that for a save reset and dropped the sixth tier. A changed stamp now only counts as a reset when the game's bought enchantment levels went down too. If you lost your sixth tier, copy `config/SpellBrigadeArcane/save.json.reset-<number>` over `save.json` with the game closed.

## 0.5.1

- New icon: transparent outside the badge.

## 0.5.0

- First release: a sixth tier on the Enchantments screen with Volley, Reach, Attunement and Alchemy, each with its own Mastery.
