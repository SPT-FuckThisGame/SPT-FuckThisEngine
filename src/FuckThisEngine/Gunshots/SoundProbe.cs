using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Opt-in runtime probe for the gunshot audio path and a few other audio questions: writes rate-limited <c>[probe]</c> lines to the BepInEx log.
/// </summary>
/// <remarks>
/// <para>
/// The probe lives on its own Harmony instance that is patched when the <c>Debug/SoundProbe</c> setting turns on
/// and unpatched when it turns off, so it costs nothing while off. It allocates freely (strings, stack traces); it
/// never logs per frame. A global cap and one cap per category bound the output per raid, so a chatty category
/// cannot starve the others. A raid start is detected lazily: the first probe event after the
/// <see cref="GameWorld"/> instance changed resets the caps and writes the header line.
/// </para>
/// <para>
/// Patches and log formatting are in <c>SoundProbe.Patches.cs</c>; the room and occlusion state lines are in
/// <c>SoundProbe.Room.cs</c>; the gear and step spatialization samples are in <c>SoundProbe.Spatial.cs</c>.
/// </para>
/// </remarks>
internal static partial class SoundProbe
{
    private enum Category
    {
        Fire,
        Stop,
        Pick,
        Bank,
        Mixer,
        Release,
        Crack,
        Reverb,
        Room,
        Spatial
    }

    /// <summary>Which hook is collecting the clips <c>PickClipsByDistance</c> returns.</summary>
    private enum Capture
    {
        None,
        Fire,
        Stop
    }

    /// <summary>Lines per raid across all categories.</summary>
    private const int GlobalCap = 440;

    /// <summary>Stack traces per raid for each of the stop hooks.</summary>
    private const int StackTraceCap = 10;

    /// <summary>Lines of one held burst's later shots (which return early in the game) logged after each played shot.</summary>
    private const int ContinueLinesPerPlayedShot = 3;

    /// <summary>Pick lines per raid for each distance band.</summary>
    private const int PickBandCap = 15;

    /// <summary>Picks a shot or a loop stop makes: the body (or doublet) bank and, for the inline tail, the tail bank.</summary>
    private const int PickSlots = 2;

    /// <summary>
    /// Per-category line caps per raid, in <see cref="Category"/> order. They sum to 417, leaving room under
    /// <see cref="GlobalCap"/> for the header, the cap notices and the no-op summaries.
    /// </summary>
    private static readonly int[] CategoryCaps = { 80, 40, 60, 35, 25, 35, 20, 10, RoomLineCap, SpatialLineCap };

    private static readonly int[] CategoryUsed = new int[CategoryCaps.Length];
    private static readonly bool[] CategoryCapAnnounced = new bool[CategoryCaps.Length];

    /// <summary>Distance bands of the pick lines: below 55 m, 55 to 100 m, 100 to 300 m, from 300 m. Their caps sum to the pick category's.</summary>
    private static readonly string[] PickBandNames = { "<55 m", "55-100 m", "100-300 m", ">=300 m" };

    private static readonly int[] PickBandUsed = new int[PickBandNames.Length];
    private static readonly bool[] PickBandAnnounced = new bool[PickBandNames.Length];

    /// <summary>Instance ids of banks whose clip line was already written this raid.</summary>
    private static readonly HashSet<int> SeenBanks = new();

    private static readonly PickRecord[] Picks = new PickRecord[PickSlots];

    /// <summary>Mixer parameters the headphone templates write (<c>ActiveHeadphonesDefaultConfigurator.Configure</c>).</summary>
    private static readonly string[] MixerParameters =
    {
        "GunsVolume",
        "HeadphonesMixerVolume",
        "GunsCompressorSendLevel",
        "OcclusionVolume",
        "EnvironmentVolume",
        "OutEnvironmentVolume"
    };

    private static readonly Type[] PatchTypes =
    {
        typeof(FireBulletPatch),
        typeof(StopFiringLoopPatch),
        typeof(OnBreakLoopPatch),
        typeof(OnDisablePatch),
        typeof(OnDestroyPatch),
        typeof(PickClipsPatch),
        typeof(ReleaseOcclusionPatch),
        typeof(FireSonicSoundPatch),
        typeof(ReverbPlayScheduledPatch),
        typeof(TransitToEnvironmentPatch),
        typeof(ApplyHeadphonesTemplatePatch),
        typeof(ReleaseQueuePatch),
        typeof(SimpleSourcePlayPatch)
    };

    private static AccessTools.FieldRef<BetterSource, bool> _includedRef;
    private static Harmony _harmony;
    private static object _raid;
    private static bool _announcePending;
    private static bool _faulted;
    private static bool _noopsFlushedAtCap;
    private static Capture _capture;
    private static int _pickCount;
    private static int _total;
    private static int _continueLogged;
    private static int _stopTraces;
    private static int _breakTraces;
    private static int _lifecycleTraces;
    private static int _breakNoops;

    #region Lifecycle

    /// <summary>Resolves the private members and follows the setting.</summary>
    internal static void Install()
    {
        // Resolve and validate the private members now, not when the probe first fires.
        RuntimeHelpers.RunClassConstructor(typeof(WeaponSoundMembers).TypeHandle);
        _includedRef = WeaponSoundMembers.Resolve<BetterSource, bool>("IncludedInOcclusionProcess");
        ResolveRoomMembers();
        ResolveSpatialMembers();

        Settings.DebugSoundProbe.SettingChanged += OnSettingChanged;
        if (Settings.DebugSoundProbe.Value)
        {
            Enable();
        }
    }

    /// <summary>Stops following the setting and removes the patches.</summary>
    internal static void Uninstall()
    {
        Settings.DebugSoundProbe.SettingChanged -= OnSettingChanged;
        Disable();
    }

    private static void OnSettingChanged(object sender, EventArgs args)
    {
        if (Settings.DebugSoundProbe.Value)
        {
            Plugin.TryStart("Sound probe", Enable);
        }
        else
        {
            Disable();
        }
    }

    private static void Enable()
    {
        if (_harmony != null)
        {
            return;
        }

        var harmony = new Harmony(PluginInfo.Guid + ".probe");
        try
        {
            for (var i = 0; i < PatchTypes.Length; i++)
            {
                harmony.CreateClassProcessor(PatchTypes[i]).Patch();
            }
        }
        catch
        {
            // A partial patch set would give misleading numbers; roll it back before reporting.
            harmony.UnpatchSelf();
            throw;
        }

        _harmony = harmony;
        _raid = null;
        _breakNoops = 0;
        ResetBudget();
        MuffleCrossEnvironment.Recording = true;
    }

    private static void Disable()
    {
        if (_harmony == null)
        {
            return;
        }

        _harmony.UnpatchSelf();
        _harmony = null;
        FlushNoops("until the probe was switched off");
        _capture = Capture.None;
        SeenBanks.Clear();
        RoomShots.Clear();
        MuffleCrossEnvironment.Recording = false;
        MuffleCrossEnvironment.ClearRecords();
        ShutdownSpatial();
    }

    #endregion

    #region Output budget

    /// <summary>
    /// Takes one line from the global and the category budget. Call it before building the message and write the
    /// line only when it returns true.
    /// </summary>
    private static bool Allow(Category category)
    {
        SyncRaid();
        if (_total >= GlobalCap)
        {
            return false;
        }

        if (_announcePending)
        {
            _announcePending = false;
            _total++;
            Plugin.Log.LogInfo(BuildHeader());
        }

        var index = (int)category;
        if (CategoryUsed[index] >= CategoryCaps[index])
        {
            if (!CategoryCapAnnounced[index])
            {
                CategoryCapAnnounced[index] = true;
                Notice(category + " lines reached their cap of " + CategoryCaps[index]
                    + " for this raid; the rest of that kind is dropped until the next raid.");
                if (!_noopsFlushedAtCap)
                {
                    _noopsFlushedAtCap = true;
                    FlushNoops("so far");
                }
            }

            return false;
        }

        CategoryUsed[index]++;
        _total++;
        return true;
    }

    /// <summary>Writes a line that is not part of a category, still counted against the global cap.</summary>
    private static void Notice(string text)
    {
        if (_total >= GlobalCap)
        {
            return;
        }

        _total++;
        Plugin.Log.LogInfo("[probe] " + text);
    }

    /// <summary>
    /// Writes the count of <c>OnBreakLoop</c> calls that did nothing (<c>_isFiring</c> false), which are only
    /// counted: a bot mod raises the event with the trigger released over and over.
    /// </summary>
    private static void FlushNoops(string when)
    {
        if (_breakNoops == 0)
        {
            return;
        }

        _total++;
        Plugin.Log.LogInfo("[probe] OnBreakLoop calls that did nothing (_isFiring false), not logged individually, " + when + ": " + _breakNoops);
        _breakNoops = 0;
    }

    /// <summary>Starts a new budget when the <see cref="GameWorld"/> instance changed since the last probe event.</summary>
    private static void SyncRaid()
    {
        if (!Singleton<GameWorld>.Instantiated)
        {
            return;
        }

        var world = Singleton<GameWorld>.Instance;
        if (ReferenceEquals(world, _raid))
        {
            return;
        }

        FlushNoops("in the previous raid");
        _raid = world;
        ResetBudget();
    }

    private static void ResetBudget()
    {
        Array.Clear(CategoryUsed, 0, CategoryUsed.Length);
        Array.Clear(CategoryCapAnnounced, 0, CategoryCapAnnounced.Length);
        Array.Clear(PickBandUsed, 0, PickBandUsed.Length);
        Array.Clear(PickBandAnnounced, 0, PickBandAnnounced.Length);
        SeenBanks.Clear();
        ResetRoomBudget();
        ResetSpatialBudget();
        MuffleCrossEnvironment.ClearRecords();
        _total = 0;
        _continueLogged = 0;
        _stopTraces = 0;
        _breakTraces = 0;
        _lifecycleTraces = 0;
        _noopsFlushedAtCap = false;
        _announcePending = true;
    }

    private static string BuildHeader()
    {
        return "[probe] raid start. Gunshot fixes active: bank repair " + OnOff(BankRepair.Active)
            + " (suppressed far bands " + OnOff(BankRepair.Active && Settings.GunshotsRepairSilencedFarBands.Value)
            + ", suppressed rolloff " + OnOff(BankRepair.Active && Settings.GunshotsRepairSilencedRolloff.Value)
            + ", slot mix-ups " + OnOff(BankRepair.Active && Settings.GunshotsRepairSlotMixups.Value)
            + "), burst tail alignment " + OnOff(BurstTailAlignment.Active)
            + ", long-range release " + OnOff(LongRangeRelease.Active)
            + ", spatial audio guard " + OnOff(SpatialAudioGuard.Active)
            + ", occlusion through tail " + OnOff(OcclusionThroughTail.Active)
            + ", reverb occlusion " + OnOff(ReverbOcclusion.Active)
            + ", crack every shot " + OnOff(CrackEveryShot.Active)
            + ", cross-environment muffle " + OnOff(MuffleCrossEnvironment.Active)
            + ". Lines per raid: " + GlobalCap + " (fire " + CategoryCaps[(int)Category.Fire] + ", stop " + CategoryCaps[(int)Category.Stop]
            + ", pick " + CategoryCaps[(int)Category.Pick] + " of " + PickBandCap + " per distance band, bank " + CategoryCaps[(int)Category.Bank]
            + ", mixer " + CategoryCaps[(int)Category.Mixer] + ", release " + CategoryCaps[(int)Category.Release]
            + ", crack " + CategoryCaps[(int)Category.Crack] + ", reverb " + CategoryCaps[(int)Category.Reverb]
            + ", room " + CategoryCaps[(int)Category.Room] + ", spatial " + CategoryCaps[(int)Category.Spatial] + ").";
    }

    private static string OnOff(bool value)
    {
        return value ? "ON" : "OFF";
    }

    /// <summary>The probe must never break the game's audio path: report the first failure, then stay quiet.</summary>
    private static void Fault(Exception exception)
    {
        if (_faulted)
        {
            return;
        }

        _faulted = true;
        Plugin.Log.LogError("[probe] a probe handler failed; further failures are not logged: " + exception);
    }

    #endregion

    #region Pick capture

    /// <summary>Starts collecting the picks of the shot or loop stop the game is about to process.</summary>
    private static void BeginCapture(Capture source)
    {
        _capture = source;
        _pickCount = 0;
    }

    private static void RecordPick(SoundBank bank, AudioClip clip1, AudioClip clip2, int environment, float distance)
    {
        if (_capture == Capture.None || _pickCount >= PickSlots)
        {
            return;
        }

        Picks[_pickCount++] = new PickRecord(bank, clip1, clip2, environment, distance);
    }

    /// <summary>The clips one <c>PickClipsByDistance</c> call returned.</summary>
    private readonly struct PickRecord
    {
        internal readonly SoundBank Bank;
        internal readonly AudioClip Clip1;
        internal readonly AudioClip Clip2;
        internal readonly int Environment;
        internal readonly float Distance;

        internal PickRecord(SoundBank bank, AudioClip clip1, AudioClip clip2, int environment, float distance)
        {
            Bank = bank;
            Clip1 = clip1;
            Clip2 = clip2;
            Environment = environment;
            Distance = distance;
        }
    }

    #endregion
}
