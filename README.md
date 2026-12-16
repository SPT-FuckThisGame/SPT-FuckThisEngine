# Fuck This Engine

Fixes engine-side behaviour in EFT: things it ties to your character instead of the camera, and defects in the gunshot audio (SPT 4.1 mod).

## Features

- **Audio follows the free camera** (`2. Freecam`). While the camera is detached from your character (Fika free camera, spectating after death or extraction), sound occlusion, the indoor/outdoor mix (for example rain outside while the camera is indoors) and ambience use where the camera is, not where your body is. Helmet and face-cover muffling is dropped; a worn headset keeps working. Back in first person, everything returns to your character.
- **Room culling follows the free camera** (`2. Freecam`). While the camera is detached, building interiors, room lights and terrain that EFT switches on when you enter a building are switched for the camera's position, so flying into a building no longer shows it empty.

The camera counts as detached when your character is dead, or when the view is no longer first person and the camera is more than 1.5 m from its head. This works with any free camera, not only Fika's.

- **Gunshot sound repair** (`3. Gunshots`). EFT's gunshot sound data has gaps: most weapons have no sound for one of their distance bands, so shots are cut short or go silent beyond 100 m (indoors for many weapons), one RPK-16 indoor tail is the wrong clip, the suppressed AK-74M plays an unsuppressed close tail, and the AKS-74U and the suppressed HK 416 play an indoor recording at an outdoor distance. These are fixed in memory when the weapon sounds load, and everything is put back exactly when you switch the setting off. Suppressed weapons get their missing far sounds too (vanilla suppressed shots are silent beyond 100 m); "Also repair suppressed far sounds" and "Repair indoor and outdoor mix-ups" switch those parts off separately. The AGS-30 and the UTES have no indoor recordings and keep their outdoor ones indoors, and the MP-18's body sound is a suppressed recording; those are left as they are. The tail after a held full-auto burst now starts on the beat of the loop that is playing (vanilla timed it from a stored length that is wrong for the M60, the AK-74 family, the suppressed MP9 and the suppressed Glock 17/18C; "Start the burst tail on the playing loop's beat").
- **Far single shots keep their tail** (`3. Gunshots`). Single-shot weapons heard from more than about 340 m away had their sound released before it arrived, cutting off its end; it now plays out. Shots of another player's weapon are also no longer lost when the game's spatial audio system is not ready yet.
- **Gunshots stay muffled behind walls** (`3. Gunshots`). A shot heard through a wall or door was only muffled for its first moments; the long tail then played at whatever muffling it had when that moment ended. The muffling now follows the sound until it has played out. The reverb layer of other characters' shots also ignored walls and stayed at full volume while the direct sound was muffled; it now follows the direct sound (only while the game plays that reverb layer).
- **Bullet crack on every shot** (`3. Gunshots`). In vanilla only the first round of a held full-auto burst fired by someone else makes the supersonic crack as it passes you; every round now does.
- **Far gunshots between indoors and outdoors are muffled** (`3. Gunshots`). A shot fired inside a building and heard from outside (or the other way round) from far away was barely muffled in vanilla, because the game's room data puts every room of a big building only a door or two from the outdoors: a shooter in the Interchange mall 150 to 590 m away sounded almost as if he were in the open. For such gunshots (and only gunshots) the volume is now capped and the low-pass cutoff closes with distance, on top of the game's own muffling; it never makes a shot louder or brighter. Tuning, all in `3. Gunshots`: the distance where it starts (100 m), the distance of full muffling (400 m), the cutoff at both distances (6000 Hz and 2500 Hz, interpolated by frequency ratio) and the volume ceiling at both distances (0.6 and 0.3, interpolated by ratio like the cutoff). A change applies at each shot's next occlusion update, and switching the feature off returns the shots to the game's own values at that update.

- **The ground stops reshaping as you walk** (`4. Terrain`). The outdoor maps draw their terrain with a coarse level of detail (Unity's pixel error 15 on Woods, 20 on Reserve, 30 on Customs, 40 on Shoreline and Lighthouse; Unity's own default is 5) that only switches to a finer one close to you, so hills, ditches and bumps visibly change shape as you move. The ground is now drawn with a pixel error of 3 (tunable from 1 to 40), at some GPU cost on outdoor maps. Switching it off gives the game its own values back immediately.

## Sound probe

`9. Debug` > "Sound probe" (advanced, off by default) writes rate-limited `[probe]` lines to `BepInEx/LogOutput.log`: how each shot was handled, what ended a held burst (with stack traces of the first hits), the clips the distance bands picked (with the clips' formats and whether they were loaded when first used), how the occlusion release was extended, the bullet cracks, the reverb sources and the mixer values the headset templates write. For shots of other players that are far away or come from the other indoor/outdoor environment (plus a few near ones) it also writes `room` lines: the shooter's and your audio room, the occlusion and isolation values, the filter cutoffs on the source and the mixer group, read when the shot starts and again when it ends, and what the cross-environment muffle clamped (`crossEnvClamp`, the ceilings and the values the game had set). It also writes a few `spatial` lines that measure whether other players' stereo gear sounds and mono footsteps are placed in 3D by the spatializer: the level difference and correlation of the sampled source's left and right output against its direction from you (this briefly adds a script filter to a few audio sources). It also states which of the fixes above are active. The probe is only patched in while the setting is on and costs some performance then; it is capped per raid so it cannot flood the log.

## Fika

Client-local; works with and without Fika. The free-camera fixes target Fika's free camera and spectator mode but do not depend on Fika. The gunshot fixes change the sounds this client plays for every weapon, yours, bots' and other players'. Meaningless on a headless client (no camera or audio listener there).

## Data locations

- Shipped files: `BepInEx/plugins/FuckThisEngine/` (never written to at runtime).
- Settings: `BepInEx/config/com.rootdarkarchon.fuckthisengine.cfg`.
- Mutable data: `BepInEx/cache/FuckThisEngine/` (cache files directly in it; state, captures, benchmarks, dumps, logs in `<kind>/` subfolders), created on first use and never pruned.

## Build

The SPT install is read from the `TARKOV_SPT_INSTALL` environment variable; override it with `-p:SptInstallPath=...` (dotnet) or `-SptInstallPath` (Build.ps1).

```powershell
dotnet build FuckThisEngine.slnx -c Release
```

## Package

Builds, stages the payload, zips it to `artifacts/release/` and writes a `.receipt.json` next to the zip. Nothing is installed.

```powershell
.\scripts\Build.ps1
```

## Install

Client parts need EscapeFromTarkov closed; server parts need the SPT server of the same install stopped and started again afterwards (the server loads mods only at start). The server may keep running for a client-only install, and the game may stay open, outside a raid, for a server-only install. Files are plainly overwritten (nothing is deleted or backed up). Server mods ship `config.defaults.json`; the mod creates `config.json` from it on first start, so your edits in `config.json` survive updates, and settings missing from it use the defaults. The install receipt goes to `artifacts/install-receipt.json`.

```powershell
.\scripts\Build.ps1 -Install
# or an explicit install:
.\scripts\Build.ps1 -Install -SptInstallPath $env:TARKOV_SPT_INSTALL
```

## License

MIT, see [LICENSE](LICENSE).
