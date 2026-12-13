using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Audio.SpatialSystem;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// The <c>spatial</c> lines: whether the stereo gear clips are placed in 3D by the spatializer or pass through it,
/// measured against the mono footstep clips of the same player as the control.
/// </summary>
/// <remarks>
/// <para>
/// A postfix on <c>SimpleSource.Play</c> (every <c>Character</c> group source is a <c>ReverbSimpleSource</c>, which
/// calls the base) picks plays of other players' gear and step sounds, one at a time per source, and the pump
/// samples the source's output three times over about 120 ms in two independent ways: <c>AudioSource.GetOutputData</c>
/// on <c>source1</c> (channel 0 and 1), and a <see cref="SpatialProbeTap"/> script filter that the probe adds to the
/// source's object (it needs a play to attach, so a source's first sampled play has no tap result). Both are logged on
/// the same line, so a raid shows which of them sees the post-spatializer signal. The mono step is the check: a
/// spatialized mono clip to one side must show an L/R level difference that follows the azimuth; if it does not, the
/// observer is not downstream of the spatializer and the gear numbers say nothing.
/// </para>
/// </remarks>
internal static partial class SoundProbe
{
    /// <summary>Lines per raid for the spatial category: the setup line and the samples.</summary>
    private const int SpatialLineCap = 40;

    /// <summary>Samples taken from <c>GetOutputData</c> per channel and window (a power of two, 64 to 8192).</summary>
    private const int SpatialSamples = 1024;

    /// <summary>Plays sampled per player and kind (gear or step).</summary>
    private const int SpatialPerPlayerKind = 3;

    /// <summary>Samples running at the same time.</summary>
    private const int SpatialMaxActive = 4;

    /// <summary>Taps attached at the same time.</summary>
    private const int SpatialMaxTaps = 8;

    /// <summary>Sources nearer than this (m) are not sampled: the spatializer's near field and the 1.5 m gate.</summary>
    private const float SpatialMinDistance = 2f;

    /// <summary>Sources farther than this (m) are not sampled: gear and steps are inaudible there.</summary>
    private const float SpatialMaxDistance = 45f;

    /// <summary>Sources within this angle (degrees) of the view axis count as centred, at most one per kind is sampled.</summary>
    private const float SpatialCenterAngle = 10f;

    /// <summary>Seconds after which a sample is logged with whatever the tap collected.</summary>
    private const float SpatialTimeout = 0.7f;

    /// <summary>Seconds after the play at which the three <c>GetOutputData</c> windows are read.</summary>
    private static readonly float[] SpatialOffsets = { 0.02f, 0.07f, 0.12f };

    private static readonly float[] SpatialLeft = new float[SpatialSamples];
    private static readonly float[] SpatialRight = new float[SpatialSamples];
    private static readonly List<SpatialSample> SpatialActive = new();
    private static readonly Dictionary<int, SpatialProbeTap> SpatialTaps = new();
    private static readonly Dictionary<long, int> SpatialCounts = new();
    private static readonly int[] SpatialCenterUsed = new int[2];

    private static AccessTools.FieldRef<BetterSource, AudioGroupPreset> _presetRef;
    private static AccessTools.FieldRef<BetterSource, BaseSpatialAudioSource> _spatializerRef;
    private static SpatialProbePump _spatialPump;
    private static int _spatialSerial;
    private static bool _spatialSetupLogged;

    /// <summary>One window of summed squares and products of the left and right channel.</summary>
    private readonly struct SpatialWindow
    {
        internal readonly double Left;
        internal readonly double Right;
        internal readonly double Cross;
        internal readonly int Frames;

        internal SpatialWindow(double left, double right, double cross, int frames)
        {
            Left = left;
            Right = right;
            Cross = cross;
            Frames = frames;
        }
    }

    /// <summary>A running measurement of one gear or step play.</summary>
    private sealed class SpatialSample
    {
        internal BetterSource Source;
        internal AudioSource Audio;
        internal SpatialProbeTap Tap;
        internal string Kind;
        internal string Description;
        internal float Start;
        internal int Next;
        internal readonly SpatialWindow[] Output = new SpatialWindow[SpatialProbeTap.Windows];
    }

    private static void ResolveSpatialMembers()
    {
        _presetRef = WeaponSoundMembers.Resolve<BetterSource, AudioGroupPreset>("Preset");
        _spatializerRef = WeaponSoundMembers.Resolve<BetterSource, BaseSpatialAudioSource>("Spatializer");
    }

    /// <summary>Forgets the spatial bookkeeping of the previous raid.</summary>
    private static void ResetSpatialBudget()
    {
        SpatialActive.Clear();
        SpatialCounts.Clear();
        Array.Clear(SpatialCenterUsed, 0, SpatialCenterUsed.Length);
        _spatialSerial = 0;
        _spatialSetupLogged = false;
        if (_spatialPump != null)
        {
            _spatialPump.enabled = false;
        }
    }

    /// <summary>Removes the pump and every tap; the probe was switched off.</summary>
    private static void ShutdownSpatial()
    {
        SpatialActive.Clear();
        foreach (var tap in SpatialTaps.Values)
        {
            if (tap != null)
            {
                tap.Disarm();
                UnityEngine.Object.Destroy(tap);
            }
        }

        SpatialTaps.Clear();
        if (_spatialPump != null)
        {
            UnityEngine.Object.Destroy(_spatialPump.gameObject);
            _spatialPump = null;
        }

        SpatialCounts.Clear();
        Array.Clear(SpatialCenterUsed, 0, SpatialCenterUsed.Length);
    }

    #region Harmony patch

    /// <summary>
    /// The postfix runs after the clip is started (<c>PlayOneShot</c> for these sounds). First-person plays, which the
    /// game forces to stereo, are skipped.
    /// </summary>
    [HarmonyPatch(typeof(SimpleSource), nameof(SimpleSource.Play))]
    private static class SimpleSourcePlayPatch
    {
        private static void Postfix(SimpleSource __instance, AudioClip clip1, bool forceStereo, bool oneShot)
        {
            if (forceStereo || clip1 == null)
            {
                return;
            }

            try
            {
                BeginSpatialSample(__instance, clip1, oneShot);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    #endregion

    #region Sampling

    private static void BeginSpatialSample(SimpleSource source, AudioClip clip, bool oneShot)
    {
        if (!source.CanPlay || SpatialActive.Count >= SpatialMaxActive)
        {
            return;
        }

        var preset = _presetRef(source);
        if (preset == null || preset.Type != BetterAudio.AudioSourceGroupType.Character)
        {
            return;
        }

        var parent = source.transform.parent;
        var listener = SpatialListener();
        if (parent == null || listener == null || IsSampling(source))
        {
            return;
        }

        var local = listener.InverseTransformPoint(source.Position);
        var distance = local.magnitude;
        if (distance < SpatialMinDistance || distance > Math.Min(SpatialMaxDistance, source.MaxDistance))
        {
            return;
        }

        var gear = clip.name.StartsWith("gear", StringComparison.Ordinal);
        var kindIndex = gear ? 0 : 1;
        var azimuth = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        var elevation = Mathf.Atan2(local.y, Mathf.Sqrt(local.x * local.x + local.z * local.z)) * Mathf.Rad2Deg;

        SyncRaid();
        var key = ((long)parent.GetInstanceID() << 1) | (uint)kindIndex;
        SpatialCounts.TryGetValue(key, out var taken);
        if (taken >= SpatialPerPlayerKind || (Math.Abs(azimuth) < SpatialCenterAngle && SpatialCenterUsed[kindIndex] >= 1))
        {
            return;
        }

        if (!_spatialSetupLogged)
        {
            if (!Allow(Category.Spatial))
            {
                return;
            }

            _spatialSetupLogged = true;
            LogSpatialSetup(preset);
        }

        if (!Allow(Category.Spatial))
        {
            return;
        }

        SpatialCounts[key] = taken + 1;
        if (Math.Abs(azimuth) < SpatialCenterAngle)
        {
            SpatialCenterUsed[kindIndex]++;
        }

        var audio = source.source1;
        var sample = new SpatialSample
        {
            Source = source,
            Audio = audio,
            Kind = gear ? "gear" : "step",
            Start = Time.unscaledTime
        };
        sample.Tap = ArmTap(source, audio, out var tapNote);
        sample.Description = DescribeSpatialPlay(source, audio, clip, parent, oneShot, distance, azimuth, elevation, tapNote);
        SpatialActive.Add(sample);
        EnsureSpatialPump().enabled = true;
    }

    /// <summary>Whether the source already has a running sample.</summary>
    private static bool IsSampling(BetterSource source)
    {
        for (var i = 0; i < SpatialActive.Count; i++)
        {
            if (ReferenceEquals(SpatialActive[i].Source, source))
            {
                return true;
            }
        }

        return false;
    }

    private static Transform SpatialListener()
    {
        if (MonoBehaviourSingleton<SpatialAudioSystem>.Instantiated)
        {
            var transform = MonoBehaviourSingleton<SpatialAudioSystem>.Instance.ListenerTransform;
            if (transform != null)
            {
                return transform;
            }
        }

        var camera = CameraManager.Instance != null ? CameraManager.Instance.Camera : null;
        return camera != null ? camera.transform : null;
    }

    /// <summary>
    /// Arms the source's tap, or attaches one (up to <see cref="SpatialMaxTaps"/>): a new tap starts to listen with the
    /// next play, so the sample that attaches it has no tap result.
    /// </summary>
    private static SpatialProbeTap ArmTap(BetterSource source, AudioSource audio, out string note)
    {
        var id = source.GetInstanceID();
        if (SpatialTaps.TryGetValue(id, out var tap) && tap != null)
        {
            tap.Arm();
            note = "armed";
            return tap;
        }

        if (SpatialTaps.Count < SpatialMaxTaps)
        {
            SpatialTaps[id] = audio.gameObject.AddComponent<SpatialProbeTap>();
            note = "attached";
        }
        else
        {
            note = "none";
        }

        return null;
    }

    private static SpatialProbePump EnsureSpatialPump()
    {
        if (_spatialPump == null)
        {
            var host = new GameObject("FuckThisEngine.SpatialProbe");
            UnityEngine.Object.DontDestroyOnLoad(host);
            _spatialPump = host.AddComponent<SpatialProbePump>();
        }

        return _spatialPump;
    }

    /// <summary>Advances every running sample; called by <see cref="SpatialProbePump"/> each frame.</summary>
    internal static void PumpSpatial()
    {
        var now = Time.unscaledTime;
        for (var i = SpatialActive.Count - 1; i >= 0; i--)
        {
            var sample = SpatialActive[i];
            bool finished;
            try
            {
                finished = AdvanceSpatial(sample, now);
            }
            catch (Exception exception)
            {
                Fault(exception);
                finished = true;
            }

            if (finished)
            {
                SpatialActive.RemoveAt(i);
            }
        }

        if (SpatialActive.Count == 0 && _spatialPump != null)
        {
            _spatialPump.enabled = false;
        }
    }

    /// <summary>Takes the windows that are due and writes the line when all are in. Returns true when the sample is over.</summary>
    private static bool AdvanceSpatial(SpatialSample sample, float now)
    {
        if (sample.Audio == null)
        {
            return true;
        }

        var elapsed = now - sample.Start;
        while (sample.Next < SpatialProbeTap.Windows && elapsed >= SpatialOffsets[sample.Next])
        {
            sample.Output[sample.Next] = ReadOutput(sample.Audio);
            sample.Next++;
        }

        if (sample.Next < SpatialProbeTap.Windows || (sample.Tap != null && !sample.Tap.Finished && elapsed < SpatialTimeout))
        {
            return false;
        }

        LogSpatialSample(sample);
        return true;
    }

    /// <summary>Reads the latest block of the source's output for the left and the right channel.</summary>
    private static SpatialWindow ReadOutput(AudioSource audio)
    {
        audio.GetOutputData(SpatialLeft, 0);
        audio.GetOutputData(SpatialRight, 1);
        double left = 0;
        double right = 0;
        double cross = 0;
        for (var i = 0; i < SpatialSamples; i++)
        {
            double l = SpatialLeft[i];
            double r = SpatialRight[i];
            left += l * l;
            right += r * r;
            cross += l * r;
        }

        return new SpatialWindow(left, right, cross, SpatialSamples);
    }

    #endregion

    #region Lines

    private static void LogSpatialSetup(AudioGroupPreset preset)
    {
        var configuration = AudioSettings.GetConfiguration();
        Plugin.Log.LogInfo("[probe] spatial setup spatializerPlugin=" + AudioSettings.GetSpatializerPluginName()
            + " speakerMode=" + configuration.speakerMode + " sampleRate=" + configuration.sampleRate
            + " dspBufferSize=" + configuration.dspBufferSize
            + " | Character preset: spatialBlend=" + Format(preset.SpatialBlend, "0.00")
            + " steamSpatialize=" + preset.SteamSpatialize + " hrtfIntensity=" + Format(preset.HrtfIntensity, "0.00")
            + " directBinaural=" + preset.DirectBinaural + " disableBinauralByDist=" + preset.DisableBinauralByDist
            + " | samples: out = GetOutputData " + SpatialSamples + " samples of channel 0 and 1 at +"
            + string.Join("/", Array.ConvertAll(SpatialOffsets, offset => Format(offset * 1000f, "0"))) + " ms after the play; tap = script filter "
            + SpatialProbeTap.Windows + " x " + SpatialProbeTap.FramesPerWindow + " frames from the play on. Per window: L/R level in dB, d = L-R in dB, "
            + "c = L/R correlation; az > 0 is to the listener's right, so a spatialized source there has d < 0.");
    }

    private static string DescribeSpatialPlay(BetterSource source, AudioSource audio, AudioClip clip, Transform parent, bool oneShot,
        float distance, float azimuth, float elevation, string tapNote)
    {
        var builder = new StringBuilder(384);
        builder.Append(" player=").Append(parent.name).Append('#').Append(parent.GetInstanceID())
            .Append(" src=").Append(source.GetInstanceID())
            .Append(" localY=").Append(Format(source.transform.localPosition.y, "0.00"))
            .Append(" clip=").Append(clip.name)
            .Append(" ch=").Append(clip.channels)
            .Append(" rate=").Append(clip.frequency)
            .Append(" len=").Append(Format(clip.length, "0.00"))
            .Append(" oneShot=").Append(oneShot)
            .Append(" dist=").Append(Format(distance, "0.0"))
            .Append(" az=").Append(Format(azimuth, "0.0"))
            .Append(" el=").Append(Format(elevation, "0.0"))
            .Append(" spatialize=").Append(audio.spatialize)
            .Append(" postFx=").Append(audio.spatializePostEffects)
            .Append(" blend=").Append(Format(audio.spatialBlend, "0.00"))
            .Append(" spread=").Append(Format(audio.spread, "0"))
            .Append(" vol=").Append(Format(audio.volume, "0.000"));
        try
        {
            var spatializer = _spatializerRef(source);
            builder.Append(" enableSpat=").Append(source.EnableSpatialization)
                .Append(" hrtf=").Append(Format(source.HrtfIntensity, "0.00"))
                .Append(" directSound=").Append(spatializer.DirectSoundEnabled);
        }
        catch (Exception exception)
        {
            builder.Append(" spatializer=unreadable(").Append(exception.GetType().Name).Append(')');
        }

        return builder.Append(" tap=").Append(tapNote).ToString();
    }

    private static void LogSpatialSample(SpatialSample sample)
    {
        var builder = new StringBuilder(640);
        builder.Append("[probe] spatial ").Append(sample.Kind).Append(" #").Append(++_spatialSerial).Append(sample.Description)
            .Append(" | out:");
        for (var i = 0; i < SpatialProbeTap.Windows; i++)
        {
            builder.Append(i == 0 ? " " : " | ");
            AppendSpatialWindow(builder, sample.Output[i]);
        }

        var tap = sample.Tap;
        if (tap != null)
        {
            builder.Append(" | tap(ch=").Append(tap.Channels).Append(", windows=").Append(tap.WindowsDone).Append("):");
            for (var i = 0; i < SpatialProbeTap.Windows; i++)
            {
                builder.Append(i == 0 ? " " : " | ");
                AppendSpatialWindow(builder, i < tap.WindowsDone
                    ? new SpatialWindow(tap.SumLeft[i], tap.SumRight[i], tap.SumCross[i], tap.Frames[i])
                    : default);
            }

            tap.Disarm();
        }

        Plugin.Log.LogInfo(builder.ToString());
    }

    private static void AppendSpatialWindow(StringBuilder builder, SpatialWindow window)
    {
        if (window.Frames <= 0)
        {
            builder.Append("n/a");
            return;
        }

        var left = Decibels(window.Left / window.Frames);
        var right = Decibels(window.Right / window.Frames);
        builder.Append(FormatDecibels(left)).Append('/').Append(FormatDecibels(right));
        builder.Append(" d=").Append(double.IsInfinity(left) || double.IsInfinity(right) ? "n/a" : Format(left - right, "0.0"));
        builder.Append(" c=");
        if (window.Left > 0 && window.Right > 0)
        {
            builder.Append(Format(window.Cross / Math.Sqrt(window.Left * window.Right), "0.00"));
        }
        else
        {
            builder.Append("n/a");
        }
    }

    /// <summary>Power level in dB of a mean square, negative infinity for silence.</summary>
    private static double Decibels(double meanSquare)
    {
        return meanSquare < 1e-14 ? double.NegativeInfinity : 10.0 * Math.Log10(meanSquare);
    }

    private static string FormatDecibels(double value)
    {
        return double.IsInfinity(value) ? "-inf" : value.ToString("0.0", CultureInfo.InvariantCulture);
    }

    #endregion
}
