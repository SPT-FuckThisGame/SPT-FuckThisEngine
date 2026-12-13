using Audio.SpatialSystem;
using HarmonyLib;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Stops <c>WeaponSoundPlayer.UpdateMixerGroup</c> from throwing, and the shot from being lost, while the spatial
/// audio system does not exist.
/// </summary>
/// <remarks>
/// For another player's weapon <c>UpdateMixerGroup</c> reads <c>MonoBehaviourSingleton&lt;SpatialAudioSystem&gt;.Instance</c>,
/// which is null until the system is created and has no <c>Instantiated</c> check, unlike every sibling call in
/// <c>WeaponSoundPlayer</c>. <c>FireBullet</c> calls it before enqueueing the sample, so the resulting
/// <see cref="System.NullReferenceException"/> drops the whole shot.
/// </remarks>
internal static class SpatialAudioGuard
{
    /// <summary>Whether the guard is currently applied.</summary>
    internal static bool Active => Settings.Enabled.Value;

    /// <summary>Applies the patch.</summary>
    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(UpdateMixerGroupPatch)).Patch();
    }

    #region Harmony patches

    /// <summary>
    /// Skipping prefix, deliberately: it only skips when the spatial audio system is missing, which is exactly when
    /// the original would throw. The mixer group then stays as it is (the gunshot group set when the queue was
    /// borrowed) and the shot still plays.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.UpdateMixerGroup))]
    private static class UpdateMixerGroupPatch
    {
        private static bool Prefix(bool __runOriginal)
        {
            return __runOriginal && (!Active || MonoBehaviourSingleton<SpatialAudioSystem>.Instantiated);
        }
    }

    #endregion
}
