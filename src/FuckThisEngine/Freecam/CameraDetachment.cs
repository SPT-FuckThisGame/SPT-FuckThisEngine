using EFT;
using UnityEngine;

namespace FuckThisEngine.Freecam;

/// <summary>
/// Decides whether the main camera is detached from the local player: a free camera, spectating another
/// player, or any state after the local player died. Works for Fika's free camera and any other camera mod
/// without depending on it.
/// </summary>
internal static class CameraDetachment
{
    /// <summary>A first-person camera sits within a few centimetres of the head bone; beyond this it is detached.</summary>
    private const float DetachDistance = 1.5f;

    /// <summary>Lower re-attach distance, so a camera hovering near the threshold does not flap between states.</summary>
    private const float AttachDistance = 0.75f;

    /// <summary>Returns whether the camera at <paramref name="cameraPosition"/> is detached from <paramref name="player"/>.</summary>
    /// <param name="player">The local player.</param>
    /// <param name="cameraPosition">Current main camera (or audio listener) position.</param>
    /// <param name="wasDetached">The previous result, for hysteresis.</param>
    internal static bool IsDetached(Player player, Vector3 cameraPosition, bool wasDetached)
    {
        // Triggers stop reporting dead players, so the player's own state is frozen at the death spot.
        if (!player.HealthController.IsAlive)
        {
            return true;
        }

        // A living player in first person is never detached. Free cameras (Fika sets ThirdPerson for its free
        // camera and spectating) switch the point of view; the distance alone flapped for single frames in first
        // person (observed on Interchange, EFT 0.16.9.40743), which re-applied hearing and environment each time.
        if (player.PointOfView == EPointOfView.FirstPerson)
        {
            return false;
        }

        var limit = wasDetached ? AttachDistance : DetachDistance;
        return (cameraPosition - player.PlayerBones.Head.Original.position).sqrMagnitude > limit * limit;
    }
}
