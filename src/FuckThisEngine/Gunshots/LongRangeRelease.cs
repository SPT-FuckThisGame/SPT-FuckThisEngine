using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Keeps single-shot gunshots alive until they have reached the listener and played out.
/// </summary>
/// <remarks>
/// <c>WeaponSoundPlayer.FireBullet</c> schedules a shot at <c>_startFire + _delay</c> (the sound travel time,
/// distance / 340.29) but, for single-shot weapons, releases the audio queue at <c>_startFire + clip + 1.0</c>
/// without the delay. Anything heard beyond about 340 m is therefore cut by <c>distance / 340.29 - 1</c> seconds.
/// Full-auto weapons compute their release from the scheduled tail and are not affected.
/// </remarks>
internal static class LongRangeRelease
{
    /// <summary>
    /// Largest delay (seconds) that is added. Gunshot rolloffs end at 1200 m, about 3.5 s of travel; a larger
    /// delay means a bogus distance (<c>CameraManager.Distance</c> returns <c>float.MaxValue</c> without a
    /// camera), where vanilla's early release is the right behaviour.
    /// </summary>
    private const float MaxDelay = 10f;

    /// <summary>Whether the fix is currently applied to new shots.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsFixLongRangeRelease.Value;

    /// <summary>Resolves the private members and applies the patch.</summary>
    internal static void Install(Harmony harmony)
    {
        // Resolve and validate the private fields now, not on the first shot.
        RuntimeHelpers.RunClassConstructor(typeof(WeaponSoundMembers).TypeHandle);
        harmony.CreateClassProcessor(typeof(FireBulletPatch)).Patch();
    }

    /// <summary>
    /// Seconds the fix adds to <c>_releaseTime</c> for the single shot <c>FireBullet</c> is processing: the shot's
    /// <c>_delay</c> for a single-shot weapon; 0 for a full-auto weapon, while the fix is off, or for a bogus delay.
    /// <see cref="OcclusionThroughTail"/> calls it too, because <c>ReleaseOcclusion</c> runs inside <c>FireBullet</c>
    /// before the postfix has added the delay.
    /// </summary>
    internal static float DelayToAdd(WeaponSoundPlayer player)
    {
        if (!Active || player.IsAutoWeapon)
        {
            return 0f;
        }

        var delay = WeaponSoundMembers.Delay(player);
        return delay > 0f && delay <= MaxDelay ? delay : 0f;
    }

    #region Harmony patches

    /// <summary>
    /// Postfix on <c>FireBullet</c>. The prefix remembers the release-occlusion coroutine; the played path of a
    /// single shot always replaces it (<c>ReleaseOcclusion</c> stops the old coroutine and starts a new one), the
    /// early returns never touch it. That tells a played shot apart even when two shots share an audio-clock
    /// tick (a doublet fires both barrels in one frame), which comparing <c>_startFire</c> cannot.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.FireBullet))]
    private static class FireBulletPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance, out Coroutine __state)
        {
            __state = WeaponSoundMembers.ReleaseOcclusionCoroutine(__instance);
        }

        private static void Postfix(WeaponSoundPlayer __instance, Coroutine __state, bool __runOriginal)
        {
            if (!__runOriginal || ReferenceEquals(WeaponSoundMembers.ReleaseOcclusionCoroutine(__instance), __state))
            {
                return;
            }

            var delay = DelayToAdd(__instance);
            if (delay > 0f)
            {
                WeaponSoundMembers.ReleaseTime(__instance) += delay;
            }
        }
    }

    #endregion
}
