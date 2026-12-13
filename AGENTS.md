# Agent guide: Fuck This Engine

Read `skill://tarkov-modding` before any work in this repo. It holds the shared Tarkov/SPT conventions: environment variables, identity rules, build and package flow, runtime behaviour. For investigation also read `skill://tarkov-investigate`. When delegating, name these skills in the subagent's task context: subagents don't receive this file. This file holds only rules specific to this project; where it conflicts with the skill, this file wins.

## Project rules

- Free-camera features (`src/FuckThisEngine/Freecam/`) decide "detached" with `CameraDetachment` (player dead, or camera > 1.5 m from the head; re-attach below 0.75 m). Keep them Fika-agnostic: no Fika reference.
- While detached they own game state and must hand it back on re-attach, raid teardown and plugin destroy: `ListenerRoomFollower` parks the player's listener-room trigger updates in shadow lists and restores them; `CullingRoomFollower` overrides only the HoboCore of the player's `TriggerColliderSearcher` (never the searcher-wide `OverrideTransformPosition`) and restores its bounds getter.
- Reflected members and patch targets with their EFT build: `docs/source-notes.md`. Game facts: `$TARKOV_KB` notes on the spatial-audio listener room and trigger room culling.

## Persisted contracts

BepInEx config (`Settings.cs`), section / key:

- `General` / `Enabled`
- `Freecam` / `AudioFollowsCamera`
- `Freecam` / `CullingFollowsCamera`
- `Debug` / `Logging`, `Debug` / `LoggingHotkey`
