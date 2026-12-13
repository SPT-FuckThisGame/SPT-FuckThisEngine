# Source notes

Game members this mod reflects on or patches. Verified against EFT 0.16.9.40743 (Assembly-CSharp MVID `cc2d80b0…`) on 2026-12-13. Obfuscated names are given with a stable anchor so a new build can re-resolve them. Game behaviour behind these choices is documented in `$TARKOV_KB` (spatial-audio listener room, trigger room culling).

## Freecam audio (`Freecam/ListenerRoomFollower.cs`)

| Member | Use | Notes |
|---|---|---|
| `SpatialAudioSystem._audioRoomStorage` (private field) | `FieldRefAccess` | Throws `MissingFieldException` at start-up when absent. |
| `AudioRoomStorage.list_3` / `list_4` (public) | listener indoor / outdoor room lists | Obfuscated @ 0.16.9.40743. Anchor: the lists read by `AudioRoomStorage.ListenerCurrentRoom`. Bound at compile time. |
| `AudioRoomStorage.AddListenerCurrentRoom(SpatialAudioRoom)` | skipping prefix while detached | Redirects the player's trigger enters to shadow lists. |
| `AudioRoomStorage.RemoveListenerCurrentRoom(SpatialAudioRoom)` | skipping prefix while detached | Same for trigger exits. |
| `AudioRoomStorage.FindActualCurrentRoom(ISpatialAudioRoom, Vector3)`, `CheckPositionInsideRoom`, `_outdoorAudioRooms`, `_validSpatialAudioRooms`, `_currentPlayerRoomTypeMask` | room lookup for the listener position, bookkeeping | Public. |
| `GlobalEventsController.CreateEvent<MyPlayerRoomChangedEvent>().Invoke(...)` | notifies the ambient subsystem | Mirrors `AddListenerCurrentRoom`. |
| `Player.UpdatePhonesReally()` | skipping prefix for the local player while detached | Keeps the helmet/headset template off the detached camera; `Player.UpdatePhones()` re-applies it on release. |
| `HeadphonesLocalTemplatesContainer.Default` via `DataProvider.TryGetData`, `BetterAudio.ApplyHeadphonesTemplate` | neutral hearing while detached | Public. |

## Freecam culling (`Freecam/CullingRoomFollower.cs`)

| Member | Use | Notes |
|---|---|---|
| `TriggerColliderSearcher._hoboCore` (private field) | `FieldRefAccess` | The core named `"HoboCore"` that searches `EWorldType.DisablerCullingObjectTriggers`. Throws `MissingFieldException` at start-up when absent. |
| `TriggerColliderSearcher.Core.OverrideTransformPosition`, `_boundsGetter`, `_collider`, `ManualUpdate(EWorldType, LayerMask)` | point the culling search at the camera; pump it while the player can't | Public. Never use the searcher-level `OverrideTransformPosition`: it moves every core. |
| `TriggerColliderSearcher.IsEnabled`, `_castLayerMask`, `Player.GetTriggerColliderSearcher()` | | Public. |
| `GameWorld.PlayersColliders` | capsule mapped back to the dead local player only for the duration of each pump | `DisablerCullingObjectBase.IsRightCollider` resolves the collider through it. |

Known limitation: `SwitcherCullingObject` decides exits from the body transform, so those few volumes may not follow the camera exactly.
