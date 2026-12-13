using BepInEx.Configuration;

namespace FuckThisEngine;

// All BepInEx settings live here. The persisted section and key are short and stable: never rename them
// once shipped, or users lose their saved values. Everything the user sees (category, name, order,
// description) is display metadata supplied through Describe and may change freely.
internal static class Settings
{
    private const string GeneralCategory = "1. General";
    private const string FreecamCategory = "2. Freecam";
    private const string DebugCategory = "9. Debug";

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> FreecamAudio;
    internal static ConfigEntry<bool> FreecamCulling;
    internal static ConfigEntry<bool> DebugLogging;
    // Hotkeys are unbound by default and may only toggle a setting or trigger an action that also exists
    // as a button in the config menu.
    internal static ConfigEntry<KeyboardShortcut> DebugLoggingHotkey;

    // ConfigurationManager lists categories in bind order and sorts settings by descending Order,
    // so bind categories in display order and give the first setting in a category the highest Order.
    internal static void Bind(ConfigFile config)
    {
        Enabled = config.Bind("General", "Enabled", true,
            Describe(GeneralCategory, "Enabled", 100, "Turns the mod on or off."));
        FreecamAudio = config.Bind("Freecam", "AudioFollowsCamera", true,
            Describe(FreecamCategory, "Audio follows the free camera", 100,
                "While the camera is detached from your character (free camera, spectating after death or extraction), "
                + "sound occlusion and ambience use the camera's room instead of where your body is, and your helmet or headset no longer muffles it."));
        FreecamCulling = config.Bind("Freecam", "CullingFollowsCamera", true,
            Describe(FreecamCategory, "Room culling follows the free camera", 90,
                "While the camera is detached from your character, building interiors, room lights and terrain are shown "
                + "for where the camera is instead of where your body is."));

        DebugLogging = config.Bind("Debug", "Logging", false,
            Describe(DebugCategory, "Debug logging", 100, "Write extra diagnostics to BepInEx/LogOutput.log.", advanced: true));
        DebugLoggingHotkey = config.Bind("Debug", "LoggingHotkey", KeyboardShortcut.Empty,
            Describe(DebugCategory, "Toggle debug logging hotkey", 90, "Toggles Debug logging on and off. Unbound by default.", advanced: true));
    }

    private static ConfigDescription Describe(string category, string displayName, int order, string description,
        AcceptableValueBase range = null, bool advanced = false)
    {
        return new ConfigDescription(description, range, new ConfigurationManagerAttributes
        {
            Category = category,
            DispName = displayName,
            Order = order,
            Description = description,
            IsAdvanced = advanced
        });
    }
}
