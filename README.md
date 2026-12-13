# Fuck This Engine

Fixes engine-side behaviour that EFT ties to your character instead of the camera (SPT 4.1 mod).

## Features

- **Audio follows the free camera** (`2. Freecam`). While the camera is detached from your character (Fika free camera, spectating after death or extraction), sound occlusion and indoor/outdoor ambience use the room the camera is in, not the room your body is in, and your helmet or headset no longer muffles what you hear. Back in first person, everything returns to your character.
- **Room culling follows the free camera** (`2. Freecam`). While the camera is detached, building interiors, room lights and terrain that EFT switches on when you enter a building are switched for the camera's position, so flying into a building no longer shows it empty.

The camera counts as detached when your character is dead or the camera is more than 1.5 m from its head. This works with any free camera, not only Fika's.

## Fika

Client-local; works with and without Fika. The free-camera fixes target Fika's free camera and spectator mode but do not depend on Fika. Meaningless on a headless client (no camera or audio listener there).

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

Refuses while EscapeFromTarkov (or the SPT server from the same install) is running. Files are plainly overwritten (nothing is deleted or backed up). Server mods ship `config.defaults.json`; the mod creates `config.json` from it on first start, so your edits in `config.json` survive updates, and settings missing from it use the defaults. The install receipt goes to `artifacts/install-receipt.json`.

```powershell
.\scripts\Build.ps1 -Install
# or an explicit install:
.\scripts\Build.ps1 -Install -SptInstallPath $env:TARKOV_SPT_INSTALL
```

## License

MIT, see [LICENSE](LICENSE).
