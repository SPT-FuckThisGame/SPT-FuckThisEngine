using System;
using System.Runtime.CompilerServices;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Times the tail of a held full-auto burst from the loop that is actually playing.
/// </summary>
/// <remarks>
/// <para>
/// A full-auto shot plays one or two looping body clips (two in the blend bands of the distance picker, each on its
/// own audio source and each looping at its own length). When the trigger is released, <c>StopFiringLoop</c> places
/// the tail on the next beat after <c>_startFire</c>, with <c>BeatLn = _firingLoopLength / 16</c>. <c>Init</c> (and
/// the <c>IsSilenced</c> setter) set <c>_firingLoopLength</c> from <c>SoundBank.ClipLength</c>, the length stored in
/// the bank asset (<c>_clipLiength</c> unless <c>CustomLength</c> is set), which differs from the length of the clips
/// the bank holds for several weapons by up to 1.4 s. The beat grid then drifts away from the loop's own beats, so
/// the tail starts off the beat, the more so the longer the burst.
/// </para>
/// <para>
/// The first burst shot picks its clips in <c>FireBullet</c>, at <c>SoundBank.PickClipsByDistance</c>. The postfix
/// on that pick sets <c>_firingLoopLength</c> to the length of the clip that carries most of the level (clip 1 when
/// its share <c>proportions</c> is at least a half, or when there is no clip 2). Everything else keeps vanilla's
/// 16-beats-per-loop model. The tail pick that follows in the same call is not touched: only the first pick of a
/// <c>FireBullet</c> call that starts a burst is the body's. While the fix is off the same hook writes the vanilla
/// value back, so switching it off at runtime restores the game's behaviour from the next burst on. Nothing is
/// allocated.
/// </para>
/// </remarks>
internal static class BurstTailAlignment
{
    /// <summary>
    /// The shooter whose <c>FireBullet</c> call may still pick its body clips; null outside such a call and after
    /// the first pick.
    /// </summary>
    private static WeaponSoundPlayer _shooter;

    private static bool _faulted;

    /// <summary>Whether the fix is currently applied to new bursts.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsAlignBurstTail.Value;

    /// <summary>Resolves the private members and applies the patches.</summary>
    internal static void Install(Harmony harmony)
    {
        // Resolve and validate the private fields now, not on the first shot.
        RuntimeHelpers.RunClassConstructor(typeof(WeaponSoundMembers).TypeHandle);
        harmony.CreateClassProcessor(typeof(FireBulletPatch)).Patch();
        harmony.CreateClassProcessor(typeof(PickClipsPatch)).Patch();
    }

    /// <summary>
    /// The length of the loop a pick sets playing: the clip with the larger share of the level. <c>clip1</c> plays
    /// at <paramref name="proportions"/>, <c>clip2</c> (null outside the blend bands) at the rest.
    /// </summary>
    /// <returns>The length in seconds; 0 when the pick holds no clip.</returns>
    internal static float LoopLength(AudioClip clip1, AudioClip clip2, float proportions)
    {
        var loud = clip1 != null && (clip2 == null || proportions >= 0.5f) ? clip1 : clip2;
        return loud != null ? loud.length : 0f;
    }

    private static void Align(WeaponSoundPlayer shooter, AudioClip clip1, AudioClip clip2, float proportions)
    {
        // What Init and the IsSilenced setter store.
        var stored = shooter.IsSilenced ? shooter.BodySilenced : shooter.Body;
        var length = Active ? LoopLength(clip1, clip2, proportions) : 0f;
        if (length <= 0f)
        {
            if (stored == null)
            {
                return;
            }

            length = stored.ClipLength;
        }

        WeaponSoundMembers.FiringLoopLength(shooter) = length;
    }

    #region Harmony patches

    /// <summary>
    /// Arms the pick hook for a <c>FireBullet</c> call that can start a burst: full-auto and not looping yet. The
    /// finalizer disarms it on every exit, including the early returns before the pick and exceptions.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.FireBullet))]
    private static class FireBulletPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            _shooter = __instance.IsAutoWeapon && !WeaponSoundMembers.IsFiring(__instance) ? __instance : null;
        }

        private static void Finalizer()
        {
            _shooter = null;
        }
    }

    /// <summary>
    /// The first pick of an armed <c>FireBullet</c> call is the body pick (the tail pick of the inline-tail block
    /// comes after it).
    /// </summary>
    [HarmonyPatch(typeof(SoundBank), nameof(SoundBank.PickClipsByDistance))]
    private static class PickClipsPatch
    {
        private static void Postfix(AudioClip clip1, AudioClip clip2, float proportions)
        {
            var shooter = _shooter;
            if (shooter == null)
            {
                return;
            }

            _shooter = null;
            try
            {
                Align(shooter, clip1, clip2, proportions);
            }
            catch (Exception exception)
            {
                PatchFault.Report(ref _faulted, "Gunshot burst tail alignment", exception);
            }
        }
    }

    #endregion
}
