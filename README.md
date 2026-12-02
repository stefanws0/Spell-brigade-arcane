# Arcane Row

A mod for The Spell Brigade that adds two tiers to the Enchantments screen, bought with your normal gold.

- Sixth tier (12 Masteries): Volley (faster projectiles), Reach (more range), Attunement (stronger elements) and
  Alchemy (better health potions), each with its own Mastery.
- Seventh tier (16 Masteries): Collector (a bird that fetches XP orbs), Gamble (a slot machine on the level-up shop)
  and Taskmaster (faster side objectives, each with its own helper). Minionmancer is shown as coming soon.

The mod keeps its own save file, so your game save stays untouched. What each enchantment does is in
[thunderstore/README.md](thunderstore/README.md).

## Building

You need the .NET SDK and the game with BepInExPack IL2CPP, started once so BepInEx has made its `interop` folder.
If you don't use r2modman's Default profile, copy `GamePaths.props.user.example` to `GamePaths.props.user` and set
`BepInExDir` to your BepInEx folder. Then, with the game closed:

```bash
dotnet build src/SpellBrigadeArcane -c Release -p:DeployToGame=true
```

Tests: `dotnet test tests/SpellBrigadeArcane.Tests`.

Package for Thunderstore / r2modman: `dotnet build src/SpellBrigadeArcane -c Release -t:Package` writes
`dist/SpellBrigadeArcane-<version>.zip`.
