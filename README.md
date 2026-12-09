<div align="center">

<pre>
┌───────────────────────────────┐
│   ▼  B1              SUBLEVEL │
├───────────────┬───────────────┤
│               │               │
│               │               │
│             ◀ │ ▶             │
│               │               │
│               │               │
└───────────────┴───────────────┘
   doors open in  3 . . 2 . . 1
</pre>

**A battle royale where nobody jumps out of a plane.<br>You take the elevator.**

[![Unity](https://img.shields.io/badge/Unity-6000.3_LTS-222?logo=unity)](https://unity.com/releases/editor/archive)
[![Render](https://img.shields.io/badge/render-URP_17.3-555)](#how-its-made-the-weird-part)
[![Netcode](https://img.shields.io/badge/net-Fish--Net_4.7-1f6feb)](https://github.com/FirstGearGames/FishNet)
[![Platforms](https://img.shields.io/badge/platform-macOS%20%7C%20Windows-lightgrey)](#status)
[![Status](https://img.shields.io/badge/status-closed%20test-orange)](#status)
[![Last commit](https://img.shields.io/github/last-commit/junans0boi/sublevel)](https://github.com/junans0boi/sublevel/commits/main)

**English** · [한국어](README.ko.md)

</div>

<p align="center">
  <img src="docs/tracks/map_mood_captures/after_air_wide.jpg" width="860" alt="The island from above">
</p>

## What is this

SUBLEVEL is a PC battle royale for macOS and Windows, built in Unity. 80 players a match, solo or squads of four.

There's no drop. The server packs everyone into elevators scattered around an island and sends each car to a random region. The doors open, you get six seconds of spawn protection, and after that you're on your own.

The island has six regions. Five of them shut down, one after another. Some fill with gas from the ground up. Some get shelled. The sixth is where the match ends, and at the start nobody knows which one it is.

If you've played a battle royale before, here's the diff:

```diff
- jump out of a plane, pick a spot
+ ride an elevator, the server picks the spot

- a circle shrinks toward a random point
+ regions shut one at a time: gas rises in some, shells land on others
+ the final region is hidden at the start

- the zone is coming, run
+ or find a rare key, call a lift, ride out to a region that's still safe
+ (two rides per team, and anyone can hop in with you. anyone.)

- dead squadmate stays dead
+ they drop a chip. carry it to a lift and they're back
```

A match should take 20 to 25 minutes. The full rules are in [`docs/SPEC.md`](docs/SPEC.md), and the numbers keep moving after every playtest.

## Status

Not released, and there's no public download. Closed test builds go out to signed-in testers through a launcher. Latest tag is `v0.3.5`. Things still break every week.

## Screenshots

All of these are real in-game captures from Unity. None of them are AI-generated.

| | |
|---|---|
| ![Squad lobby](docs/bible/img/ui/iter7_lobby_squad_1920x1080_after.png) | ![Eye level](docs/tracks/map_mood_captures/after_eye2.jpg) |
| The squad lobby. You wait inside the elevator. The lobby *is* the elevator. | Ground level, somewhere between a forest and a town. |
| ![Rain](docs/diary/img/ep03/rain_day.png) | ![Bungee tower](docs/diary/img/ep09/pov_008_02.00.png) |
| Rain. The HUD is Korean only for now. | The pre-match waiting island has a bungee tower. |
| ![Ragdoll](docs/diary/img/ep08/w1_shot_blood_ragdoll.png) | ![Race circuit](docs/diary/img/ep09/race_main_straight.jpg) |
| The ragdoll gets pushed by whatever hit killed it. | There's also a 543 m race circuit on the waiting island. Scope creep, but it's a good track. |
| ![Brick before and after](docs/diary/img/ep05/building_brick_before_after.jpg) | ![80 combatants](docs/diary/img/ep10/perf80_worst_gear_gun.png) |
| Brick, before and after. Most of the git log looks like this. | The perf test: 80 combatants in full gear in one spot. It runs before every merge. |

## A match, roughly

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Lobby
    Lobby --> Elevator: matched
    Elevator --> Loot: doors open, 6 s shield
    Loot --> Fight
    Fight --> Loot
    Loot --> KeyRide: found a key
    KeyRide --> Loot: arrive in a safe region
    Fight --> Down: knocked
    Down --> Loot: teammate transfuses you
    Down --> Chip: bled out (squads)
    Chip --> Elevator: teammate carries your chip to a lift
    Fight --> Winner: last one standing
    Winner --> [*]
```

## What's in it

- **Movement**: third and first person, aim down sights, Q/E lean, crouch, prone, jump, ledge hang, swimming
- **Guns**: pistols, SMGs, ARs, DMRs, bolt-action snipers, shotguns. Every name is made up. 8 optics, semi and full auto, projectile ballistics, headshots, recoil, stopping power. Also melee, frag and smoke grenades
- **Staying alive**: helmets and vests in three tiers, backpack capacity, heals, knockdowns and transfusion revives, fall damage
- **Vehicles**: cars, a sports car, motorcycles. They run on fuel
- **The match**: region warnings and shutdowns, key elevators, squad chip revive, kill feed, spectating, results screen
- **Bots**: server-side AI that moves, loots, fights, takes cover, heals and uses keys. Several difficulty levels. Bots fill the match when there aren't enough humans
- **Multiplayer**: server-authoritative on Fish-Net, dedicated server builds, lag compensation, a pre-match waiting island
- **UI**: Korean for now. Solo and squad lobby, 15 characters, training range, settings, minimap and full map, inventory, credits

Progress is tracked in [`docs/PROGRESS.md`](docs/PROGRESS.md). Every decision is in [`docs/DECISIONS.md`](docs/DECISIONS.md).

## How it's made (the weird part)

Nobody has to open the Unity Editor. Everything runs headless with `-batchmode`.

- **Scenes, prefabs, materials and the island are all generated by Editor scripts** in [`Assets/_Project/Editor/`](Assets/_Project/Editor). If a scene is wrong, the fix goes into the builder, never into the scene.
- **Most of the code is written by Claude Code agents.** I decide what the game is, play it, and file one-line complaints. "The sniper fires like a DMR" turned into ADR-488, and snipers are bolt-action now.
- **Every rule change is an ADR.** When code and [`docs/SPEC.md`](docs/SPEC.md) disagree, the SPEC wins unless there's an ADR saying otherwise.
- **The perf budget blocks merges.** See [`docs/PERF_BUDGET.md`](docs/PERF_BUDGET.md). The 80-combatant screenshot above is that test.
- **Up to three Unity instances build and test at once**, each in its own git worktree, with lock files so they don't step on each other.
- **AI-generated art and audio are banned from builds.** Every outside asset gets a line in [`docs/ASSET_LEDGER.md`](docs/ASSET_LEDGER.md) with its source, license and date. No line, no commit.

Every Unity job goes through one wrapper:

```bash
tools/unity.sh test editmode            # → Logs/test-editmode.xml
tools/unity.sh test playmode            # → Logs/test-playmode.xml
tools/unity.sh build mac                # → Build/mac/Sublevel.app
tools/unity.sh build win                # → Build/win/Sublevel.exe
tools/unity.sh build server             # dedicated server (macOS); server-win for Windows
tools/unity.sh run <Class.Method>       # run any Editor script, e.g. CharacterImport.SyncStaging
```

## Numbers

As of December 2026.

| | |
|---|---|
| First commit | 2026-11-12 |
| Commits | 825 |
| Latest ADR | ADR-563 |
| C# under `Assets/_Project` | 166,757 lines |
| Test methods (EditMode + PlayMode) | about 2,000 |
| Markdown docs | 232 |
| Island | 2.4 × 2.0 km, 6 regions, 17 towns, about 400 buildings |
| Elevators | 20 stations × 3 cars |
| Hand-edited scenes | 0 |

## Building it yourself

You need:

- macOS (Apple Silicon recommended), Unity Hub and Unity **6000.3.x** with the Mac and Windows IL2CPP build modules
- `git-lfs`. Images, models and scenes live in LFS, so run `git lfs install` before you clone
- The full environment setup is in [`docs/SETUP.md`](docs/SETUP.md). Every command is in [`docs/UNITY_CLI.md`](docs/UNITY_CLI.md)

`tools/unity.sh` picks the newest installed 6000.3.x on its own. Set `UNITY_PATH` to override it.

More:

- Release packaging (zip + sha256 + manifest): [`tools/release.sh`](tools/release.sh), steps in [`docs/RELEASE.md`](docs/RELEASE.md)
- Dedicated server: [`docs/DEDICATED_SERVER.md`](docs/DEDICATED_SERVER.md), [`docs/DEPLOY_GAME_SERVER.md`](docs/DEPLOY_GAME_SERVER.md)

### Where are the characters?

Not in this repo, on purpose. Mixamo's terms don't allow redistributing the source FBX files, so only `.meta` files and prefabs are committed ([ADR-192, ADR-228](docs/DECISIONS.md)). On my machine, `CharacterImport.SyncStaging` restores them from a local `AssetStaging/` folder.

That means a fresh clone can't build the full 15-character roster. Everything else builds.

## Layout

```
Assets/_Project/
  Scripts/Core/      pure rules: damage, ballistics, gas, bot decisions, world gen. EditMode-tested
  Scripts/Gameplay/  MonoBehaviours: rendering, audio, HUD, input
  Scripts/Net/       Fish-Net: combatants, match, lobby, waiting island
  Scripts/AI/        server-side bots
  Editor/            builders that generate scenes, prefabs, the world and characters; BuildScript
  Tests/             EditMode / PlayMode
  Scenes/            Bootstrap, MainMenu, World, TrainingRange, TestBox (all generated)
docs/                spec and game bible, decisions, progress, asset ledger, release and deploy docs
tools/               unity.sh, release.sh, perf, audio and map helpers
placeholder/         temporary assets, deleted before release
```

## Related repos

| Repo | What | Visibility |
|---|---|---|
| `junans0boi/sublevel` (this one) | Game client and dedicated server (Unity) | public |
| `junans0boi/sublevel-web` | Website (static Next.js) and deploy scripts | private |
| `junans0boi/sublevel-backend` | Accounts (Google sign-in), nicknames, match results, friends, parties, matchmaking, launcher downloads | private |
| `junans0boi/sublevel-launcher` | Desktop launcher (Tauri 2): sign in, download, verify, install, launch | private |

How they talk: sign in on the site or launcher → the backend hands out a session and a game token → the launcher downloads the game zip from a signed URL and checks its sha256 → the game uses the token to queue and join a game server → the game server reports the result back to the backend.

## FAQ

**Is this a clone of some other battle royale?**
It's a battle royale, so it shares the genre's bones: loot, fight, the map closes in, one team is left. The spawn, the zone and the revive work differently (see the diff up top). Every name, place, weapon and vehicle in the game is original. No real brands.

**Did an AI make this?**
The code, mostly, yes. Claude Code agents running headless. Design calls, playtesting and the "this feels wrong" reports come from me. The art and audio are CC0 and CC BY work by real people (credited below) or synthesized in code. AI-generated art isn't allowed in builds.

**Can I play it?**
Not yet. When there's a public build, it'll show up on the [website](https://sublevel.steady2vivid.kro.kr) first.

**Why Unity and not Godot?**
Godot 4 was the backup plan in case Unity couldn't be driven entirely from the command line. It could, so here we are.

**Where's the devlog?**
[`docs/diary/`](docs/diary/), in Korean. It covers how 760 commits piled up in eleven days and what went wrong along the way.

## License and credits

**Code**: no open source license yet. Unless noted otherwise, all rights belong to STEADY TO VIVID STUDIO.

**Assets**: every outside asset is logged with its source, license and changes in [`docs/ASSET_LEDGER.md`](docs/ASSET_LEDGER.md). What's allowed is in [`docs/LICENSE_POLICY.md`](docs/LICENSE_POLICY.md).

| Source | License | Used for |
|---|---|---|
| [ambientCG](https://ambientcg.com), [Poly Haven](https://polyhaven.com) | CC0 | Terrain and building materials, sky HDRIs |
| [Quaternius](https://quaternius.com) (Universal Base Characters, Animation Library, Ultimate Guns and more), some [Poly Pizza](https://poly.pizza) models | CC0 | 2 characters, unarmed animations, guns and props |
| Most [Freesound](https://freesound.org) recordings, [OpenGameArt](https://opengameart.org), [Kenney](https://kenney.nl) | CC0 | Gunshots, footsteps, ambience |
| Mixamo (Adobe) | Mixamo terms (OK in games, no redistributing the source files) | 13 characters, rifle and locomotion animations. Source files are never shipped or committed |
| Noto Sans KR | SIL Open Font License 1.1 | UI font |
| Fish-Net | Developer's license (free, royalty-free) | Networking |
| Unity packages (URP, Input System, Cinemachine, Test Framework) | Unity Companion License | Engine packages |
| Made in-house | STEADY TO VIVID STUDIO | UI icons, sound effects and ambience synthesized in code, the generated world and buildings |

### Credits (CC BY)

These assets are used under CC BY. The same list appears on the in-game **Credits** screen ([`Credits.cs`](Assets/_Project/Scripts/Core/Credits.cs)).

| Work | Author | License | Used for |
|---|---|---|---|
| [Fairheaven LT '80 - Low Poly Model](https://sketchfab.com/3d-models/fairheaven-lt-80-low-poly-model-e2678da920cc4be68dbc193727919ffb) | DanielZhabotinsky | CC BY 4.0 | Car (sedan) |
| [Fairheaven SW '84 - Low Poly Model](https://sketchfab.com/3d-models/fairheaven-sw-84-low-poly-model-aa0becb6e854422596cac6b21bf79787) | DanielZhabotinsky | CC BY 4.0 | Car (wagon) |
| [Lightbody Lifted '85 - Low Poly Model](https://sketchfab.com/3d-models/lightbody-lifted-85-low-poly-model-67beae18c3d24be68f9c8f0ec382d8e3) | DanielZhabotinsky | CC BY 4.0 | Car (pickup) |
| [Shvan '92 - Low Poly Model](https://sketchfab.com/3d-models/shvan-92-low-poly-model-09d718c9cf72401b8534d265a06a803f) | DanielZhabotinsky | CC BY 4.0 | Car (van) |
| [Fictional supercar - V12 Goblin](https://sketchfab.com/3d-models/fictional-supercar-v12-goblin-0a20e49ad5774d778567cb5c3f345786) | ollitei | CC BY 4.0 (modified) | Sports car |
| [Mid poly dirt bike](https://sketchfab.com/3d-models/mid-poly-dirt-bike-3009c80ec6cc47fcaad27cf96f2a0822) | danilloribeiro | CC BY 4.0 | Motorcycle (off-road) |
| [Motorcycle](https://sketchfab.com/3d-models/motorcycle-38404e2077ca4b209cd2f1db30541b94) | animanyarty | CC BY 4.0 | Motorcycle (road) |
| [Generic passenger car pack](https://sketchfab.com/3d-models/generic-passenger-car-pack-20f9af9b8a404d5cb022ac6fe87f21f5) | comrade1280 | CC BY 4.0 | Parked and wrecked car props |
| [Glock19_reload](https://freesound.org/s/100804/) | Fr3yr | CC BY 3.0 (modified) | Pistol reload sound |

License texts: [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/).

---

<p align="center">
© STEADY TO VIVID STUDIO · bugs and ideas go to <a href="https://github.com/junans0boi/sublevel/issues">Issues</a><br>
<sub>going down.</sub>
</p>
