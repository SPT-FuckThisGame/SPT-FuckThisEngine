using System;
using System.Collections.Generic;
using System.Text;
using Audio.Effects;
using Audio.SpatialSystem;
using EFT;
using EFT.EnvironmentEffect;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Audio;

namespace FuckThisEngine.Gunshots;

internal static partial class SoundProbe
{
    /// <summary>Distance (metres) from which a played shot of another player is a room-line candidate on its own.</summary>
    private const float RoomFarDistance = 100f;

    /// <summary>Tracked shots per raid that are far or whose shooter and listener environments differ.</summary>
    private const int RoomPriorityShots = 25;

    /// <summary>Tracked shots per raid that are near and in the same environment, as a baseline.</summary>
    private const int RoomBaselineShots = 10;

    /// <summary>Tracked shots per raid for one weapon, so a single bot cannot take the whole budget.</summary>
    private const int RoomShotsPerShooter = 5;

    /// <summary>Preset lines per raid: one, and one more if another source group's settings object shows up.</summary>
    private const int RoomPresetLines = 2;

    /// <summary>Room lines per raid: a fire-time line and a release line for every tracked shot, plus the preset lines.</summary>
    private const int RoomLineCap = 2 * (RoomPriorityShots + RoomBaselineShots) + RoomPresetLines;

    private const int NoRoom = int.MinValue;

    /// <summary>The shots that got a fire-time room line and still wait for their release line, by weapon sound player.</summary>
    private static readonly Dictionary<int, RoomShot> RoomShots = new();

    /// <summary>Tracked shots per weapon sound player this raid.</summary>
    private static readonly Dictionary<int, int> RoomShooterShots = new();

    private static AccessTools.FieldRef<WeaponSoundPlayer, AudioMixerGroup> _mixerGroupRef;
    private static AccessTools.FieldRef<SpatialAudioSystem, Dictionary<int, SoundOcclusionProcessor>> _processorsRef;
    private static AccessTools.FieldRef<BetterSource, IAudioEQFilter[]> _filtersRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, float> _currentLpfRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, float> _targetLpfRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, float> _currentHpfRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, float> _targetHpfRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, bool> _lowPassEnabledRef;
    private static AccessTools.FieldRef<AudioEQFilterBase, bool> _highPassEnabledRef;
    private static AudioGroupOcclusionSettings _roomPreset;
    private static int _roomPriorityUsed;
    private static int _roomBaselineUsed;
    private static int _roomSerial;
    private static int _roomPresetLines;
    private static bool _roomPriorityAnnounced;
    private static bool _roomBaselineAnnounced;

    /// <summary>The numbers a release line compares with the ones read when the shot was fired.</summary>
    private sealed class RoomMark
    {
        internal float Occlusion = float.NaN;
        internal float LowPass = float.NaN;
        internal string Group = "n/a";
        internal int ShooterRoom = NoRoom;
        internal int ListenerRoom = NoRoom;
    }

    /// <summary>A shot with a fire-time room line.</summary>
    private sealed class RoomShot
    {
        internal int Serial;
        internal double Dsp;
        internal RoomMark Mark;
    }

    /// <summary>What the spatial audio system holds for one weapon sound player.</summary>
    private sealed class RoomContext
    {
        internal SpatialAudioSystem System;
        internal int PlayerId = -1;
        internal AudioSourceContainer Container;
        internal SoundOcclusionProcessor Processor;
        internal BetterSource Source;
        internal BetterSource Second;
    }

    /// <summary>Resolves the private members the room lines read; called from <see cref="Install"/>.</summary>
    private static void ResolveRoomMembers()
    {
        _mixerGroupRef = WeaponSoundMembers.Resolve<WeaponSoundPlayer, AudioMixerGroup>("_currentMixerGroup");
        _processorsRef = WeaponSoundMembers.Resolve<SpatialAudioSystem, Dictionary<int, SoundOcclusionProcessor>>("_registeredPlayerProcessors");
        _filtersRef = WeaponSoundMembers.Resolve<BetterSource, IAudioEQFilter[]>("_audioFilters");
        _currentLpfRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, float>("_currentLpf");
        _targetLpfRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, float>("_targetLpf");
        _currentHpfRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, float>("_currentHpf");
        _targetHpfRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, float>("_targetHpf");
        _lowPassEnabledRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, bool>("_lowPassEnabled");
        _highPassEnabledRef = WeaponSoundMembers.Resolve<AudioEQFilterBase, bool>("_highPassEnabled");
    }

    /// <summary>Forgets the room bookkeeping of the previous raid.</summary>
    private static void ResetRoomBudget()
    {
        RoomShots.Clear();
        RoomShooterShots.Clear();
        _roomPreset = null;
        _roomPriorityUsed = 0;
        _roomBaselineUsed = 0;
        _roomSerial = 0;
        _roomPresetLines = 0;
        _roomPriorityAnnounced = false;
        _roomBaselineAnnounced = false;
    }

    #region Harmony patch

    /// <summary>
    /// <c>Release</c>: the queue is about to go back to the pool and the weapon forgets it. The prefix reads its
    /// sources while the weapon still holds them.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.Release))]
    private static class ReleaseQueuePatch
    {
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            try
            {
                LogRoomRelease(__instance);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    #endregion

    #region Room lines

    /// <summary>
    /// Writes the fire-time room line of a played shot of another player when it is far, when shooter and listener
    /// environments differ, or as one of a few near same-environment baselines.
    /// </summary>
    private static void LogRoomShot(WeaponSoundPlayer player, SoundBank bank)
    {
        if (PointOfView(player) == "first")
        {
            return;
        }

        var id = player.GetInstanceID();
        RoomShooterShots.TryGetValue(id, out var shooterShots);
        if (shooterShots >= RoomShotsPerShooter)
        {
            return;
        }

        var distance = DistanceOf(player);
        var shooterEnvironment = ShooterEnvironmentOf(player);
        var listenerEnvironment = ListenerEnvironmentOf();
        var far = distance >= RoomFarDistance;
        var different = shooterEnvironment.HasValue && listenerEnvironment.HasValue && shooterEnvironment != listenerEnvironment;
        var priority = far || different;
        if (priority ? _roomPriorityUsed >= RoomPriorityShots : _roomBaselineUsed >= RoomBaselineShots)
        {
            AnnounceRoomShotCap(priority);
            return;
        }

        var queue = WeaponSoundMembers.Queue(player);
        var context = ReadRoomContext(player, queue);
        LogRoomPreset(context.Source?.SpatialSettings);
        if (!Allow(Category.Room))
        {
            return;
        }

        if (priority)
        {
            _roomPriorityUsed++;
        }
        else
        {
            _roomBaselineUsed++;
        }

        RoomShooterShots[id] = shooterShots + 1;
        var serial = ++_roomSerial;

        var state = new StringBuilder(640);
        var mark = AppendState(state, player, context);
        RoomShots[id] = new RoomShot { Serial = serial, Dsp = AudioSettings.dspTime, Mark = mark };

        var builder = new StringBuilder(1280);
        builder.Append("[probe] room fire #").Append(serial)
            .Append(" why=").Append(far ? (different ? "far+diffEnv" : "far") : different ? "diffEnv" : "baseline")
            .Append(" w=").Append(player.name)
            .Append(" id=").Append(context.PlayerId)
            .Append(" dist=").Append(Format(distance, "0.0"))
            .Append(" bank=").Append(bank != null ? bank.name : "null")
            .Append(" clips=").Append(PickedClips())
            .Append(" shooterEnv=").Append(shooterEnvironment?.ToString() ?? "n/a")
            .Append(" listenerEnv=").Append(listenerEnvironment?.ToString() ?? "n/a")
            .Append(" envDiff=").Append(different)
            .Append(" mixerGunsLpf=").Append(MixerValue("GunsLowPassFilter"));
        AppendRooms(builder, context);
        builder.Append(state);
        Plugin.Log.LogInfo(builder.ToString());
    }

    /// <summary>Writes the release line of a shot that got a fire-time room line: the same state, read again.</summary>
    private static void LogRoomRelease(WeaponSoundPlayer player)
    {
        if (RoomShots.Count == 0)
        {
            return;
        }

        var id = player.GetInstanceID();
        if (!RoomShots.TryGetValue(id, out var shot))
        {
            return;
        }

        RoomShots.Remove(id);
        var queue = WeaponSoundMembers.Queue(player);
        if (queue == null || !Allow(Category.Room))
        {
            return;
        }

        var dsp = AudioSettings.dspTime;
        var state = new StringBuilder(640);
        var now = AppendState(state, player, ReadRoomContext(player, queue));
        var was = shot.Mark;
        var changed = Differs(now.Occlusion, was.Occlusion, 0.001f) || Differs(now.LowPass, was.LowPass, 1f)
            || now.Group != was.Group || now.ShooterRoom != was.ShooterRoom || now.ListenerRoom != was.ListenerRoom;

        var builder = new StringBuilder(960);
        builder.Append("[probe] room release #").Append(shot.Serial)
            .Append(" w=").Append(player.name)
            .Append(" age=").Append(Format(dsp - shot.Dsp, "0.000"))
            .Append(" late=").Append(Format(dsp - WeaponSoundMembers.ReleaseTime(player), "0.000"))
            .Append(" changed=").Append(changed)
            .Append(" was: occ=").Append(Format(was.Occlusion, "0.000"))
            .Append(" lpf=").Append(Format(was.LowPass, "0"))
            .Append(" group=").Append(was.Group)
            .Append(" rooms=").Append(RoomId(was.ShooterRoom)).Append('/').Append(RoomId(was.ListenerRoom))
            .Append(" now:").Append(state);
        Plugin.Log.LogInfo(builder.ToString());
    }

    private static void AnnounceRoomShotCap(bool priority)
    {
        if (priority ? _roomPriorityAnnounced : _roomBaselineAnnounced)
        {
            return;
        }

        if (priority)
        {
            _roomPriorityAnnounced = true;
            Notice("room shots that are far or in another environment reached their cap of " + RoomPriorityShots + " for this raid.");
        }
        else
        {
            _roomBaselineAnnounced = true;
            Notice("room baseline shots (near, same environment) reached their cap of " + RoomBaselineShots + " for this raid.");
        }
    }

    private static bool Differs(float a, float b, float tolerance)
    {
        return float.IsNaN(a) != float.IsNaN(b) || Math.Abs(a - b) > tolerance;
    }

    private static string RoomId(int id)
    {
        return id == NoRoom ? "n/a" : id.ToString();
    }

    /// <summary>The clips of the first pick the shot made, as written in its bank line.</summary>
    private static string PickedClips()
    {
        if (_pickCount == 0)
        {
            return "none";
        }

        var pick = Picks[0];
        return (pick.Clip1 != null ? pick.Clip1.name : "null") + "/" + (pick.Clip2 != null ? pick.Clip2.name : "null")
            + (_pickCount > 1 ? " (+" + (_pickCount - 1) + " more pick)" : string.Empty);
    }

    private static string MixerValue(string parameter)
    {
        if (!MonoBehaviourSingleton<BetterAudio>.Instantiated)
        {
            return "n/a";
        }

        var master = MonoBehaviourSingleton<BetterAudio>.Instance.Master;
        return master != null && master.GetFloat(parameter, out var value) ? Format(value, "0") : "n/a";
    }

    private static EnvironmentType? ShooterEnvironmentOf(WeaponSoundPlayer player)
    {
        try
        {
            return WeaponSoundMembers.Bridge(player).Environment;
        }
        catch (NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>The environment of the local player's indoor trigger, which also picks the mixer snapshot.</summary>
    private static EnvironmentType? ListenerEnvironmentOf()
    {
        var manager = EnvironmentManager.Instance;
        return manager != null ? (EnvironmentType?)manager.Environment : null;
    }

    private static RoomContext ReadRoomContext(WeaponSoundPlayer player, SuperBetterAudioQueue queue)
    {
        var context = new RoomContext();
        if (queue?.AudioSources is { Length: > 0 } sources)
        {
            context.Source = sources[0];
            context.Second = sources.Length > 1 ? sources[1] : null;
        }

        if (!MonoBehaviourSingleton<SpatialAudioSystem>.Instantiated)
        {
            return context;
        }

        context.System = MonoBehaviourSingleton<SpatialAudioSystem>.Instance;
        try
        {
            context.PlayerId = WeaponSoundMembers.Bridge(player).iPlayer.Id;
            context.System.TryGetPlayerAudioContainer(context.PlayerId, out context.Container);
            _processorsRef(context.System).TryGetValue(context.PlayerId, out context.Processor);
        }
        catch (NullReferenceException)
        {
            // The observed-player bridge dereferences several objects that may be gone; the lines show what was found.
        }

        return context;
    }

    #endregion

    #region Room state

    /// <summary>
    /// Appends the rooms, and what the spatial audio system derives from them, for the fire-time line: the shooter's
    /// and the listener's audio room, the environment, isolation and route values <c>CalculateFinalOcclusionParams</c>
    /// feeds on, and the system's own verdict on whether the two are in different environments.
    /// </summary>
    private static void AppendRooms(StringBuilder builder, RoomContext context)
    {
        var system = context.System;
        if (system == null)
        {
            builder.Append(" rooms=n/a(no spatial audio system)");
            return;
        }

        try
        {
            var listenerRoom = system.ListenerCurrentRoom;
            var shooterRoom = context.Container?.CurrentAudioRoom;
            builder.Append(" shooterRoom=").Append(DescribeRoom(shooterRoom))
                .Append(" listenerRoom=").Append(DescribeRoom(listenerRoom))
                .Append(" propagationDepth=").Append(system.PropagationDepth);
            if (shooterRoom == null || listenerRoom == null)
            {
                return;
            }

            var settings = context.Source?.SpatialSettings;
            builder.Append(" sameRoom=").Append(shooterRoom.ID == listenerRoom.ID)
                .Append(" roomDiffEnv=").Append(system.IsSourceAndListenerInDiffEnvironment(shooterRoom))
                .Append(" envFactor=").Append(settings != null ? Format(system.GetEnvironmentFactor(shooterRoom, settings), "0.00") : "n/a")
                .Append(" isolation=").Append(Format(system.GetIsolationFactor(shooterRoom), "0.00"))
                .Append(" route=");
            if (shooterRoom.IsValid && listenerRoom.IsValid)
            {
                builder.Append(system.TryGetMatchingRoomPair(shooterRoom, out var pair) ? pair.ShortestRouteLength.ToString() : "none");
            }
            else
            {
                builder.Append("n/a");
            }
        }
        catch (NullReferenceException)
        {
            builder.Append(" rooms=n/a(room storage not ready)");
        }
    }

    private static string DescribeRoom(ISpatialAudioRoom room)
    {
        if (room == null)
        {
            return "null";
        }

        return room.ID + ":" + room.Name + "[" + room.Type + " out=" + room.IsOutdoor + " iso=" + room.IsIsolated
            + " valid=" + room.IsValid + "]";
    }

    /// <summary>
    /// Appends the state read on both the fire-time and the release line: what the occlusion gave the source, the
    /// filters, the mixer group and the container and occluder numbers behind them. Returns what a later reading
    /// is compared with.
    /// </summary>
    private static RoomMark AppendState(StringBuilder builder, WeaponSoundPlayer player, RoomContext context)
    {
        var mark = new RoomMark();
        var source = context.Source;
        mark.Occlusion = source != null ? source.OcclusionVolumeFactor : float.NaN;
        builder.Append(" occ=").Append(Format(mark.Occlusion, "0.000")).Append('/')
            .Append(Format(context.Second != null ? context.Second.OcclusionVolumeFactor : float.NaN, "0.000"));
        AppendFilters(builder, source, mark);
        AppendClamp(builder, source);

        var group = _mixerGroupRef(player);
        mark.Group = group != null ? group.name : "null";
        builder.Append(" group=").Append(mark.Group).Append(" occludedToListener=").Append(player.IsOccludedToListener);

        var container = context.Container;
        if (container == null)
        {
            builder.Append(" container=none");
        }
        else
        {
            mark.ShooterRoom = container.CurrentAudioRoom != null ? container.CurrentAudioRoom.ID : NoRoom;
            builder.Append(" container: effect=").Append(Format(container.OcclusionEffect, "0.000"))
                .Append(" obstruction=").Append(Format(container.ObstructionEffect, "0.000"))
                .Append(" propagation=").Append(Format(container.PropagationEffect, "0.000"))
                .Append(" valid=").Append(container.IsValid)
                .Append(" sources=").Append(container.Count)
                .Append(" outOfHearing=").Append(container.IsOutOfHearingRange)
                .Append(" maxDist=").Append(Format(container.MaxDistance, "0"));
        }

        var listenerRoom = context.System?.ListenerCurrentRoom;
        mark.ListenerRoom = listenerRoom != null ? listenerRoom.ID : NoRoom;
        builder.Append(" rooms=").Append(RoomId(mark.ShooterRoom)).Append('/').Append(RoomId(mark.ListenerRoom));

        var processor = context.Processor;
        if (processor == null)
        {
            builder.Append(" processor=none");
            return mark;
        }

        builder.Append(" processor: priority=").Append(processor.Priority);
        var occluder = processor._occluder;
        if (occluder == null)
        {
            return mark;
        }

        builder.Append(" occluder: effect=").Append(Format(occluder.OcclusionEffect, "0.000"))
            .Append(" obstruction=").Append(Format(occluder.ObstructionEffect, "0.000"))
            .Append(" propagation=").Append(Format(occluder.PropagationEffect, "0.000"))
            .Append(" propagationActive=").Append(occluder.IsPropagationActive);
        var parameters = occluder.CurrentParameters;
        if (parameters != null)
        {
            builder.Append(" params: isolation=").Append(Format(parameters.IsolationFactor, "0.00"))
                .Append(" obstructionVol=").Append(Format(parameters.ObstructionVolumeFactor, "0.000"))
                .Append(" propagationVol=").Append(Format(parameters.PropagationVolumeFactor, "0.000"))
                .Append(" volume=").Append(Format(parameters.OcclusionVolumeFactor, "0.000"))
                .Append(" distancePct=").Append(Format(parameters.DistancePercentage, "0.00"))
                .Append(" hiCut=").Append(Format(parameters.DistanceHiCutFrequency, "0"))
                .Append(" loCut=").Append(Format(parameters.DistanceLowCutFrequency, "0"));
        }

        return mark;
    }

    /// <summary>
    /// Appends the low-pass and high-pass state of the source's first EQ filter: <c>current/target/applied</c> cutoff
    /// (the filter's own lerped value, the value the occluder asked for, the cutoff on the Unity filter component) and
    /// <c>flag/component</c> for whether the filter is on.
    /// </summary>
    private static void AppendFilters(StringBuilder builder, BetterSource source, RoomMark mark)
    {
        var filters = source != null ? _filtersRef(source) : null;
        builder.Append(" filters=").Append(filters?.Length ?? 0);
        if (filters is not { Length: > 0 } || filters[0] is not AudioEQFilterBase filter)
        {
            return;
        }

        var builtin = filter as AudioBuiltinEQFilter;
        var lowPass = builtin != null ? builtin._lowPassFilter : null;
        var highPass = builtin != null ? builtin._highPassFilter : null;
        mark.LowPass = lowPass != null ? lowPass.cutoffFrequency : _currentLpfRef(filter);
        builder.Append(" lpf=").Append(Format(_currentLpfRef(filter), "0")).Append('/').Append(Format(_targetLpfRef(filter), "0"))
            .Append('/').Append(lowPass != null ? Format(lowPass.cutoffFrequency, "0") : "n/a")
            .Append(" lpfOn=").Append(_lowPassEnabledRef(filter)).Append('/').Append(lowPass != null ? lowPass.enabled.ToString() : "n/a")
            .Append(" hpf=").Append(Format(_currentHpfRef(filter), "0")).Append('/').Append(Format(_targetHpfRef(filter), "0"))
            .Append('/').Append(highPass != null ? Format(highPass.cutoffFrequency, "0") : "n/a")
            .Append(" hpfOn=").Append(_highPassEnabledRef(filter)).Append('/').Append(highPass != null ? highPass.enabled.ToString() : "n/a");
    }

    /// <summary>
    /// Appends what the cross-environment muffle did to the source at its last occlusion update: <c>on</c> when the
    /// clamp was applied, <c>off</c> when the feature is switched off, <c>n/a</c> when it does not apply to the shot
    /// (same environment, nearer than the start distance) or no update has been recorded yet. The ceilings are the
    /// values the clamp computed for the listener to source distance of that update (the cutoff and the volume
    /// ceiling both vary with it); the vanilla cutoff and volume factor are what it saw; <c>clampDist</c> is the
    /// listener to source distance (n/a for the same environment) and <c>clampAge</c> the frames since the record
    /// was written.
    /// </summary>
    private static void AppendClamp(StringBuilder builder, BetterSource source)
    {
        if (!MuffleCrossEnvironment.Active)
        {
            builder.Append(" crossEnvClamp=off ceilingLpf=n/a ceilingVol=n/a vanillaLpf=n/a vanillaVol=n/a");
            return;
        }

        if (!MuffleCrossEnvironment.TryGetRecord(source, out var record))
        {
            builder.Append(" crossEnvClamp=n/a ceilingLpf=n/a ceilingVol=n/a vanillaLpf=n/a vanillaVol=n/a");
            return;
        }

        builder.Append(" crossEnvClamp=").Append(record.Applied ? "on" : "n/a")
            .Append(" ceilingLpf=").Append(FormatOrNa(record.CeilingLowPass, "0"))
            .Append(" ceilingVol=").Append(FormatOrNa(record.CeilingVolume, "0.000"))
            .Append(" vanillaLpf=").Append(FormatOrNa(record.VanillaLowPass, "0"))
            .Append(" vanillaVol=").Append(FormatOrNa(record.VanillaVolume, "0.000"))
            .Append(" clampDist=").Append(FormatOrNa(record.Distance, "0"))
            .Append(" clampAge=").Append(Time.frameCount - record.Frame).Append('f');
    }

    private static string FormatOrNa(float value, string format)
    {
        return float.IsNaN(value) ? "n/a" : Format(value, format);
    }

    #endregion

    #region Preset

    /// <summary>
    /// Writes the occlusion settings object a gunshot source uses (<c>BetterSource.SpatialSettings</c>, copied from the
    /// audio group preset), once per raid per settings object.
    /// </summary>
    private static void LogRoomPreset(AudioGroupOcclusionSettings settings)
    {
        if (settings == null || ReferenceEquals(settings, _roomPreset) || _roomPresetLines >= RoomPresetLines)
        {
            return;
        }

        _roomPreset = settings;
        if (!Allow(Category.Room))
        {
            return;
        }

        _roomPresetLines++;
        var builder = new StringBuilder(1280);
        builder.Append("[probe] room preset occlusionEnabled=").Append(settings.occlusionEnabled)
            .Append(" intensity=").Append(Format(settings.occlusionIntensity, "0.00"))
            .Append(" indoorToOutdoorFactor=").Append(Format(settings.indoorToOutdoorFactor, "0.00"))
            .Append(" outdoorToIndoorFactor=").Append(Format(settings.outdoorToIndoorFactor, "0.00"))
            .Append(" rolloffScale=").Append(Format(settings.rolloffScale, "0.00"))
            .Append(" maxQualityFactor=").Append(Format(settings.maxQualityFactor, "0.00"));
        AppendEqPreset(builder, "obstruction", settings.obstructionEQPreset);
        AppendEqPreset(builder, "propagation", settings.propagationEQPreset);
        Plugin.Log.LogInfo(builder.ToString());
    }

    private static void AppendEqPreset(StringBuilder builder, string label, AudioOcclusionEQPreset preset)
    {
        builder.Append(" | ").Append(label).Append(':');
        if (preset == null)
        {
            builder.Append(" null");
            return;
        }

        builder.Append(" volumeCurve@0.5/1=").Append(Format(preset.volumeCurve.Evaluate(0.5f), "0.00")).Append('/')
            .Append(Format(preset.volumeCurve.Evaluate(1f), "0.00"))
            .Append(" heightVolumeCurve@0/0.5/1=").Append(Format(preset.heightVolumeCurve.Evaluate(0f), "0.00")).Append('/')
            .Append(Format(preset.heightVolumeCurve.Evaluate(0.5f), "0.00")).Append('/')
            .Append(Format(preset.heightVolumeCurve.Evaluate(1f), "0.00"));
        AppendThresholds(builder, "volume", preset.environmentVolumeThresholds);
        AppendThresholds(builder, "lpf", preset.lpfSettings.environmentEqThresholds);
        AppendThresholds(builder, "hpf", preset.hpfSettings.environmentEqThresholds);
    }

    private static void AppendThresholds(StringBuilder builder, string label, AudioOcclusionEQPreset.EnvironmentAudioThresholds thresholds)
    {
        builder.Append(' ').Append(label).Append("[base=").Append(Format(thresholds.baseValue, "0.##"))
            .Append(" indoorIsolated=").Append(Format(thresholds.indoorIsolated, "0.##"))
            .Append(" diffRoomsTypeIsolated=").Append(Format(thresholds.diffRoomsTypeIsolated, "0.##"))
            .Append(" diffEnvironmentIsolated=").Append(Format(thresholds.diffEnvironmentIsolated, "0.##"))
            .Append(" indoorToOutdoor=").Append(Format(thresholds.indoorToOutdoor, "0.##"))
            .Append(" outdoorToIndoor=").Append(Format(thresholds.outdoorToIndoor, "0.##")).Append(']');
    }

    #endregion
}
