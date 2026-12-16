using System;
using BepInEx;
using BepInEx.Logging;
using FuckThisEngine.Freecam;
using FuckThisEngine.Gunshots;
using FuckThisEngine.Rendering;
using HarmonyLib;

namespace FuckThisEngine;

[BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
[BepInDependency("com.SPT.core")]
public sealed class Plugin : BaseUnityPlugin
{
    internal static ManualLogSource Log;
    private Harmony _harmony;

    private void Awake()
    {
        Log = Logger;
        Settings.Bind(Config);
        _harmony = new Harmony(PluginInfo.Guid);
        TryStart("Freecam audio", () => ListenerRoomFollower.Install(_harmony, gameObject));
        TryStart("Freecam culling", () => CullingRoomFollower.Install(gameObject));
        TryStart("Gunshot bank repair", () => BankRepair.Install(_harmony));
        TryStart("Gunshot burst tail alignment", () => BurstTailAlignment.Install(_harmony));
        TryStart("Gunshot long-range release", () => LongRangeRelease.Install(_harmony));
        TryStart("Gunshot spatial audio guard", () => SpatialAudioGuard.Install(_harmony));
        TryStart("Gunshot occlusion through tail", () => OcclusionThroughTail.Install(_harmony));
        TryStart("Gunshot reverb occlusion", () => ReverbOcclusion.Install(_harmony, gameObject));
        TryStart("Gunshot crack on every shot", () => CrackEveryShot.Install(_harmony));
        TryStart("Gunshot cross-environment muffling", () => MuffleCrossEnvironment.Install(_harmony));
        TryStart("Terrain detail", TerrainDetail.Install);
        TryStart("Sound probe", SoundProbe.Install);
        Log.LogInfo(PluginInfo.Name + " " + PluginInfo.Version + " loaded.");
    }

    private void Update()
    {
        // Hotkeys are unbound by default; poll only when the user bound one.
        var hotkey = Settings.DebugLoggingHotkey.Value;
        if (hotkey.MainKey != UnityEngine.KeyCode.None && hotkey.IsDown())
        {
            Settings.DebugLogging.Value = !Settings.DebugLogging.Value;
        }
    }

    private void OnDestroy()
    {
        // Data first: the bank journal restores the game's sound data, the probe has its own Harmony instance.
        SoundProbe.Uninstall();
        BankRepair.Uninstall();
        TerrainDetail.Uninstall();
        _harmony?.UnpatchSelf();
        _harmony = null;
    }

    // Runs one feature's start-up. On failure the feature stays off, one error is logged, and the plugin keeps running.
    internal static bool TryStart(string feature, Action start)
    {
        try
        {
            start();
            return true;
        }
        catch (Exception exception)
        {
            Log.LogError("Feature '" + feature + "' failed to start and is disabled: " + exception);
            return false;
        }
    }

    /// <summary>Whether Debug logging is on. Check it before building an expensive message.</summary>
    internal static bool DebugEnabled => Settings.DebugLogging != null && Settings.DebugLogging.Value;

    // Debug output only, gated on the Debug logging setting. Rate-limit callers that run often; never log per frame.
    internal static void LogDebug(string message)
    {
        if (DebugEnabled)
        {
            Log.LogInfo("[debug] " + message);
        }
    }
}
