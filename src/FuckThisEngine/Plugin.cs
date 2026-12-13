using System;
using BepInEx;
using BepInEx.Logging;
using FuckThisEngine.Freecam;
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

    // Debug output only, gated on the Debug logging setting. Rate-limit callers that run often; never log per frame.
    internal static void LogDebug(string message)
    {
        if (Settings.DebugLogging != null && Settings.DebugLogging.Value)
        {
            Log.LogInfo("[debug] " + message);
        }
    }
}
