using System;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Cached accessors for the private <see cref="WeaponSoundPlayer"/> fields the gunshot fixes and the probe use.
/// </summary>
/// <remarks>
/// Resolved once, in the static constructor, and validated by name and type: a missing member throws a
/// <see cref="MissingFieldException"/> naming the field instead of failing inside a patch during a shot. The
/// callers force the constructor at install time with <c>RuntimeHelpers.RunClassConstructor</c>.
/// </remarks>
internal static class WeaponSoundMembers
{
    /// <summary>Time of the shot's first played sample on the audio clock (seconds).</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, double> StartFire;

    /// <summary>Audio-clock time at which <c>Update</c> releases the queue.</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, double> ReleaseTime;

    /// <summary>Sound travel delay of the last played shot: listener distance / 340.29.</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, float> Delay;

    /// <summary>True from the first shot of a held full-auto burst until the loop is stopped.</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, bool> IsFiring;

    /// <summary>The borrowed two-source audio queue; null between shots.</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, SuperBetterAudioQueue> Queue;

    /// <summary>Coroutine started by <c>ReleaseOcclusion</c>; a fresh object per played single shot.</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, Coroutine> ReleaseOcclusionCoroutine;

    /// <summary>Loop length in seconds that <c>BeatLn</c> divides by 16; set by <c>Init</c> and the <c>IsSilenced</c> setter.</summary>
    internal static readonly AccessTools.FieldRef<WeaponSoundPlayer, float> FiringLoopLength;

    /// <summary>The bridge to the player this weapon's sounds belong to (declared by <c>BaseSoundPlayer</c>); null before <c>Init</c>.</summary>
    internal static readonly AccessTools.FieldRef<BaseSoundPlayer, BaseSoundPlayer.IObserverToPlayerBridge> Bridge;

    static WeaponSoundMembers()
    {
        StartFire = Resolve<WeaponSoundPlayer, double>("_startFire");
        ReleaseTime = Resolve<WeaponSoundPlayer, double>("_releaseTime");
        Delay = Resolve<WeaponSoundPlayer, float>("_delay");
        IsFiring = Resolve<WeaponSoundPlayer, bool>("_isFiring");
        Queue = Resolve<WeaponSoundPlayer, SuperBetterAudioQueue>("_queue");
        ReleaseOcclusionCoroutine = Resolve<WeaponSoundPlayer, Coroutine>("_releaseOcclusionCoroutine");
        FiringLoopLength = Resolve<WeaponSoundPlayer, float>("_firingLoopLength");
        Bridge = Resolve<BaseSoundPlayer, BaseSoundPlayer.IObserverToPlayerBridge>("playersBridge");
    }

    /// <summary>Creates a field reference for a private field after checking that its name and type match.</summary>
    /// <exception cref="MissingFieldException">The field is absent or has another type.</exception>
    internal static AccessTools.FieldRef<TInstance, TField> Resolve<TInstance, TField>(string name)
    {
        if (AccessTools.Field(typeof(TInstance), name)?.FieldType != typeof(TField))
        {
            throw new MissingFieldException(typeof(TInstance).FullName, name + " (" + typeof(TField).FullName + ")");
        }

        return AccessTools.FieldRefAccess<TInstance, TField>(name);
    }
}
