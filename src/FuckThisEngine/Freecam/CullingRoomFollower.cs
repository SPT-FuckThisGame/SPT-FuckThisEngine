using System;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Freecam;

/// <summary>
/// Makes EFT's trigger-volume room culling (<see cref="DisablerCullingObjectBase"/>: interiors, room lights,
/// terrain, occlusion switches) follow a detached camera.
/// </summary>
/// <remarks>
/// The volumes are entered and left by the local player's <see cref="TriggerColliderSearcher"/> "HoboCore", an
/// overlap box at the player's capsule that only the local player passes (<c>IsRightCollider</c> checks
/// <c>GameWorld.PlayersColliders</c> for <c>IsYourPlayer</c>). On death the searcher is disabled, the player no
/// longer pumps it and its capsule is removed from <c>PlayersColliders</c>, so the culling state freezes at the
/// death spot. While the camera is detached this component points only the HoboCore at the camera, and while the
/// player can no longer pump it, pumps it itself with the capsule temporarily mapped back to the player. The game's
/// own enter/exit state machine does the rest; releasing the override lets the next pump return to the body.
/// </remarks>
internal sealed class CullingRoomFollower : MonoBehaviour
{
    #region Fields

    /// <summary>Half size of the camera probe box. The dead capsule's bounds are not usable.</summary>
    private static readonly Vector3 ProbeSize = new(0.5f, 0.5f, 0.5f);

    private static readonly AccessTools.FieldRef<TriggerColliderSearcher, TriggerColliderSearcher.Core> HoboCoreRef = CreateHoboCoreRef();

    private static readonly Func<Bounds> ProbeBounds = () => new Bounds(Vector3.zero, ProbeSize);

    private TriggerColliderSearcher.Core _core;
    private TriggerColliderSearcher _searcher;
    private Func<Bounds> _savedBoundsGetter;

    #endregion

    #region Lifecycle

    /// <summary>Validates the reflected members and adds the component to <paramref name="host"/>.</summary>
    internal static void Install(GameObject host)
    {
        _ = HoboCoreRef;
        host.AddComponent<CullingRoomFollower>();
    }

    private void Update()
    {
        if (!Singleton<GameWorld>.Instantiated || !CameraManager.Exist)
        {
            // Raid torn down: the core dies with the player, nothing to restore.
            _core = null;
            _searcher = null;
            return;
        }

        var gameWorld = Singleton<GameWorld>.Instance;
        var player = gameWorld.MainPlayer;
        var camera = CameraManager.Instance.Camera;
        if (player == null || camera == null || !Settings.Enabled.Value || !Settings.FreecamCulling.Value)
        {
            Release();
            return;
        }

        var cameraTransform = camera.transform;
        if (!CameraDetachment.IsDetached(player, cameraTransform.position, _core != null))
        {
            Release();
            return;
        }

        if (_core == null && !Take(player, cameraTransform))
        {
            return;
        }

        var alive = player.HealthController.IsAlive;
        if (alive && _searcher.IsEnabled)
        {
            // The living player pumps its searcher in Player.ComplexUpdate; pumping it here too would step the
            // search twice per frame.
            return;
        }

        Pump(gameWorld, player);
    }

    private void OnDestroy()
    {
        Release();
    }

    #endregion

    #region Ownership

    private bool Take(Player player, Transform cameraTransform)
    {
        var searcher = player.GetTriggerColliderSearcher();
        var core = searcher != null ? HoboCoreRef(searcher) : null;
        if (core == null || core._collider == null)
        {
            // No culling-volume search on this player (no culling layer in the cast mask).
            return false;
        }

        _searcher = searcher;
        _core = core;
        _savedBoundsGetter = core._boundsGetter;
        core._boundsGetter = ProbeBounds;
        // Only the HoboCore: the searcher's own OverrideTransformPosition would also move exfil, environment and
        // audio volume triggers to the camera.
        core.OverrideTransformPosition = cameraTransform;
        Plugin.LogDebug("Room culling follows the detached camera.");
        return true;
    }

    private void Release()
    {
        var core = _core;
        if (core == null)
        {
            return;
        }

        _core = null;
        _searcher = null;
        core.OverrideTransformPosition = null;
        core._boundsGetter = _savedBoundsGetter;
        _savedBoundsGetter = null;
        Plugin.LogDebug("Room culling returned to the player.");
    }

    /// <summary>Steps the HoboCore search once with the capsule mapped to <paramref name="player"/>.</summary>
    private void Pump(GameWorld gameWorld, Player player)
    {
        var collider = _core._collider;
        if (collider == null)
        {
            return;
        }

        // Enter/exit handlers resolve the capsule through PlayersColliders, which drops a dead player.
        var colliders = gameWorld.PlayersColliders;
        var mapped = colliders.ContainsKey(collider);
        if (!mapped)
        {
            colliders[collider] = player;
        }

        try
        {
            _core.ManualUpdate(PhysicsExtensions.Worlds.EWorldType.DisablerCullingObjectTriggers, _searcher._castLayerMask);
        }
        finally
        {
            if (!mapped)
            {
                colliders.Remove(collider);
            }
        }
    }

    private static AccessTools.FieldRef<TriggerColliderSearcher, TriggerColliderSearcher.Core> CreateHoboCoreRef()
    {
        const string name = "_hoboCore";
        if (AccessTools.Field(typeof(TriggerColliderSearcher), name)?.FieldType != typeof(TriggerColliderSearcher.Core))
        {
            throw new MissingFieldException(typeof(TriggerColliderSearcher).FullName, name + " (Core)");
        }

        return AccessTools.FieldRefAccess<TriggerColliderSearcher, TriggerColliderSearcher.Core>(name);
    }

    #endregion
}
