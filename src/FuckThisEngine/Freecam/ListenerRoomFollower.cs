using System;
using System.Collections.Generic;
using Audio.SpatialSystem;
using Audio.SpatialSystem.Data;
using Comfort.Common;
using EFT;
using EFT.ActiveHeadphones;
using EFT.DataProviding;
using EFT.GlobalEvents;
using EFT.GlobalEvents.AudioEvents;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Freecam;

/// <summary>
/// Makes the spatial-audio listener room follow a detached camera.
/// </summary>
/// <remarks>
/// EFT keeps the listener's audio room in <see cref="AudioRoomStorage"/> and updates it only from the local
/// player's room trigger enter/exit events, which <c>SpatialAudioRoom.AudioTriggerAreaEventArgsHandle</c> drops
/// once the player is dead. Occlusion (indoor/outdoor factor, portal isolation) and the ambient mixer
/// (<see cref="MyPlayerRoomChangedEvent"/>) therefore keep using the body's room while the camera flies elsewhere.
/// While the camera is detached this component resolves the room from the listener position instead, parks the
/// player's own trigger updates in shadow lists, and restores them when the camera returns to the player. It
/// also lifts the player's helmet/headset muffling for the detached camera, drives the indoor/outdoor environment
/// through <see cref="ListenerEnvironment"/>, and moves the occlusion listener position
/// (<see cref="SpatialAudioOccluder.ListenerPos"/>, which EFT takes from the local player's body) to the camera.
/// </remarks>
internal sealed class ListenerRoomFollower : MonoBehaviour
{
    #region Fields

    /// <summary>Re-resolve the room only after the listener moved this far (squared metres).</summary>
    private const float ResolveMoveSqr = 0.1f * 0.1f;

    private static readonly AccessTools.FieldRef<SpatialAudioSystem, AudioRoomStorage> StorageRef = CreateStorageRef();

    /// <summary>The storage whose listener room this component currently owns; null while attached.</summary>
    private static AudioRoomStorage _ownedStorage;

    private static readonly List<ISpatialAudioRoom> ShadowIndoor = new(8);
    private static readonly List<ISpatialAudioRoom> ShadowOutdoor = new(8);

    /// <summary>One debug line per detach confirming the occluder listener override fires.</summary>
    private static bool _listenerPosLogged;

    private Vector3 _lastResolvedPosition;

    #endregion

    #region Lifecycle

    /// <summary>Applies the patches and adds the component to <paramref name="host"/>.</summary>
    internal static void Install(Harmony harmony, GameObject host)
    {
        harmony.CreateClassProcessor(typeof(AddListenerRoomPatch)).Patch();
        harmony.CreateClassProcessor(typeof(RemoveListenerRoomPatch)).Patch();
        harmony.CreateClassProcessor(typeof(UpdatePhonesPatch)).Patch();
        harmony.CreateClassProcessor(typeof(OccluderListenerPosPatch)).Patch();
        ListenerEnvironment.Install(harmony);
        host.AddComponent<ListenerRoomFollower>();
    }

    private void Update()
    {
        if (!SpatialAudioSystem.Initialized || !MonoBehaviourSingleton<SpatialAudioSystem>.Instantiated
            || !Singleton<GameWorld>.Instantiated)
        {
            // Raid torn down: the storage dies with it, nothing to restore.
            Forget();
            return;
        }

        var storage = StorageRef(MonoBehaviourSingleton<SpatialAudioSystem>.Instance);
        if (_ownedStorage != null && _ownedStorage != storage)
        {
            Forget();
        }

        var player = Singleton<GameWorld>.Instance.MainPlayer;
        var listener = MonoBehaviourSingleton<SpatialAudioSystem>.Instance.ListenerTransform;
        if (storage == null || player == null || listener == null || storage._validSpatialAudioRooms.Count == 0)
        {
            Release(player);
            return;
        }

        var listenerPosition = listener.position;
        var wanted = Settings.Enabled.Value && Settings.FreecamAudio.Value
            && CameraDetachment.IsDetached(player, listenerPosition, _ownedStorage != null);
        AudioDiagnostics.Tick(MonoBehaviourSingleton<SpatialAudioSystem>.Instance, player, listenerPosition, _ownedStorage != null);
        if (!wanted)
        {
            Release(player);
            return;
        }

        if (_ownedStorage == null)
        {
            Take(storage, player);
        }
        else if ((listenerPosition - _lastResolvedPosition).sqrMagnitude < ResolveMoveSqr)
        {
            return;
        }

        _lastResolvedPosition = listenerPosition;
        Resolve(storage, listenerPosition);
        ListenerEnvironment.Follow(player, listenerPosition);
    }

    private void OnDestroy()
    {
        Release(Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null);
    }

    #endregion

    #region Ownership

    /// <summary>Starts owning the listener room: parks the player's trigger-driven rooms and lifts muffling.</summary>
    private static void Take(AudioRoomStorage storage, Player player)
    {
        ShadowIndoor.Clear();
        ShadowIndoor.AddRange(storage.list_3);
        ShadowOutdoor.Clear();
        ShadowOutdoor.AddRange(storage.list_4);
        _ownedStorage = storage;
        ListenerEnvironment.Take();
        _listenerPosLogged = false;
        ApplyDetachedHearing(player);
        Plugin.LogDebug("Listener room follows the detached camera.");
    }

    /// <summary>
    /// Applies the hearing template for a detached camera: a worn headset keeps working (its compressor is what makes
    /// quiet footsteps audible), helmet and face-cover muffling is dropped.
    /// </summary>
    /// <remarks>Mirrors the headset lookup of <see cref="Player.UpdatePhonesReally"/> without its deafness branches.</remarks>
    private static void ApplyDetachedHearing(Player player)
    {
        if (!DataProvider.TryGetData<HeadphonesLocalTemplatesContainer>(out var templates)
            || !MonoBehaviourSingleton<BetterAudio>.Instantiated)
        {
            return;
        }

        var headphones = player.Equipment.GetSlot(EquipmentSlot.Earpiece).ContainedItem as Headphones;
        if (headphones == null && player.Equipment.GetSlot(EquipmentSlot.Headwear).ContainedItem is CompoundItem headwear)
        {
            foreach (var item in headwear.GetAllItemsFromCollection())
            {
                if (item is Headphones integrated)
                {
                    headphones = integrated;
                    break;
                }
            }
        }

        MonoBehaviourSingleton<BetterAudio>.Instance.ApplyHeadphonesTemplate(headphones != null ? headphones.Template : templates.Default);
    }

    /// <summary>Gives the listener room back to the player's triggers and restores the player's hearing gear.</summary>
    private static void Release(Player player)
    {
        var storage = _ownedStorage;
        if (storage == null)
        {
            return;
        }

        _ownedStorage = null;
        storage.list_3.Clear();
        storage.list_3.AddRange(ShadowIndoor);
        storage.list_4.Clear();
        storage.list_4.AddRange(ShadowOutdoor);
        RaiseRoomChanged(storage);
        ListenerEnvironment.Release(player);

        if (player != null && player.HealthController.IsAlive)
        {
            player.UpdatePhones();
        }

        Plugin.LogDebug("Listener room returned to the player.");
    }

    /// <summary>Drops ownership without touching the storage (it belongs to a raid that is gone).</summary>
    private static void Forget()
    {
        _ownedStorage = null;
        ListenerEnvironment.Forget();
        ShadowIndoor.Clear();
        ShadowOutdoor.Clear();
    }

    #endregion

    #region Room resolution

    /// <summary>Sets the listener rooms to the rooms at <paramref name="position"/>, the way the triggers would.</summary>
    private static void Resolve(AudioRoomStorage storage, Vector3 position)
    {
        // No previous-room hint: FindActualCurrentRoom checks the hint's ordered connections first, and that list
        // starts with the hint itself. The map-wide outdoor room contains every position, so a hint of "outdoor"
        // always returned outdoor even inside a building (Interchange: camera in room 161 resolved to 206).
        var room = storage.FindActualCurrentRoom(storage._emptyRoom, position);
        ISpatialAudioRoom indoor = null;
        ISpatialAudioRoom outdoor = null;
        if (room.IsValid)
        {
            if (room.IsOutdoor)
            {
                outdoor = room;
            }
            else
            {
                indoor = room;
            }
        }

        // Standing indoors also means standing inside the map-wide outdoor room's trigger, which the ambient
        // system reads as the current outdoor room id.
        if (outdoor == null)
        {
            var outdoorRooms = storage._outdoorAudioRooms;
            for (var i = 0; i < outdoorRooms.Count; i++)
            {
                if (storage.CheckPositionInsideRoom(outdoorRooms[i], position))
                {
                    outdoor = outdoorRooms[i];
                    break;
                }
            }
        }

        if (IsCurrent(storage.list_3, indoor) && IsCurrent(storage.list_4, outdoor))
        {
            return;
        }

        SetSingle(storage.list_3, indoor);
        SetSingle(storage.list_4, outdoor);
        RaiseRoomChanged(storage);
    }

    private static bool IsCurrent(List<ISpatialAudioRoom> list, ISpatialAudioRoom room)
    {
        return room == null ? list.Count == 0 : list.Count == 1 && list[0] == room;
    }

    private static void SetSingle(List<ISpatialAudioRoom> list, ISpatialAudioRoom room)
    {
        list.Clear();
        if (room != null)
        {
            list.Add(room);
        }
    }

    /// <summary>Mirrors the bookkeeping and event of <see cref="AudioRoomStorage.AddListenerCurrentRoom"/>.</summary>
    private static void RaiseRoomChanged(AudioRoomStorage storage)
    {
        var current = storage.ListenerCurrentRoom;
        storage._currentPlayerRoomTypeMask = current?.Type ?? EAudioRoomTypeMask.Outdoor;
        GlobalEventsController.CreateEvent<MyPlayerRoomChangedEvent>().Invoke(current, storage.ListenerCurrentRoomID,
            storage._currentPlayerRoomTypeMask, storage.ListenerCurrentOutdoorRoomID, EPlayerRoomInteractionState.Enter);
    }

    private static AccessTools.FieldRef<SpatialAudioSystem, AudioRoomStorage> CreateStorageRef()
    {
        const string name = "_audioRoomStorage";
        if (AccessTools.Field(typeof(SpatialAudioSystem), name)?.FieldType != typeof(AudioRoomStorage))
        {
            throw new MissingFieldException(typeof(SpatialAudioSystem).FullName, name + " (AudioRoomStorage)");
        }

        return AccessTools.FieldRefAccess<SpatialAudioSystem, AudioRoomStorage>(name);
    }

    #endregion

    #region Harmony patches

    /// <summary>
    /// Skipping prefix: while the camera owns the listener room, the player's trigger enter goes to the shadow
    /// list (same move-to-front rule as the original) so it can be restored on release.
    /// </summary>
    [HarmonyPatch(typeof(AudioRoomStorage), nameof(AudioRoomStorage.AddListenerCurrentRoom))]
    private static class AddListenerRoomPatch
    {
        private static bool Prefix(AudioRoomStorage __instance, SpatialAudioRoom room, bool __runOriginal)
        {
            if (!__runOriginal || __instance != _ownedStorage)
            {
                return __runOriginal;
            }

            var list = room.IsOutdoor ? ShadowOutdoor : ShadowIndoor;
            list.Remove(room);
            list.Insert(0, room);
            return false;
        }
    }

    /// <summary>Skipping prefix: trigger exits while the camera owns the listener room update the shadow list.</summary>
    [HarmonyPatch(typeof(AudioRoomStorage), nameof(AudioRoomStorage.RemoveListenerCurrentRoom))]
    private static class RemoveListenerRoomPatch
    {
        private static bool Prefix(AudioRoomStorage __instance, SpatialAudioRoom room, bool __runOriginal)
        {
            if (!__runOriginal || __instance != _ownedStorage)
            {
                return __runOriginal;
            }

            (room.IsOutdoor ? ShadowOutdoor : ShadowIndoor).Remove(room);
            return false;
        }
    }

    /// <summary>
    /// Skipping prefix: while detached, equipment changes (for example a looted corpse) re-apply the detached hearing
    /// template instead of the helmet/face-cover muffling. Release re-applies the player's own template.
    /// </summary>
    [HarmonyPatch(typeof(Player), nameof(Player.UpdatePhonesReally))]
    private static class UpdatePhonesPatch
    {
        private static bool Prefix(Player __instance, bool __runOriginal)
        {
            if (!__runOriginal || _ownedStorage == null || !__instance.IsYourPlayer)
            {
                return __runOriginal;
            }

            ApplyDetachedHearing(__instance);
            return false;
        }
    }

    /// <summary>
    /// Skipping prefix: every occluder (obstruction rays, propagation, distance and height curves) measures from
    /// <c>GamePlayerOwner.MyPlayer.PlayerColliderPointOnCenterAxis(0.5f)</c> whenever a local player exists, i.e. from
    /// the body, not the listener. While detached it returns the occluder's own listener transform instead, which is
    /// what vanilla uses when there is no local player. Runs per occlusion update: no allocations.
    /// </summary>
    [HarmonyPatch(typeof(SpatialAudioOccluder), nameof(SpatialAudioOccluder.ListenerPos), MethodType.Getter)]
    private static class OccluderListenerPosPatch
    {
        private static bool Prefix(SpatialAudioOccluder __instance, ref Vector3 __result, bool __runOriginal)
        {
            if (!__runOriginal || _ownedStorage == null || __instance.ListenerTransform == null)
            {
                return __runOriginal;
            }

            __result = __instance.ListenerTransform.position;
            if (!_listenerPosLogged)
            {
                _listenerPosLogged = true;
                Plugin.LogDebug("Occlusion listener position follows the detached camera.");
            }

            return false;
        }
    }

    #endregion
}
