using System;
using System.Runtime.CompilerServices;
using EFT;
using EFT.CameraControl;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Plays the supersonic crack of every round of a held full-auto burst, not only of the first.
/// </summary>
/// <remarks>
/// <para>
/// <c>WeaponSoundPlayer.FireBullet</c> returns early while <c>_isFiring</c> (shots 2..N of a held burst: it only
/// re-balances, updates the mixer group and the pitch) and so never reaches <c>FireSonicSound</c>, which the first
/// shot calls at the end with <c>sonicDelay = _delay</c> (the sound travel time, distance / 340.29), the body (or
/// doublet) bank's <c>Rolloff</c>, the ammo and the shot's position and direction. The postfix makes the same call
/// for the early-return shots, with the delay recomputed from the current listener distance. The first shot, a
/// burst that ends inside its first shot (the inline tail block, where vanilla adds one beat to the delay) and
/// single shots are untouched: <c>_isFiring</c> was false when they started.
/// </para>
/// <para>
/// <c>FireSonicSound</c> is public, so it is called directly. It checks the camera, first person and
/// <c>ammo.ProjectileCount == 1</c> before anything else; then it allocates a <c>SonicInfo</c> (a class, 7 fields)
/// and raises <c>BulletSoundsUtils.OnShoot</c>. The only subscriber, <c>SonicBulletSoundPlayer.FireBullet</c>,
/// skips occluded listeners, subsonic ammo and bullets that do not pass close to the camera only after that, and
/// allocates a closure, a delegate and a boxed enumerator in <c>GetSonicAudio</c> for the cracks it plays (its
/// queue items are pooled). That cost is vanilla's, now per round of a burst; this patch itself allocates nothing.
/// The postfix does not call it for the local player in first person: <c>FireSonicSound</c> returns for that case
/// before it does anything, so only the call is saved.
/// </para>
/// </remarks>
internal static class CrackEveryShot
{
    /// <summary>Speed of sound (m/s) <c>FireBullet</c> divides the distance by.</summary>
    private const float SpeedOfSound = 340.29f;

    /// <summary>True while the postfix is inside <c>FireSonicSound</c>; lets the probe tell its calls apart.</summary>
    internal static bool InCrack;

    private static bool _faulted;

    /// <summary>Whether the extra cracks are currently played.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsCrackEveryShot.Value;

    /// <summary>Resolves the private members and applies the patch.</summary>
    internal static void Install(Harmony harmony)
    {
        // Resolve and validate the private fields now, not on the first shot.
        RuntimeHelpers.RunClassConstructor(typeof(WeaponSoundMembers).TypeHandle);
        harmony.CreateClassProcessor(typeof(FireBulletPatch)).Patch();
    }

    #region Harmony patches

    /// <summary>
    /// The prefix remembers whether <c>_isFiring</c> was already set, which is exactly when <c>FireBullet</c> takes
    /// its early return (after the null-bank check the postfix repeats).
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.FireBullet))]
    private static class FireBulletPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance, out bool __state)
        {
            __state = WeaponSoundMembers.IsFiring(__instance);
        }

        private static void Postfix(WeaponSoundPlayer __instance, bool __state, bool __runOriginal, Ammo ammo,
            Vector3 shotPosition, Vector3 shotDirection, bool multiShot)
        {
            if (!__state || !__runOriginal || !Active || WeaponSoundMembers.Bridge(__instance).PointOfView.IsFirstPerson())
            {
                return;
            }

            try
            {
                Crack(__instance, ammo, shotPosition, shotDirection, multiShot);
            }
            catch (Exception exception)
            {
                PatchFault.Report(ref _faulted, "Gunshot crack on every shot", exception);
            }
        }
    }

    #endregion

    private static void Crack(WeaponSoundPlayer player, Ammo ammo, Vector3 shotPosition, Vector3 shotDirection, bool multiShot)
    {
        // The bank FireBullet picked; it returned before the early-return branch when there was none.
        var bank = multiShot
            ? (player.IsSilenced ? player.DoubletSilenced : player.Doublet)
            : (player.IsSilenced ? player.BodySilenced : player.Body);

        // Distance and FireSonicSound read the camera manager, which is gone while a raid is torn down.
        if (bank == null || CameraManager.Instance == null)
        {
            return;
        }

        InCrack = true;
        try
        {
            player.FireSonicSound(player.Distance / SpeedOfSound, bank.Rolloff, ammo, shotPosition, shotDirection);
        }
        finally
        {
            InCrack = false;
        }
    }
}
