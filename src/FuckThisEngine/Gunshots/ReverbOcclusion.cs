using System;
using System.Collections.Generic;
using Audio.ReverbSubsystem;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Makes the reverb donor sources of gunshots follow the volume of the direct sources, which carries the
/// occlusion factor.
/// </summary>
/// <remarks>
/// <para>
/// Every gunshot queue source is a <c>ReverbSuperSource</c> (the Gunshots group of <c>BetterAudio</c> is built from
/// that type alone): two direct <c>AudioSource</c>s (<c>source1</c>, <c>source2</c>, the two clips of a distance
/// band) and, when reverb is on without spatialization, two donor sources (<c>_reverbSourceA</c>,
/// <c>_reverbSourceB</c>) that play the same clips through the reverb spatializer.
/// </para>
/// <para>
/// Before: the direct sources' volume is recomputed every frame by <c>UpdateSourceVolume</c> (a lerp towards
/// <c>PreOcclusionVolume * OcclusionVolumeFactor * FadeFactor</c>, and the same with the second clip's volume for
/// <c>source2</c>) while the sources are included in the occlusion process. The donors get their volume twice and
/// never follow: <c>PlayScheduledInternal</c> copies the direct volume once when a sample is scheduled (bank
/// <c>BaseVolume</c> times balance times the occlusion factor of that instant), and
/// <c>ReverbSuperSource.Balance</c> overwrites it with the raw blend value <c>p</c> / <c>1 - p</c> (no
/// <c>BaseVolume</c>, no occlusion, no fade) whenever the listener distance changed during a distance-band blend.
/// After: every frame, while a sample plays, donor A takes <c>source1.volume</c> and donor B
/// <c>source2.volume</c>, so the reverb gets exactly what the direct sound gets: base volume, preset volume,
/// balance, occlusion factor and fade, with the same smoothing. When the direct sources are not occlusion-updated
/// (first person, or after the occlusion release) their volume is constant and so is the donors'.
/// </para>
/// <para>
/// Hook choice: <c>UpdateSourceVolume</c> is inherited from <c>SuperSource</c> and runs for every source in the
/// game; a patch there would tax all of them. <c>ReverbSuperSource.PlayScheduled</c> is declared on the reverb
/// type alone and runs once per scheduled gunshot sample: its postfix registers the source in a small list, and a
/// component that is enabled only while the list is not empty copies the volumes in <c>LateUpdate</c> (after the
/// game's static update has refreshed the direct sources), writing only what changed. Steady cost while no
/// gunshot plays: none.
/// </para>
/// </remarks>
internal static class ReverbOcclusion
{
    private static readonly List<ReverbSuperSource> Tracked = new(8);

    private static ReverbDonorPump _pump;
    private static bool _faulted;

    /// <summary>Whether donors are currently registered and followed.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsOccludeReverb.Value;

    /// <summary>Adds the (initially disabled) pump to <paramref name="host"/> and applies the patch.</summary>
    internal static void Install(Harmony harmony, GameObject host)
    {
        _pump = host.AddComponent<ReverbDonorPump>();
        _pump.enabled = false;
        harmony.CreateClassProcessor(typeof(PlayScheduledPatch)).Patch();
        Settings.Enabled.SettingChanged += OnSettingChanged;
        Settings.GunshotsOccludeReverb.SettingChanged += OnSettingChanged;
    }

    /// <summary>Whether <paramref name="source"/> is registered, for the probe.</summary>
    internal static bool IsTracked(ReverbSuperSource source)
    {
        return Tracked.Contains(source);
    }

    /// <summary>Copies the direct volumes to the donors of every registered source. Called by the pump every frame.</summary>
    internal static void FollowAll()
    {
        // Backwards, so a finished source can be swapped out without skipping the one that replaces it.
        for (var i = Tracked.Count - 1; i >= 0; i--)
        {
            if (Follow(Tracked[i]))
            {
                continue;
            }

            var last = Tracked.Count - 1;
            Tracked[i] = Tracked[last];
            Tracked.RemoveAt(last);
        }

        if (Tracked.Count == 0)
        {
            _pump.enabled = false;
        }
    }

    /// <summary>Returns false when the source plays no donors any more and can be dropped.</summary>
    private static bool Follow(ReverbSuperSource source)
    {
        // A destroyed source compares equal to null; a stopped one disables its donors in OnStop.
        if (source == null || source.PlayBackState != BetterSource.EPlayBackState.Playing || !source._reverbSourceA.enabled)
        {
            return false;
        }

        Copy(source.source1, source._reverbSourceA);
        Copy(source.source2, source._reverbSourceB);
        return true;
    }

    private static void Copy(AudioSource direct, AudioSource donor)
    {
        var volume = direct.volume;
        if (donor.volume != volume)
        {
            donor.volume = volume;
        }
    }

    private static void Track(ReverbSuperSource source)
    {
        if (!Tracked.Contains(source))
        {
            Tracked.Add(source);
        }

        if (!_pump.enabled)
        {
            _pump.enabled = true;
        }
    }

    private static void OnSettingChanged(object sender, EventArgs args)
    {
        if (Active)
        {
            return;
        }

        // The donors keep their last volume until their sample ends; the next sample of the game sets them again.
        Tracked.Clear();
        _pump.enabled = false;
    }

    #region Harmony patches

    /// <summary>
    /// Postfix on <c>ReverbSuperSource.PlayScheduled</c>: registers the source when its donors were started.
    /// <c>base.PlayScheduled</c> has set the playback state and the direct volume by then, and
    /// <c>PlayScheduledInternal</c> has copied it to the donors, so the first frame already matches.
    /// </summary>
    [HarmonyPatch(typeof(ReverbSuperSource), nameof(ReverbSuperSource.PlayScheduled))]
    private static class PlayScheduledPatch
    {
        private static void Postfix(ReverbSuperSource __instance)
        {
            if (!Active)
            {
                return;
            }

            try
            {
                if (__instance._reverbSourceA.enabled)
                {
                    Track(__instance);
                }
            }
            catch (Exception exception)
            {
                PatchFault.Report(ref _faulted, "Gunshot reverb occlusion", exception);
            }
        }
    }

    #endregion
}
