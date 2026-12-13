using EFT;
using EFT.EnvironmentEffect;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Freecam;

/// <summary>
/// Makes the local player's indoor/outdoor environment follow a detached camera.
/// </summary>
/// <remarks>
/// <see cref="EnvironmentManager"/> sets the local player's <see cref="EnvironmentType"/> from the
/// <see cref="IndoorTrigger"/> at the player's body (<c>IE_CheckTriggers</c> walks <c>GameWorld.RegisteredPlayers</c>,
/// which a dead player has left). For the local player <see cref="EnvironmentManager.SetTriggerForPlayer"/> switches
/// the BetterAudio indoor/outdoor mixer snapshot (outdoor ambience such as rain), the indoor exposure, and the
/// environment the occlusion checker reads. While detached, the trigger at the camera is applied instead and the
/// body's own updates are held back; release re-applies the trigger at the body. Driven by
/// <see cref="ListenerRoomFollower"/>, which owns the detached state.
/// </remarks>
internal static class ListenerEnvironment
{
    private static bool _owned;
    private static bool _applying;
    private static bool _hasApplied;
    private static IndoorTrigger _applied;

    /// <summary>Applies the patch.</summary>
    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(SetTriggerForPlayerPatch)).Patch();
    }

    /// <summary>Starts holding back the body's environment updates.</summary>
    internal static void Take()
    {
        _owned = true;
        _hasApplied = false;
        _applied = null;
    }

    /// <summary>Applies the environment at <paramref name="position"/> to <paramref name="player"/> when it changed.</summary>
    internal static void Follow(Player player, Vector3 position)
    {
        var manager = EnvironmentManager.Instance;
        if (!_owned || manager == null)
        {
            return;
        }

        var trigger = manager.TryFindTriggerByPos(position);
        if (_hasApplied && trigger == _applied)
        {
            return;
        }

        _hasApplied = true;
        _applied = trigger;
        _applying = true;
        try
        {
            manager.SetTriggerForPlayer(player, trigger);
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>Hands the environment back to the body and re-applies the trigger at its position.</summary>
    internal static void Release(Player player)
    {
        if (!_owned)
        {
            return;
        }

        Forget();
        var manager = EnvironmentManager.Instance;
        if (manager == null || player == null)
        {
            return;
        }

        _applying = true;
        try
        {
            manager.UpdateEnvironmentForPlayer(player);
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>Drops ownership without touching the manager (it belongs to a raid that is gone).</summary>
    internal static void Forget()
    {
        _owned = false;
        _hasApplied = false;
        _applied = null;
    }

    /// <summary>
    /// Skipping prefix: while detached, the body's trigger updates for the local player are dropped so they do not
    /// overwrite the camera's environment. Release re-applies the body's trigger.
    /// </summary>
    [HarmonyPatch(typeof(EnvironmentManager), nameof(EnvironmentManager.SetTriggerForPlayer))]
    private static class SetTriggerForPlayerPatch
    {
        private static bool Prefix(IPlayer player, bool __runOriginal)
        {
            return __runOriginal && !(_owned && !_applying && player != null && player.IsYourPlayer);
        }
    }
}
