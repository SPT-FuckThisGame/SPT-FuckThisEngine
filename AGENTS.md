# Agent guide: Fuck This Engine

Read `skill://tarkov-modding` before any work in this repo. It holds the shared Tarkov/SPT conventions: environment variables, identity rules, build and package flow, runtime behaviour. For investigation also read `skill://tarkov-investigate`. When delegating, name these skills in the subagent's task context: subagents don't receive this file. This file holds only rules specific to this project; where it conflicts with the skill, this file wins.

## Project rules

- Free-camera features (`src/FuckThisEngine/Freecam/`) decide "detached" with `CameraDetachment` (player dead, or point of view not first person and camera > 1.5 m from the head; re-attach below 0.75 m). Keep them Fika-agnostic: no Fika reference.
- While detached they own game state and must hand it back on re-attach, raid teardown and plugin destroy: `ListenerRoomFollower` parks the player's listener-room trigger updates in shadow lists and restores them; `CullingRoomFollower` overrides only the HoboCore of the player's `TriggerColliderSearcher` (never the searcher-wide `OverrideTransformPosition`) and restores its bounds getter.
- Every gunshot fix in `src/FuckThisEngine/Gunshots/` is its own feature: its own `Plugin.TryStart`, its own `Gunshots` key (`SpatialAudioGuard` follows `General` / `Enabled` only), so one failing patch or one setting never takes the others down. Per shot they allocate nothing and read the private `WeaponSoundPlayer` fields through the cached refs in `WeaponSoundMembers`.
- Bank repair (`BankRepair`, `BankRecord`) changes the game's `SoundBank` data only at `WeaponSoundPlayer.Init` and on settings changes, never per shot. Every swapped `DistanceVarity` reference goes through the `BankRecord` journal, so switching `RepairBanks` off (or unloading the plugin) puts the game's original data back exactly. Rules depend on the slot a bank is found in (`Body`/`Tail`/`Doublet` vs the `*Silenced` slots), never on the bank's name; only R2 and R4 read clip names (`silenced`, `indoor`, `outdoor`). The registry and rules (`BankRegistry`, `BankRecord`) have no BepInEx or Harmony dependency: the editor fixture runs them on the game's weapon prefabs (`tests/fixtures/GunshotBankRepairFixture.cs`, `scripts/Run-Fixtures.ps1`, needs a running recomp editor and a Release build; results in `artifacts/test-output/`).
- Per-frame gunshot work must not sit in a base method that runs for every audio source (`BetterSource.UpdateSourceVolume`). `ReverbOcclusion` hooks `ReverbSuperSource.PlayScheduled`, which only gunshot queues use, and its `ReverbDonorPump` stays disabled while no gunshot reverb source is registered.
- `MuffleCrossEnvironment` is a postfix on `CombinedSpatialAudioOccluder.ApplyOcclusionToSource` only (player containers use the Combined occluder; both the recompute and the cached update path reach it). The player container is shared by voices, gear, steps and gunshots, so it decides per source (`source is ReverbSuperSource`, which only the Gunshots group uses) and never per container. It only lowers the low-pass target (through `AudioEQFilterBase.SetTargetLowPassSettings`) and `OcclusionVolumeFactor` after vanilla wrote them; it never touches `OcclusionEffect`, the mixer group choice, the high-pass or the cached parameters, so switching it off needs no restore step: the next vanilla update rewrites the targets.
- The sound probe owns the Harmony id `PluginInfo.Guid + ".probe"`. It is patched only while `Debug` / `SoundProbe` is on and unpatched when it goes off; keep every probe patch under that id so it costs nothing when off. The probe's `spatial` samples attach `SpatialProbeTap` components to a few audio sources; they are destroyed when the probe goes off.
- Terrain detail (`Rendering/TerrainDetail.cs`) sets the heightmap pixel error through the quality-level override (`QualitySettings.terrainQualityOverrides` / `terrainPixelError`), never per terrain, and writes the saved quality-level flags and value back when switched off or on plugin destroy.
- Reflected members and patch targets with their EFT build: `docs/source-notes.md`. Game facts: `$TARKOV_KB` notes on the spatial-audio listener room, trigger room culling and `audio/weapon-gunshot-distance-bands.md`.

## Persisted contracts

BepInEx config (`Settings.cs`), section / key:

- `General` / `Enabled`
- `Freecam` / `AudioFollowsCamera`
- `Freecam` / `CullingFollowsCamera`
- `Gunshots` / `RepairBanks`
- `Gunshots` / `RepairSilencedFarBands`
- `Gunshots` / `RepairSlotMixups`
- `Gunshots` / `AlignBurstTail`
- `Gunshots` / `FixLongRangeRelease`
- `Gunshots` / `OcclusionThroughTail`
- `Gunshots` / `OccludeReverb`
- `Gunshots` / `CrackEveryShot`
- `Gunshots` / `MuffleCrossEnvironment`
- `Gunshots` / `CrossEnvMinDistance`, `Gunshots` / `CrossEnvFarDistance`
- `Gunshots` / `CrossEnvLowpassNear`, `Gunshots` / `CrossEnvLowpassFar`
- `Gunshots` / `CrossEnvVolumeNear`, `Gunshots` / `CrossEnvVolumeFar`
- `Terrain` / `RefineHeightmap`, `Terrain` / `HeightmapPixelError`
- `Debug` / `Logging`, `Debug` / `LoggingHotkey`, `Debug` / `SoundProbe`
