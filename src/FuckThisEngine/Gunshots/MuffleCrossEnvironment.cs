using System;
using System.Collections.Generic;
using Audio.Effects;
using Audio.ReverbSubsystem;
using Audio.SpatialSystem;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Caps the volume and the low-pass cutoff of far gunshots whose shooter and listener are in different environments
/// (one indoors, the other outdoors), on top of what the game's occlusion computed.
/// </summary>
/// <remarks>
/// <para>
/// Why vanilla leaves them nearly clear: the room graph knows the environments differ
/// (<c>SpatialAudioSystem.IsSourceAndListenerInDiffEnvironment</c>), but every room of a big building is one or two
/// portals from the outdoor common room, so the propagation score is about 0 yet positive, which switches the
/// obstruction off; the isolation factor, which would pull the volume and cutoff down, is 0. The occlusion effect is
/// then 0 to 0.2 and the cutoff 11 to 19 kHz at 500 m and more, while an outdoor shooter behind a building gets 2.8 to
/// 8.5 kHz.
/// </para>
/// <para>
/// Hook: a postfix on <c>CombinedSpatialAudioOccluder.ApplyOcclusionToSource</c>, the occluder of the player
/// containers. Both update paths reach it (the recompute loop in <c>OnUpdateOcclusionEffects</c> and
/// <c>ApplyCachedParamsToContainer</c>), and by the time it returns the vanilla targets are written, so the postfix
/// only lowers them. Because vanilla rewrites the targets on every update, nothing has to be restored when the
/// feature is switched off: the next update of the container writes the vanilla values and the postfix stays out.
/// </para>
/// <para>
/// A player container is shared by the player's voices, gear, footsteps and gunshots, so the postfix decides per
/// source: only <c>ReverbSuperSource</c>, which only the Gunshots group of <c>BetterAudio</c> is built from. The
/// occlusion effect, the mixer group choice (<c>OcclusionEffect &gt; 0.55</c>), the cached parameters and the high-pass
/// are not touched. The cutoff is clamped through <c>AudioEQFilterBase.SetTargetLowPassSettings</c> with the update's
/// own <c>updateImmediately</c>, and the volume through <c>SetOcclusionVolumeFactor</c>, so vanilla's smoothing
/// still runs towards the clamped targets. The reverb donors copy the direct volumes (see
/// <see cref="ReverbOcclusion"/>) and so follow the volume ceiling.
/// </para>
/// <para>
/// The cutoff and the volume ceilings interpolate between their near and far values by the same rule (see
/// <see cref="Ceiling"/>): a constant ratio per metre between the start and the far distance, which is log-frequency
/// for the cutoff and a constant number of dB per metre for the volume. The patch allocates nothing; the probe record
/// table only grows while the probe is recording.
/// </remarks>
internal static class MuffleCrossEnvironment
{
    /// <summary>What the last evaluation of a gunshot source found; read by the sound probe.</summary>
    internal readonly struct Record
    {
        /// <summary>Frame of the evaluation.</summary>
        internal readonly int Frame;

        /// <summary>Whether the clamp was applied (cross-environment and far enough).</summary>
        internal readonly bool Applied;

        /// <summary>Listener to source distance in metres, NaN when the environments do not differ.</summary>
        internal readonly float Distance;

        /// <summary>Low-pass target of the first filter as vanilla set it, NaN without a filter.</summary>
        internal readonly float VanillaLowPass;

        /// <summary>Occlusion volume factor as vanilla set it.</summary>
        internal readonly float VanillaVolume;

        /// <summary>Cutoff ceiling in Hz, NaN when not applied.</summary>
        internal readonly float CeilingLowPass;

        /// <summary>Volume factor ceiling, NaN when not applied.</summary>
        internal readonly float CeilingVolume;

        internal Record(int frame, bool applied, float distance, float vanillaLowPass, float vanillaVolume,
            float ceilingLowPass, float ceilingVolume)
        {
            Frame = frame;
            Applied = applied;
            Distance = distance;
            VanillaLowPass = vanillaLowPass;
            VanillaVolume = vanillaVolume;
            CeilingLowPass = ceilingLowPass;
            CeilingVolume = ceilingVolume;
        }
    }

    /// <summary>True while the sound probe wants a <see cref="Record"/> per evaluated source.</summary>
    internal static bool Recording;

    private static readonly Dictionary<int, Record> Records = new(16);

    private static AccessTools.FieldRef<BetterSource, bool> _includedRef;
    private static AccessTools.FieldRef<BetterSource, IAudioEQFilter[]> _filtersRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, float> _targetLpfRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, float> _targetLpfQRef;
    private static bool _faulted;

    /// <summary>Whether far cross-environment gunshots are currently clamped.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsMuffleCrossEnvironment.Value;

    /// <summary>Resolves the private members and applies the patch.</summary>
    internal static void Install(Harmony harmony)
    {
        // Resolve and validate the private fields now, not on the first shot.
        _includedRef = WeaponSoundMembers.Resolve<BetterSource, bool>("IncludedInOcclusionProcess");
        _filtersRef = WeaponSoundMembers.Resolve<BetterSource, IAudioEQFilter[]>("_audioFilters");
        _targetLpfRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, float>("_targetLpf");
        _targetLpfQRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, float>("_targetLpfQ");
        harmony.CreateClassProcessor(typeof(ApplyOcclusionToSourcePatch)).Patch();
    }

    /// <summary>Returns the last evaluation of <paramref name="source"/>, if the probe recorded one.</summary>
    internal static bool TryGetRecord(BetterSource source, out Record record)
    {
        if (source != null && Records.TryGetValue(source.GetInstanceID(), out record))
        {
            return true;
        }

        record = default;
        return false;
    }

    /// <summary>Forgets all records.</summary>
    internal static void ClearRecords()
    {
        Records.Clear();
    }

    #region Harmony patches

    /// <summary>
    /// The postfix runs after the vanilla targets of the source are set, for both the recompute and the cached path.
    /// </summary>
    [HarmonyPatch(typeof(CombinedSpatialAudioOccluder), nameof(CombinedSpatialAudioOccluder.ApplyOcclusionToSource))]
    private static class ApplyOcclusionToSourcePatch
    {
        private static void Postfix(CombinedSpatialAudioOccluder __instance, bool __runOriginal, BetterSource source,
            bool updateImmediately)
        {
            if (!__runOriginal || !Active || source is not ReverbSuperSource)
            {
                return;
            }

            try
            {
                Muffle(__instance, source, updateImmediately);
            }
            catch (Exception exception)
            {
                PatchFault.Report(ref _faulted, "Gunshot cross-environment muffling", exception);
            }
        }
    }

    #endregion

    private static void Muffle(CombinedSpatialAudioOccluder occluder, BetterSource source, bool updateImmediately)
    {
        // Vanilla's setters ignore a source that left the occlusion process (its filters and volume stay as they
        // were); calling the filter directly would not, so leave it alone too.
        if (!_includedRef(source))
        {
            return;
        }

        // The same test vanilla's SpatialAudioOccluder.ApplyOcclusionToSource makes, plus valid rooms: the empty
        // room of a container whose room is not resolved reports IsOutdoor, which would pass for a cross-environment
        // shooter.
        var system = occluder.AudioSystem;
        var sourceRoom = occluder.SourceContainer.CurrentAudioRoom;
        var listenerRoom = system.ListenerCurrentRoom;
        var distance = float.NaN;
        var applied = false;
        if (sourceRoom != null && sourceRoom.IsValid && listenerRoom != null && listenerRoom.IsValid
            && system.IsSourceAndListenerInDiffEnvironment(sourceRoom))
        {
            distance = Vector3.Distance(occluder.ListenerTransform.position, source.Position);
            applied = distance >= Settings.GunshotsCrossEnvMinDistance.Value;
        }

        var ceilingLowPass = applied
            ? Ceiling(distance, Settings.GunshotsCrossEnvLowpassNear.Value, Settings.GunshotsCrossEnvLowpassFar.Value)
            : float.NaN;
        var ceilingVolume = applied
            ? Ceiling(distance, Settings.GunshotsCrossEnvVolumeNear.Value, Settings.GunshotsCrossEnvVolumeFar.Value)
            : float.NaN;
        var vanillaVolume = source.OcclusionVolumeFactor;
        var vanillaLowPass = float.NaN;

        var filters = _filtersRef(source);
        for (var i = 0; i < filters.Length; i++)
        {
            if (filters[i] is not AudioEQFilterBase filter)
            {
                continue;
            }

            var target = _targetLpfRef(filter);
            if (float.IsNaN(vanillaLowPass))
            {
                vanillaLowPass = target;
            }

            if (applied && target > ceilingLowPass)
            {
                filter.SetTargetLowPassSettings(ceilingLowPass, _targetLpfQRef(filter), updateImmediately);
            }
        }

        if (applied && vanillaVolume > ceilingVolume)
        {
            source.SetOcclusionVolumeFactor(ceilingVolume);
        }

        if (Recording)
        {
            Records[source.GetInstanceID()] = new Record(Time.frameCount, applied, distance, vanillaLowPass,
                vanillaVolume, ceilingLowPass, ceilingVolume);
        }
    }

    /// <summary>
    /// A ceiling at <paramref name="distance"/> between a <paramref name="near"/> and a <paramref name="far"/> value
    /// (both above 0): the near value at the start distance, the far value from the far distance on, a constant ratio
    /// per metre in between. A far distance not beyond the start distance means the far value everywhere.
    /// </summary>
    private static float Ceiling(float distance, float near, float far)
    {
        var start = Settings.GunshotsCrossEnvMinDistance.Value;
        var span = Settings.GunshotsCrossEnvFarDistance.Value - start;
        var t = span > 0f ? Mathf.Clamp01((distance - start) / span) : 1f;
        return near * Mathf.Pow(far / near, t);
    }
}
