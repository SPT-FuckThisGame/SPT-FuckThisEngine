using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Keeps a gunshot's occlusion tracking alive until its queue is released, instead of freezing it when the
/// shot's first moments are over.
/// </summary>
/// <remarks>
/// <para>
/// <c>WeaponSoundPlayer.ReleaseOcclusion(endTime)</c> starts a coroutine that waits <c>endTime</c> seconds and then
/// calls <c>EnableSourceOcclusion(_isFiring)</c>, i.e. <c>IncludeInOcclusionProcess(false)</c> on both queue
/// sources. From then on <c>BetterSource.SetOcclusionVolumeFactor</c> ignores new factors and
/// <c>ManualUpdate</c> stops calling <c>UpdateSourceVolume</c>: volume and filters stay where they were for the
/// rest of the shot. The callers pass the start of the tail (full auto: <c>_delay + beats * BeatLn / _pitch</c>) or
/// <c>clip / _pitch / 6</c> (single shot), while the queue lives on until <c>_releaseTime</c> (the end of the tail
/// plus, for single shots, a second).
/// </para>
/// <para>
/// The prefix raises <c>endTime</c> to the time left until <c>_releaseTime</c>. All three callers have the final
/// <c>_releaseTime</c> in place when they call: the inline tail block of <c>FireBullet</c> and
/// <c>StopFiringLoop</c> assign it right before, and the single-shot path of <c>FireBullet</c> assigns it before
/// the call but is followed by the long-range release fix, which adds the shot's <c>_delay</c> afterwards, so
/// that delay is added here as well (<see cref="LongRangeRelease.DelayToAdd"/>).
/// </para>
/// <para>
/// The coroutine waits with <c>WaitForSeconds</c> (scaled time) while <c>_releaseTime</c> is on the audio clock.
/// With a time scale above 1 occlusion would freeze earlier than the release, below 1 later; in a raid the time
/// scale is 1, and a coroutine that outlives the queue does nothing: <c>Release</c> stops it, and
/// <c>EnableSourceOcclusion</c> ignores a released queue. A queue released while still included is also what
/// happens to a player disabled before the coroutine fired: <c>BetterSource.Release</c> re-includes the sources
/// and resets their occlusion before the pool hands them out again.
/// </para>
/// </remarks>
internal static class OcclusionThroughTail
{
    /// <summary>Longest extension (seconds); the tails of the gunshot banks are far shorter.</summary>
    private const float MaxExtension = 15f;

    /// <summary>Whether the extension is currently applied to new <c>ReleaseOcclusion</c> calls.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsOcclusionThroughTail.Value;

    /// <summary>Resolves the private members and applies the patch.</summary>
    internal static void Install(Harmony harmony)
    {
        // Resolve and validate the private fields now, not on the first shot.
        RuntimeHelpers.RunClassConstructor(typeof(WeaponSoundMembers).TypeHandle);
        harmony.CreateClassProcessor(typeof(ReleaseOcclusionPatch)).Patch();
    }

    #region Harmony patches

    /// <summary>
    /// Prefix that only raises the <c>endTime</c> argument; it has no side effects, so it does not need to know
    /// whether another prefix skipped the original.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.ReleaseOcclusion))]
    private static class ReleaseOcclusionPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance, ref float endTime)
        {
            if (!Active)
            {
                return;
            }

            var releaseTime = WeaponSoundMembers.ReleaseTime(__instance) + LongRangeRelease.DelayToAdd(__instance);
            var remaining = releaseTime - AudioSettings.dspTime;
            if (double.IsNaN(remaining) || remaining <= endTime)
            {
                return;
            }

            var extended = (float)Math.Min(remaining, MaxExtension);
            if (extended > endTime)
            {
                endTime = extended;
            }
        }
    }

    #endregion
}
