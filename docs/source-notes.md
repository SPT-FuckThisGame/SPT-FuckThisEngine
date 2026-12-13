# Source notes

Game members this mod reflects on or patches. Verified against EFT 0.16.9.40743 (Assembly-CSharp MVID `cc2d80b0…`) on 2026-12-13. Obfuscated names are given with a stable anchor so a new build can re-resolve them. Game behaviour behind these choices is documented in `$TARKOV_KB` (spatial-audio listener room, trigger room culling, `audio/weapon-gunshot-distance-bands.md`). Tokens are Assembly-CSharp metadata tokens (`06…:M` method, `04…:F` field, `02…:T` type) at this build.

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
| `HeadphonesLocalTemplatesContainer.Default` via `DataProvider.TryGetData`, `BetterAudio.ApplyHeadphonesTemplate`, `Headphones.Template` | detached hearing: worn headset kept, helmet/face-cover deafness dropped | Public. Headset lookup mirrors `UpdatePhonesReally` (earpiece, else headphones inside the headwear). |
| `EnvironmentManager.SetTriggerForPlayer(IPlayer, IndoorTrigger)` (override) | skipping prefix for the local player while detached (`Freecam/ListenerEnvironment.cs`) | Its local-player branch sets `Environment`, exposure, `InBunker` and `BetterAudio.TransitToEnvironment` (indoor/outdoor mixer snapshot). |
| `EnvironmentManager.TryFindTriggerByPos(Vector3)`, `UpdateEnvironmentForPlayer(IPlayer)`, `EnvironmentManager.Instance` | camera environment while detached; body environment on release | Public. |

## Freecam culling (`Freecam/CullingRoomFollower.cs`)

| Member | Use | Notes |
|---|---|---|
| `TriggerColliderSearcher._hoboCore` (private field) | `FieldRefAccess` | The core named `"HoboCore"` that searches `EWorldType.DisablerCullingObjectTriggers`. Throws `MissingFieldException` at start-up when absent. |
| `TriggerColliderSearcher.Core.OverrideTransformPosition`, `_boundsGetter`, `_collider`, `ManualUpdate(EWorldType, LayerMask)` | point the culling search at the camera; pump it while the player can't | Public. Never use the searcher-level `OverrideTransformPosition`: it moves every core. |
| `TriggerColliderSearcher.IsEnabled`, `_castLayerMask`, `Player.GetTriggerColliderSearcher()` | | Public. |
| `GameWorld.PlayersColliders` | capsule mapped back to the dead local player only for the duration of each pump | `DisablerCullingObjectBase.IsRightCollider` resolves the collider through it. |

Known limitation: `SwitcherCullingObject` decides exits from the body transform, so those few volumes may not follow the camera exactly.

## Gunshot bank repair (`Gunshots/BankRepair.cs`, `Gunshots/BankRecord.cs`)

Data-only: nothing runs per shot. `SoundBank.PickClipsByDistance` reads three clip groups (close, mid, far) per environment and never falls back to a neighbouring group, so an empty group is a null clip (silence or a hard cut).

| Member | Use | Notes |
|---|---|---|
| `WeaponSoundPlayer.Init(BifacialTransform)` `06003F46:M` | postfix: registers the banks of the new player and repairs the unseen ones | Override of `BaseSoundPlayer.Init(BifacialTransform)`; anchor: the override that subscribes `playersBridge.BreakLoop += OnBreakLoop` for auto weapons. Patched by name plus parameter type. |
| `WeaponSoundPlayer.Body` `04003385`, `Tail` `04003386`, `Doublet` `04003387`, `BodySilenced` `04003388`, `TailSilenced` `04003389`, `DoubletSilenced` `0400338A` (public fields) | slot classification and partner pairing (`BodySilenced`↔`Body`, …) | `FireBullet`/`StopFiringLoop` pick `IsSilenced ? XSilenced : X`. |
| `WeaponSoundPlayer.set_IsSilenced` `06003F40:M` | read only (not patched) | The only writer of the silenced slots: copies `Body`/`Tail` into null `BodySilenced`/`TailSilenced` (never `Doublet`). It creates no new bank object, so every pickable bank is already registered by `Init`; a bank found in an unsilenced slot is classified unsilenced even when a silenced slot aliases it. |
| `SoundBank` `0200122E:T` (`EFT`, ScriptableObject): `BlendOptions` `04007B1A`, `Environments` `04007B19`, `HasEnvironment` `04007B15` | rules apply only when `BlendOptions != null` (otherwise only group 0 is used), to environment 0, or to all when `HasEnvironment` | Public fields. |
| `EnvironmentVariety.Clips` `DistanceVarity[3]` (`0200122F:T`), `DistanceVarity.Clips` `AudioClip[]` (`02001230:T`) | the swapped reference lives in `EnvironmentVariety.Clips[k]`; the journal stores that array, the index and the original reference | Public fields; no array content and no clip is edited. |

Rules (by slot, never by bank name): R1 an empty mid/far group takes the nearer group (silenced-only banks only with `RepairSilencedFarBands`); R2 in an unsilenced bank a mid/far group holding a clip named `*silenced*` takes the nearer group when that one has none; R3 in a silenced-only bank a close group holding a clip of the paired unsilenced bank's close group (reference-equal, name without `silenc`) takes the mid group. Banks are found by `GetInstanceID()`: a reloaded asset is a new instance and is repaired again. Switching the settings restores everything from the journal (newest first) and repairs again.

Known benign effect: when R1 makes the far group of an outdoor (environment 0) bank the same object as its mid group, `SoundBank.Balance` `06009351:M` (outdoor lookups only) finds a far-band clip in the mid group and uses the 5-30 m crossfade for a 55-100 m blend. Both groups hold the same clips there, so only the shape of an equal-power crossfade between identical material changes.

## Gunshot long-range release (`Gunshots/LongRangeRelease.cs`, `Gunshots/WeaponSoundMembers.cs`)

| Member | Use | Notes |
|---|---|---|
| `WeaponSoundPlayer.FireBullet(Ammo, Vector3, Vector3, float pitchMult, bool malfunctioned, bool multiShot, bool burstOf2Start)` `06003F51:M` | prefix remembers `_releaseOcclusionCoroutine`; postfix adds `_delay` to `_releaseTime` when a single-shot weapon's shot reached the played path | Single-shot (`Non_auto`) path sets `_releaseTime = _startFire + clip + 1.0` without the travel delay `distance / 340.29` the sample is scheduled with. The played path calls `ReleaseOcclusion` (new `Coroutine`); the early returns never do. A `_startFire` comparison cannot tell two shots of one audio-clock tick apart (a doublet fires both barrels in one frame). Added delay (`LongRangeRelease.DelayToAdd`, shared with the occlusion extension) is skipped above 10 s (bogus `float.MaxValue` distance without a camera). |
| `WeaponSoundPlayer._releaseTime` `04003392:F` (double), `_delay` `04003398:F` (float), `_releaseOcclusionCoroutine` `0400339B:F` (`Coroutine`), `_startFire` `04003397:F` (double), `_isFiring` `0400338E:F` (bool), `_queue` `0400338D:F` (`SuperBetterAudioQueue`) | `FieldRefAccess`, resolved and validated in `WeaponSoundMembers` | Private. A missing or retyped field throws `MissingFieldException` at start-up. |
| `WeaponSoundPlayer.IsAutoWeapon` `170009E7:P` | public getter, `!Non_auto` | |

## Gunshot spatial audio guard (`Gunshots/SpatialAudioGuard.cs`)

| Member | Use | Notes |
|---|---|---|
| `WeaponSoundPlayer.UpdateMixerGroup()` `06003F4F:M` | skipping prefix, only while `MonoBehaviourSingleton<SpatialAudioSystem>` is not instantiated | For a non-first-person shooter the original dereferences `MonoBehaviourSingleton<SpatialAudioSystem>.Instance` (null until created; `Comfort.Common.Singleton<T>.Instance` is a plain field read) with no `Instantiated` check, and `FireBullet` calls it before `Enqueue`, so the NRE drops the shot. |
| `MonoBehaviourSingleton<T>.Instantiated` `Singleton<T>.Instantiated` | public | |

## Gunshot occlusion through tail (`Gunshots/OcclusionThroughTail.cs`)

| Member | Use | Notes |
|---|---|---|
| `WeaponSoundPlayer.ReleaseOcclusion(float endTime = 0)` `06003F52:M` | prefix with `ref float endTime`: raised to `min(_releaseTime + DelayToAdd - dsp, 15 s)` when that is larger | Public. Body: `StopSoundCoroutine()` `06003F55:M`, then `StartCoroutine(ReleaseOcclusionCoroutine(endTime))`. Callers (`find_callers`, all in `WeaponSoundPlayer`): `FireBullet` single-shot path (call offset 587; `endTime = _occlusionReleaseTime = clip / _pitch / 6`; `_releaseTime` is assigned before the call but the long-range release postfix adds `_delay` after it, hence `LongRangeRelease.DelayToAdd` in the prefix), `FireBullet` inline tail block (offset 933; `_releaseTime = _startPlayingTime + tail / _pitch` assigned right before, `_occlusionReleaseTime = _delay + BeatLn / _pitch`), `StopFiringLoop` `06003F5A:M` (offset 291; `_releaseTime` and `_occlusionReleaseTime = _delay + beats * BeatLn / _pitch` assigned right before). |
| `WeaponSoundPlayer.ReleaseOcclusionCoroutine` `06003F53:M`, `EnableSourceOcclusion(bool)` `06003F56:M`, `_occlusionReleaseTime` `04003393:F` | read only | The coroutine is `yield return new WaitForSeconds(endTime)` (scaled time; the time scale is 1 in a raid), then `EnableSourceOcclusion(_isFiring)`: for a non-first-person shooter `_queue?.AudioSources[0..1].IncludeInOcclusionProcess(value)`. |
| `BetterSource.IncludeInOcclusionProcess` `06003C65:M`, `SetOcclusionVolumeFactor` `06003C66:M`, `ManualUpdate` `06003C8C:M`, `UpdateSourceVolume` `06003C7D:M` / `SuperSource.UpdateSourceVolume` `06003D2F:M` | read only: why the occlusion froze | `SetOcclusionVolumeFactor` ignores the value unless `IncludedInOcclusionProcess`; `ManualUpdate` calls `UpdateSourceVolume(10 * deltaTime)` only while `UpdateVolume && IncludedInOcclusionProcess && !_forceStereo`. Not included: volume and the occlusion filters stay as they were. |
| `BetterSource.Release` `06003C69:M`, `ResetOcclusion` `06003C68:M`, `WeaponSoundPlayer.Release` `06003F4E:M`, `Update` `06003F47:M` | read only: releasing while still included is safe | `Release` calls `IncludeInOcclusionProcess(true)` and `ResetOcclusion()` (factor 1, filters reset) before a source is handed out again. `WeaponSoundPlayer.Update` releases the queue when `!_isFiring && dsp > _releaseTime`; `Release` also stops the occlusion coroutine; `OnDisable`/`OnDestroy` release with a delay, and a disabled object's coroutines stop anyway. |

## Gunshot reverb occlusion (`Gunshots/ReverbOcclusion.cs`, `Gunshots/ReverbDonorPump.cs`)

| Member | Use | Notes |
|---|---|---|
| `ReverbSuperSource` `02000A57:T` (`Audio.ReverbSubsystem`, public) : `SuperSource` `02000730:T` : `BetterSource` `0200071C:T` | the source type of every gunshot queue | `BetterAudio.method_5` `06003BC2:M` builds the Gunshots group (`SourceGroups[0]`) from `ReverbSuperSource` only; `BorrowWeaponAudioQueue` `06003BCC:M` casts to `NonspatialAudioMixer<ReverbSuperSource>`. All other groups use other source types. |
| `ReverbSuperSource.PlayScheduled(double)` `06005576:M` | postfix: registers the source when `_reverbSourceA.enabled` | Declared on `ReverbSuperSource` only, runs once per scheduled gunshot sample (called from `SuperAudioSample.PlayOn` `06003C2C:M` via `SuperBetterAudioQueue.Update` `06003C2A:M`). Donors are started only with `EnableReverb && !EnableSpatialization`; otherwise they are disabled and nothing is registered. |
| `ReverbSuperSource._reverbSourceA` `04004B6B:F`, `_reverbSourceB` `04004B6C:F` (public `AudioSource`), `SuperSource.source2` `04003238:F`, `BetterSource.source1` `040031B6:F`, `PlayBackState` `040031CC:F` (`BetterSource.EPlayBackState` `02002455:T`) | the pump reads the direct volumes and writes the donor volumes | All public, so no reflection. `PlayScheduledInternal` `06005577:M` plays a donor only when the direct source has a clip. `OnStop` `0600557A:M` disables the donors and sets `PlayBackState = Stopped`, which ends the registration. |
| `ReverbSuperSource.Balance(float)` `0600557B:M`, `SuperSource.Balance` `06003D3C:M`, `SoundBank.Balance` `06009351:M` | read only | See below. |

Donor volume. Direct sources: `SuperAudioSample.PlayOn` sets `source1.volume = Balance * Volume`, `source2.volume = (1 - Balance) * Volume` (`Volume` is the bank's `BaseVolume`); `SuperSource.PlayScheduled` `06003D34:M` stores them as `PreOcclusionVolume` / `_secondPreEffectsVolume`, and from then on `UpdateSourceVolume` lerps each towards `Pre * OcclusionVolumeFactor * FadeFactor` every frame (while included in the occlusion process and not forced to stereo). Before this feature the donors were set twice and never followed: `ReverbSuperSource.PlayScheduledInternal` copies the direct volume once when the sample is scheduled (so base volume, balance and the occlusion factor of that instant), and `ReverbSuperSource.Balance(p)` overwrites it with `p` / `1 - p` (no base volume, no occlusion, no fade) whenever `WeaponSoundPlayer.Balance` finds a changed listener distance for a mid or far clip of environment 0. After: every frame, while the source plays and its donors are enabled, donor A takes `source1.volume` and donor B `source2.volume`, written only when they differ. That is "whatever the direct sources get" without duplicating the formula (base and preset volume, balance, occlusion, fade, smoothing); a raw `p` from `Balance` no longer reaches the donors.

Hook choice: `UpdateSourceVolume` is inherited from `SuperSource` and runs for every source in the game, so a patch there taxes all of them. `PlayScheduled` is declared on `ReverbSuperSource` and runs once per scheduled sample; the postfix only adds the source to a list (no allocation after its initial capacity), and a component on the plugin object (`ReverbDonorPump`) that is enabled only while the list is non-empty copies the volumes in `LateUpdate`. The game refreshes the direct sources from `StaticManager.Update` `06009122:M` (`EFT.StaticManager` `02001200:T` raises `StaticUpdate`, to which `BetterSource.method_6` `06003C96:M` subscribes `ManualUpdate`), which runs before `LateUpdate`. No cost while no gunshot plays.

## Gunshot crack on every shot (`Gunshots/CrackEveryShot.cs`)

| Member | Use | Notes |
|---|---|---|
| `WeaponSoundPlayer.FireBullet` `06003F51:M` | prefix remembers `_isFiring`; postfix calls `FireSonicSound` for the early-return shots | `FireBullet` returns before `FireSonicSound` while `_isFiring` (after the null-bank return): it only runs `Balance` (auto), `UpdateMixerGroup`, `UpdatePitch`. The first shot (and an inline-tail burst, which passes `_delay + beat / _pitch`) calls `FireSonicSound(_delay, bank.Rolloff, ammo, shotPosition, shotDirection)` last. The postfix passes `Distance / 340.29`, the bank selected the same way (`multiShot ? Doublet : Body`, silenced variants), and the shot's own ammo, position and direction. |
| `WeaponSoundPlayer.FireSonicSound(float sonicDelay, float rolloff, Ammo, Vector3, Vector3)` `06003F5B:M` | called directly (it is public) | Skips when `CameraManager.Instance.Camera` is null, in first person, or `ammo.ProjectileCount != 1`; otherwise it allocates a `SonicBulletSoundPlayer.SonicInfo` (class `0200245C:T`) and calls `BulletSoundsUtils.Shoot` `06003CB6:M` (event `OnShoot` `140000BD:E`). Its only subscriber, `SonicBulletSoundPlayer.FireBullet(SonicInfo)` `06003CCB:M` (class `02000722:T`), returns for occluded listeners (`WeaponSoundPlayer.IsOccludedToListener`), `Ammo.InitialSpeed < 340.29` (`170020BB:P`), a listener closer than `_minDistance` or a bullet line farther than distance / 8 from the camera, all after the `SonicInfo` exists; when it plays, `GetSonicAudio` `06003CCC:M` allocates a closure, a delegate and a boxed enumerator, the queue items come from a pool. All of that is vanilla's per-call cost, now per round of a burst. |
| `WeaponSoundPlayer.Distance` `170009EA:P`, `CameraManager.Instance` `17002657:P` | read | `Distance` is `CameraManager.Instance.Distance(WeaponPosition)`; the postfix returns when the instance is gone (raid teardown). |

## Gunshot sound probe (`Gunshots/SoundProbe.cs`, `SoundProbe.Patches.cs`)

Own Harmony instance `PluginInfo.Guid + ".probe"`, patched while `Debug` / `SoundProbe` is on. The prefix of `FireBullet` runs first and its postfix last (after the release fix); the same holds for `ReleaseOcclusion` (original and extended end time). Per raid at most 400 lines: fire 100, stop 50, pick 80 (20 per distance band: below 55 m, 55-100 m, 100-300 m, from 300 m), bank 40, mixer 30, release 40, crack 20, reverb 10, plus the header and the notices. `OnBreakLoop` calls with `_isFiring` false are counted and summarised, not logged.

| Member | Use | Notes |
|---|---|---|
| `WeaponSoundPlayer.FireBullet` `06003F51:M` | prefix/postfix/finalizer: path, `_isFiring` before and after, trigger, environment, distance, occlusion factor and `IncludedInOcclusionProcess` of both sources, `_startFire`, `_delay`, `BeatLn`, `_releaseTime`; flags `SKIPPED(occlusion<=0)` | Reads the occlusion state of `_queue.AudioSources` (`BetterAudioQueue.AudioSources` `04003183:F`, public) via `BetterSource.OcclusionVolumeFactor` `17000981:P` (public) and `BetterSource.IncludedInOcclusionProcess` `040031BB:F` (protected, `FieldRefAccess`). |
| `WeaponSoundPlayer.StopFiringLoop` `06003F5A:M`, `OnBreakLoop` `06003F59:M`, `OnDisable` `06003F48:M`, `OnDestroy` `06003F49:M` | prefixes: `dspTime`, `_startFire`, `_isFiring`, vanilla beat count, stack trace for the first 10 hits per raid per hook | `OnDisable`/`OnDestroy` only log while `_isFiring`. |
| `BaseSoundPlayer.playersBridge` `040032D5:F` (protected `IObserverToPlayerBridge`) | `FieldRefAccess`: `PointOfView`, `Environment`, `isWeaponTriggerPressed` | Interface `BaseSoundPlayer.IObserverToPlayerBridge` `02002476:T` is public. |
| `SoundBank.PickClipsByDistance(ref AudioClip, ref AudioClip, ref float, int, float)` `06009349:M` | postfix, weapon banks only: every pick within the per-band caps; the picks of the `FireBullet` / `StopFiringLoop` being processed are kept for the bank line | The bank line (once per bank and raid, at the first played shot or loop stop that used it) lists the clips actually picked with `AudioClip.loadState`, `loadType`, channels, frequency, samples and length. It is not written at `Init`. |
| `BetterAudio.TransitToEnvironment(EnvironmentType)` `06003BD0:M` and `(EnvironmentType, float)` `06003BD1:M` | postfix: mixer values | Both resolved with `AccessTools.DeclaredMethod`; `MissingMethodException` when absent. |
| `BetterAudio.ApplyHeadphonesTemplate(HeadphonesTemplate)` `06003BA4:M` | postfix: mixer values | Read-only: the probe never calls `ApplyCurrentHeadphonesTemplate`. |
| `BetterAudio.Master` `04003150:F` (`AudioMixer`, public) `GetFloat` | `GunsVolume`, `HeadphonesMixerVolume`, `GunsCompressorSendLevel`, `OcclusionVolume`, `EnvironmentVolume`, `OutEnvironmentVolume` | Names are the `ActiveHeadphonesDefaultConfigurator` constants (`02001515:T`) written by `Configure`. |
| `WeaponSoundPlayer.ReleaseOcclusion` `06003F52:M` | prefix (first) and postfix (last): original and final `endTime`, time to `_releaseTime`, pending long-range delay, `Time.timeScale` | |
| `WeaponSoundPlayer.FireSonicSound` `06003F5B:M` | prefix: only the calls `CrackEveryShot` makes (`CrackEveryShot.InCrack`) | |
| `ReverbSuperSource.PlayScheduled` `06005576:M` | postfix (last): `EnableReverb`, `EnableSpatialization`, donor enabled state, direct and donor volumes, occlusion factor, whether `ReverbOcclusion` tracks the source | Settles whether the donors play at all in the user's configuration. |

Verified while building the probe: `BreakLoop` is raised by property setters, which a search for callers of `CallBreakLoop` misses. `Player.FirearmController.set_IsTriggerPressed(false)` `0601234C:M` (also `set_Malfunction(true)` `06012350:M`, `Destroy` `060123CD:M`, `OnPlayerDead` `06012419:M`) invokes `FirearmController._breakLoop` `0400ED7F:F`; for observed players `ObservedPlayerHandsController` `set_Boolean_0` `0600BE96:M` (trigger true to false) and `ApplyDeath` `0600BEC4:M` invoke `_breakLoop` `040097D5:F`. `PlayerBridge`/`ObserverBridge.CallBreakLoop` forward it to `WeaponSoundPlayer.OnBreakLoop`. So releasing the trigger of a held full-auto burst ends it through `OnBreakLoop` -> `StopFiringLoop`; runtime probe results confirmed this (`set_IsTriggerPressed(false)` in the stack), and showed that a bot mod raises the event repeatedly with `_isFiring` false, which `OnBreakLoop` ignores.
