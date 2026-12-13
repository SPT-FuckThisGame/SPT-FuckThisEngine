using BepInEx.Configuration;

namespace FuckThisEngine;

// All BepInEx settings live here. The persisted section and key are short and stable: never rename them
// once shipped, or users lose their saved values. Everything the user sees (category, name, order,
// description) is display metadata supplied through Describe and may change freely.
internal static class Settings
{
    private const string GeneralCategory = "1. General";
    private const string FreecamCategory = "2. Freecam";
    private const string GunshotsCategory = "3. Gunshots";
    private const string DebugCategory = "9. Debug";

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> FreecamAudio;
    internal static ConfigEntry<bool> FreecamCulling;
    internal static ConfigEntry<bool> GunshotsRepairBanks;
    internal static ConfigEntry<bool> GunshotsRepairSilencedFarBands;
    internal static ConfigEntry<bool> GunshotsFixLongRangeRelease;
    internal static ConfigEntry<bool> GunshotsOcclusionThroughTail;
    internal static ConfigEntry<bool> GunshotsOccludeReverb;
    internal static ConfigEntry<bool> GunshotsCrackEveryShot;
    internal static ConfigEntry<bool> DebugLogging;
    internal static ConfigEntry<bool> DebugSoundProbe;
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
                + "sound occlusion, the indoor/outdoor mix and ambience use where the camera is instead of where your body is, and your helmet no longer muffles it (a headset keeps working)."));
        FreecamCulling = config.Bind("Freecam", "CullingFollowsCamera", true,
            Describe(FreecamCategory, "Room culling follows the free camera", 90,
                "While the camera is detached from your character, building interiors, room lights and terrain are shown "
                + "for where the camera is instead of where your body is."));

        GunshotsRepairBanks = config.Bind("Gunshots", "RepairBanks", true,
            Describe(GunshotsCategory, "Repair gunshot sound data", 100,
                "Fixes holes and mix-ups in the game's gunshot sound data. Weapons whose far-distance sounds are missing stop being cut short or going silent "
                + "beyond 100 m, an RPK-16 indoor far tail and the AK-74M suppressed close tail get the right sound. The sound data is only changed in memory "
                + "and is put back exactly when this is switched off. Takes effect immediately."));
        GunshotsRepairSilencedFarBands = config.Bind("Gunshots", "RepairSilencedFarBands", false,
            Describe(GunshotsCategory, "Also repair suppressed far sounds", 90,
                "Also fills the missing far-distance sounds of suppressed weapons, so suppressed shots can be heard beyond 100 m. "
                + "In vanilla they are silent that far, which may be intended. Needs 'Repair gunshot sound data'. Takes effect immediately."));
        GunshotsFixLongRangeRelease = config.Bind("Gunshots", "FixLongRangeRelease", true,
            Describe(GunshotsCategory, "Keep far single shots audible", 80,
                "Single-shot weapons heard from more than about 340 m away had their sound released before it arrived, cutting off the end. "
                + "This holds the sound until it has played out. Takes effect on the next shot."));
        GunshotsOcclusionThroughTail = config.Bind("Gunshots", "OcclusionThroughTail", true,
            Describe(GunshotsCategory, "Muffle the whole gunshot tail", 70,
                "Gunshots heard through walls and doors were only muffled for their first moments; the rest of the tail then played at whatever muffling the shot had when that moment ended. "
                + "This keeps the muffling following the sound until it has played out. Takes effect on the next shot."));
        GunshotsOccludeReverb = config.Bind("Gunshots", "OccludeReverb", true,
            Describe(GunshotsCategory, "Muffle gunshot reverb behind walls", 60,
                "The reverb layer of other characters' gunshots ignored walls and doors and stayed at full volume while the direct sound was muffled. "
                + "This makes it follow the direct sound's volume, so a shot behind a wall no longer sounds like one in the open. "
                + "Has an effect only while the game plays that reverb layer. Takes effect for gunshots that start after the change."));
        GunshotsCrackEveryShot = config.Bind("Gunshots", "CrackEveryShot", true,
            Describe(GunshotsCategory, "Bullet crack on every shot of a burst", 50,
                "In vanilla only the first round of a held full-auto burst fired by someone else makes the supersonic crack as it passes you; "
                + "the other rounds are silent. This gives every round its crack. Takes effect on the next shot."));

        DebugLogging = config.Bind("Debug", "Logging", false,
            Describe(DebugCategory, "Debug logging", 100, "Write extra diagnostics to BepInEx/LogOutput.log.", advanced: true));
        DebugLoggingHotkey = config.Bind("Debug", "LoggingHotkey", KeyboardShortcut.Empty,
            Describe(DebugCategory, "Toggle debug logging hotkey", 90, "Toggles Debug logging on and off. Unbound by default.", advanced: true));
        DebugSoundProbe = config.Bind("Debug", "SoundProbe", false,
            Describe(DebugCategory, "Gunshot sound probe", 80,
                "Writes rate-limited gunshot audio diagnostics ([probe] lines) to BepInEx/LogOutput.log: shot timing, burst end, distance-band clip choice, "
                + "clip formats and load state, occlusion release, bullet cracks, reverb sources, mixer values, and the audio rooms, occlusion state and filter cutoffs of far or cross-environment shots. "
                + "Costs some performance while on. Takes effect immediately.", advanced: true));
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
