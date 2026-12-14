using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Audio.ReverbSubsystem;
using EFT;
using EFT.ActiveHeadphones;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

internal static partial class SoundProbe
{
    /// <summary>State captured before <c>FireBullet</c> runs.</summary>
    internal struct FireState
    {
        internal bool IsFiring;
        internal double StartFire;
        internal Coroutine ReleaseCoroutine;
    }

    #region Harmony patches

    /// <summary>
    /// <c>FireBullet</c>: what the shot saw and what it did. The prefix runs first and the postfix last, so the
    /// postfix reports the state after the long-range release fix.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.FireBullet))]
    private static class FireBulletPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(WeaponSoundPlayer __instance, out FireState __state)
        {
            __state = default;
            try
            {
                BeginCapture(Capture.Fire);
                __state.IsFiring = WeaponSoundMembers.IsFiring(__instance);
                __state.StartFire = WeaponSoundMembers.StartFire(__instance);
                __state.ReleaseCoroutine = WeaponSoundMembers.ReleaseOcclusionCoroutine(__instance);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(WeaponSoundPlayer __instance, FireState __state, bool __runOriginal, float pitchMult,
            bool malfunctioned, bool multiShot, bool burstOf2Start)
        {
            try
            {
                LogShot(__instance, __state, __runOriginal, pitchMult, malfunctioned, multiShot, burstOf2Start);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }

        private static void Finalizer(WeaponSoundPlayer __instance, Exception __exception)
        {
            _capture = Capture.None;
            if (__exception == null)
            {
                return;
            }

            try
            {
                if (Allow(Category.Fire))
                {
                    Plugin.Log.LogInfo("[probe] fire THREW w=" + __instance.name + ": " + __exception);
                }
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.StopFiringLoop))]
    private static class StopFiringLoopPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            try
            {
                BeginCapture(Capture.Stop);
                LogStop(__instance, "StopFiringLoop", ref _stopTraces);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }

        private static void Postfix()
        {
            try
            {
                LogPickedBanks("stop");
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }

        private static void Finalizer()
        {
            _capture = Capture.None;
        }
    }

    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.OnBreakLoop))]
    private static class OnBreakLoopPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            try
            {
                if (!WeaponSoundMembers.IsFiring(__instance))
                {
                    // The game does nothing for this call, and a bot mod raises the event with the trigger
                    // released over and over: count it, never log it individually.
                    _breakNoops++;
                    return;
                }

                LogStop(__instance, "OnBreakLoop", ref _breakTraces);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.OnDisable))]
    private static class OnDisablePatch
    {
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            try
            {
                if (WeaponSoundMembers.IsFiring(__instance))
                {
                    LogStop(__instance, "OnDisable while firing", ref _lifecycleTraces);
                }
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.OnDestroy))]
    private static class OnDestroyPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            try
            {
                if (WeaponSoundMembers.IsFiring(__instance))
                {
                    LogStop(__instance, "OnDestroy while firing", ref _lifecycleTraces);
                }
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    /// <summary>
    /// Which clips a weapon bank picked. The picks of the shot or loop stop being processed are kept for the
    /// bank line; every weapon pick is logged within the per-distance-band caps.
    /// </summary>
    [HarmonyPatch(typeof(SoundBank), nameof(SoundBank.PickClipsByDistance))]
    private static class PickClipsPatch
    {
        private static void Postfix(SoundBank __instance, AudioClip clip1, AudioClip clip2, float proportions, int environment, float distance)
        {
            try
            {
                RecordPick(__instance, clip1, clip2, environment, distance);
                LogPick(__instance, clip1, clip2, proportions, environment, distance);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    /// <summary>
    /// <c>ReleaseOcclusion</c>: the end time the game asked for and the one it got. The prefix runs before the
    /// occlusion extension and the postfix after it.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.ReleaseOcclusion))]
    private static class ReleaseOcclusionPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(float endTime, out float __state)
        {
            __state = endTime;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(WeaponSoundPlayer __instance, float endTime, float __state)
        {
            try
            {
                LogRelease(__instance, __state, endTime);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    /// <summary>The bullet cracks played by <c>CrackEveryShot</c>; the game's own calls are not logged.</summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.FireSonicSound))]
    private static class FireSonicSoundPatch
    {
        private static void Prefix(WeaponSoundPlayer __instance, float sonicDelay, float rolloff, Ammo ammo)
        {
            if (!CrackEveryShot.InCrack)
            {
                return;
            }

            try
            {
                LogCrack(__instance, sonicDelay, rolloff, ammo);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    /// <summary>The reverb donor state of a gunshot source right after a sample was scheduled on it.</summary>
    [HarmonyPatch(typeof(ReverbSuperSource), nameof(ReverbSuperSource.PlayScheduled))]
    private static class ReverbPlayScheduledPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(ReverbSuperSource __instance)
        {
            try
            {
                LogReverb(__instance);
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    /// <summary>Mixer values after the listener's environment snapshot is requested. Both overloads.</summary>
    [HarmonyPatch]
    private static class TransitToEnvironmentPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return Method(typeof(EnvironmentType));
            yield return Method(typeof(EnvironmentType), typeof(float));
        }

        private static MethodBase Method(params Type[] parameters)
        {
            return AccessTools.DeclaredMethod(typeof(BetterAudio), nameof(BetterAudio.TransitToEnvironment), parameters)
                ?? throw new MissingMethodException(typeof(BetterAudio).FullName, nameof(BetterAudio.TransitToEnvironment)
                    + "(" + string.Join(", ", Array.ConvertAll(parameters, type => type.Name)) + ")");
        }

        private static void Postfix(EnvironmentType environment)
        {
            try
            {
                LogMixer("TransitToEnvironment(" + environment + ")");
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    /// <summary>Mixer values right after a headphone template was applied.</summary>
    [HarmonyPatch(typeof(BetterAudio), nameof(BetterAudio.ApplyHeadphonesTemplate))]
    private static class ApplyHeadphonesTemplatePatch
    {
        private static void Postfix(HeadphonesTemplate template)
        {
            try
            {
                LogMixer("ApplyHeadphonesTemplate(" + (template == null ? "null" : template.IsDefault() ? "default" : "gear") + ")");
            }
            catch (Exception exception)
            {
                Fault(exception);
            }
        }
    }

    #endregion

    #region Fire

    private static void LogShot(WeaponSoundPlayer player, FireState before, bool ran, float pitchMult, bool malfunctioned,
        bool multiShot, bool burstOf2Start)
    {
        var bank = SelectBank(player, multiShot);
        var queue = WeaponSoundMembers.Queue(player);
        var played = ran && (WeaponSoundMembers.StartFire(player) != before.StartFire
            || !ReferenceEquals(WeaponSoundMembers.ReleaseOcclusionCoroutine(player), before.ReleaseCoroutine));

        var occlusion = float.NaN;
        var included = "-";
        if (queue != null && queue.AudioSources is { Length: >= 2 } sources)
        {
            occlusion = sources[0].OcclusionVolumeFactor;
            included = _includedRef(sources[0]) + "/" + _includedRef(sources[1]);
        }

        string path;
        if (!ran)
        {
            path = "original-skipped";
        }
        else if (bank == null)
        {
            path = "no-bank";
        }
        else if (before.IsFiring)
        {
            path = "burst-continue";
        }
        else if (played)
        {
            path = "played";
        }
        else if (queue == null)
        {
            path = "dropped(no queue)";
        }
        else if (occlusion <= 0f)
        {
            path = "SKIPPED(occlusion<=0)";
        }
        else
        {
            path = "dropped";
        }

        // Shots 2..N of a held burst return early in the game; a few lines after each played shot are enough.
        if (before.IsFiring && ran && bank != null)
        {
            if (_continueLogged >= ContinueLinesPerPlayedShot)
            {
                return;
            }

            _continueLogged++;
        }
        else if (played)
        {
            _continueLogged = 0;
        }

        if (Allow(Category.Fire))
        {
            var builder = new StringBuilder(320);
            builder.Append("[probe] fire ").Append(path)
                .Append(" w=").Append(player.name)
                .Append(" bank=").Append(bank != null ? bank.name : "null")
                .Append(" auto=").Append(player.IsAutoWeapon)
                .Append(" silenced=").Append(player.IsSilenced)
                .Append(" multi=").Append(multiShot)
                .Append(" burstOf2=").Append(burstOf2Start)
                .Append(" malf=").Append(malfunctioned)
                .Append(" pitchMult=").Append(Format(pitchMult, "0.000"))
                .Append(" pov=").Append(PointOfView(player))
                .Append(" env=").Append(EnvironmentOf(player))
                .Append(" trigger=").Append(TriggerOf(player))
                .Append(" dist=").Append(Format(DistanceOf(player), "0.0"))
                .Append(" isFiring=").Append(before.IsFiring).Append("->").Append(WeaponSoundMembers.IsFiring(player))
                .Append(" occ=").Append(Format(occlusion, "0.000"))
                .Append(" incl=").Append(included)
                .Append(" dsp=").Append(Format(AudioSettings.dspTime, "0.000"))
                .Append(" startFire=").Append(Format(WeaponSoundMembers.StartFire(player), "0.000"))
                .Append(" delay=").Append(Format(WeaponSoundMembers.Delay(player), "0.000"))
                .Append(" beatLn=").Append(Format(player.BeatLn, "0.0000"))
                .Append(" release=").Append(Format(WeaponSoundMembers.ReleaseTime(player), "0.000"));
            Plugin.Log.LogInfo(builder.ToString());
        }

        if (played)
        {
            LogPickedBanks("fire");
            LogRoomShot(player, bank);
        }
    }

    /// <summary>The bank <c>FireBullet</c> picks for the shot, selected the way it does.</summary>
    private static SoundBank SelectBank(WeaponSoundPlayer player, bool multiShot)
    {
        if (multiShot)
        {
            return player.IsSilenced ? player.DoubletSilenced : player.Doublet;
        }

        return player.IsSilenced ? player.BodySilenced : player.Body;
    }

    #endregion

    #region Stop

    private static void LogStop(WeaponSoundPlayer player, string source, ref int traces)
    {
        if (!Allow(Category.Stop))
        {
            return;
        }

        var dsp = AudioSettings.dspTime;
        var startFire = WeaponSoundMembers.StartFire(player);
        var beatLn = player.BeatLn;

        // The beat count StopFiringLoop computes: the tail starts on the next beat after the release.
        var beats = beatLn > 0f ? (int)((dsp - startFire) / beatLn) + 1 : -1;

        var builder = new StringBuilder(256);
        builder.Append("[probe] stop via ").Append(source)
            .Append(" w=").Append(player.name)
            .Append(" isFiring=").Append(WeaponSoundMembers.IsFiring(player))
            .Append(" active=").Append(player.gameObject.activeSelf)
            .Append(" trigger=").Append(TriggerOf(player))
            .Append(" dsp=").Append(Format(dsp, "0.000"))
            .Append(" startFire=").Append(Format(startFire, "0.000"))
            .Append(" sinceStart=").Append(Format(dsp - startFire, "0.000"))
            .Append(" beatLn=").Append(Format(beatLn, "0.0000"))
            .Append(" beats=").Append(beats)
            .Append(" release=").Append(Format(WeaponSoundMembers.ReleaseTime(player), "0.000"));
        if (traces < StackTraceCap)
        {
            traces++;
            builder.Append("\nstack (").Append(traces).Append('/').Append(StackTraceCap).Append("):\n")
                .Append(new System.Diagnostics.StackTrace(1, false));
        }

        Plugin.Log.LogInfo(builder.ToString());
    }

    #endregion

    #region Occlusion release, crack and reverb

    private static void LogRelease(WeaponSoundPlayer player, float original, float final)
    {
        if (!Allow(Category.Release))
        {
            return;
        }

        var dsp = AudioSettings.dspTime;
        Plugin.Log.LogInfo("[probe] release-occlusion " + (player.IsAutoWeapon ? "auto-tail" : "single") + " w=" + player.name
            + " endTime original=" + Format(original, "0.000") + " final=" + Format(final, "0.000")
            + (final > original ? " EXTENDED" : " unchanged")
            + " releaseIn=" + Format(WeaponSoundMembers.ReleaseTime(player) - dsp, "0.000")
            + " pendingDelay=" + Format(LongRangeRelease.DelayToAdd(player), "0.000")
            + " isFiring=" + WeaponSoundMembers.IsFiring(player)
            + " timeScale=" + Format(Time.timeScale, "0.00"));
    }

    private static void LogCrack(WeaponSoundPlayer player, float sonicDelay, float rolloff, Ammo ammo)
    {
        if (!Allow(Category.Crack))
        {
            return;
        }

        Plugin.Log.LogInfo("[probe] crack by CrackEveryShot w=" + player.name
            + " delay=" + Format(sonicDelay, "0.000") + " rolloff=" + Format(rolloff, "0")
            + " ammoSpeed=" + Format(ammo.InitialSpeed, "0") + " projectiles=" + ammo.ProjectileCount
            + " pov=" + PointOfView(player) + " occludedToListener=" + player.IsOccludedToListener
            + " dist=" + Format(DistanceOf(player), "0.0"));
    }

    private static void LogReverb(ReverbSuperSource source)
    {
        if (!Allow(Category.Reverb))
        {
            return;
        }

        // The spatializer behind EnableReverb can be absent on a source that was never initialised.
        string reverb;
        string spatialization;
        try
        {
            reverb = source.EnableReverb.ToString();
            spatialization = source.EnableSpatialization.ToString();
        }
        catch (NullReferenceException)
        {
            reverb = "n/a";
            spatialization = "n/a";
        }

        Plugin.Log.LogInfo("[probe] reverb scheduled enableReverb=" + reverb + " enableSpatialization=" + spatialization
            + " donorsEnabled=" + source._reverbSourceA.enabled + "/" + source._reverbSourceB.enabled
            + " direct=" + Format(source.source1.volume, "0.000") + "/" + Format(source.source2.volume, "0.000")
            + " donors=" + Format(source._reverbSourceA.volume, "0.000") + "/" + Format(source._reverbSourceB.volume, "0.000")
            + " occ=" + Format(source.OcclusionVolumeFactor, "0.000") + " included=" + _includedRef(source)
            + " tracked=" + ReverbOcclusion.IsTracked(source));
    }

    #endregion

    #region Bank and pick

    private static void LogPick(SoundBank bank, AudioClip clip1, AudioClip clip2, float proportions, int environment, float distance)
    {
        if (!BankRepair.IsWeaponBank(bank))
        {
            return;
        }

        var band = PickBand(distance);
        if (PickBandUsed[band] >= PickBandCap)
        {
            if (!PickBandAnnounced[band])
            {
                PickBandAnnounced[band] = true;
                Notice("pick lines for " + PickBandNames[band] + " reached their cap of " + PickBandCap + " for this raid.");
            }

            return;
        }

        if (!Allow(Category.Pick))
        {
            return;
        }

        PickBandUsed[band]++;
        Plugin.Log.LogInfo("[probe] pick " + PickBandNames[band] + " via=" + _capture + " bank=" + bank.name + " env=" + environment
            + " dist=" + Format(distance, "0.0")
            + " clip1=" + (clip1 != null ? clip1.name : "null") + " clip2=" + (clip2 != null ? clip2.name : "null")
            + " proportions=" + Format(proportions, "0.000"));
    }

    /// <summary>Index into <see cref="PickBandNames"/> of the band a listener distance falls in.</summary>
    private static int PickBand(float distance)
    {
        if (distance < 55f)
        {
            return 0;
        }

        if (distance < 100f)
        {
            return 1;
        }

        return distance < 300f ? 2 : 3;
    }

    /// <summary>
    /// Writes the clip line of every bank picked by the shot or loop stop just processed, once per bank and raid:
    /// the clips actually picked, so their load state is the one the shot found.
    /// </summary>
    private static void LogPickedBanks(string via)
    {
        for (var i = 0; i < _pickCount; i++)
        {
            LogBankOnce(Picks[i], via);
        }
    }

    private static void LogBankOnce(PickRecord pick, string via)
    {
        var bank = pick.Bank;
        if (bank == null || !SeenBanks.Add(bank.GetInstanceID()) || !Allow(Category.Bank))
        {
            return;
        }

        Plugin.Log.LogInfo("[probe] bank " + bank.name + " first " + via + " pick: env=" + pick.Environment
            + " dist=" + Format(pick.Distance, "0.0")
            + " rolloff=" + Format(bank.Rolloff, "0") + " baseVolume=" + Format(bank.BaseVolume, "0.00")
            + " blend=" + (bank.BlendOptions != null) + " hasEnv=" + bank.HasEnvironment
            + " clip1=" + DescribeClip(pick.Clip1) + " clip2=" + DescribeClip(pick.Clip2));
    }

    private static string DescribeClip(AudioClip clip)
    {
        if (clip == null)
        {
            return "none";
        }

        return clip.name + " [ch=" + clip.channels + " freq=" + clip.frequency + " samples=" + clip.samples
            + " len=" + Format(clip.length, "0.000") + " loadType=" + clip.loadType + " loadState=" + clip.loadState + "]";
    }

    #endregion

    #region Mixer

    private static void LogMixer(string cause)
    {
        if (!MonoBehaviourSingleton<BetterAudio>.Instantiated)
        {
            return;
        }

        var master = MonoBehaviourSingleton<BetterAudio>.Instance.Master;
        if (master == null || !Allow(Category.Mixer))
        {
            return;
        }

        var builder = new StringBuilder(256);
        builder.Append("[probe] mixer after ").Append(cause).Append(':');
        for (var i = 0; i < MixerParameters.Length; i++)
        {
            builder.Append(' ').Append(MixerParameters[i]).Append('=');
            if (master.GetFloat(MixerParameters[i], out var value))
            {
                builder.Append(Format(value, "0.0"));
            }
            else
            {
                builder.Append("n/a");
            }
        }

        Plugin.Log.LogInfo(builder.ToString());
    }

    #endregion

    #region Game state readers

    private static string PointOfView(WeaponSoundPlayer player)
    {
        try
        {
            return WeaponSoundMembers.Bridge(player).PointOfView == EPointOfView.FirstPerson ? "first" : "other";
        }
        catch (NullReferenceException)
        {
            return "n/a";
        }
    }

    private static string EnvironmentOf(WeaponSoundPlayer player)
    {
        try
        {
            return WeaponSoundMembers.Bridge(player).Environment.ToString();
        }
        catch (NullReferenceException)
        {
            return "n/a";
        }
    }

    /// <summary>Whether the shooter's trigger is pressed; the observed-player bridge dereferences several objects that may be gone.</summary>
    private static string TriggerOf(WeaponSoundPlayer player)
    {
        try
        {
            return WeaponSoundMembers.Bridge(player).isWeaponTriggerPressed.ToString();
        }
        catch (NullReferenceException)
        {
            return "n/a";
        }
    }

    private static float DistanceOf(WeaponSoundPlayer player)
    {
        try
        {
            return player.Distance;
        }
        catch (NullReferenceException)
        {
            return float.NaN;
        }
    }

    private static string Format(double value, string format)
    {
        return value.ToString(format, CultureInfo.InvariantCulture);
    }

    #endregion
}
