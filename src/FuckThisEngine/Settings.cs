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
    private const string TerrainCategory = "4. Terrain";
    private const string DebugCategory = "9. Debug";

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> FreecamAudio;
    internal static ConfigEntry<bool> FreecamCulling;
    internal static ConfigEntry<bool> GunshotsRepairBanks;
    internal static ConfigEntry<bool> GunshotsRepairSilencedFarBands;
    internal static ConfigEntry<bool> GunshotsRepairSlotMixups;
    internal static ConfigEntry<bool> GunshotsAlignBurstTail;
    internal static ConfigEntry<bool> GunshotsFixLongRangeRelease;
    internal static ConfigEntry<bool> GunshotsOcclusionThroughTail;
    internal static ConfigEntry<bool> GunshotsOccludeReverb;
    internal static ConfigEntry<bool> GunshotsCrackEveryShot;
    internal static ConfigEntry<bool> GunshotsMuffleCrossEnvironment;
    internal static ConfigEntry<float> GunshotsCrossEnvMinDistance;
    internal static ConfigEntry<float> GunshotsCrossEnvFarDistance;
    internal static ConfigEntry<float> GunshotsCrossEnvLowpassNear;
    internal static ConfigEntry<float> GunshotsCrossEnvLowpassFar;
    internal static ConfigEntry<float> GunshotsCrossEnvVolumeNear;
    internal static ConfigEntry<float> GunshotsCrossEnvVolumeFar;
    internal static ConfigEntry<bool> TerrainRefineHeightmap;
    internal static ConfigEntry<float> TerrainHeightmapPixelError;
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
        GunshotsRepairSilencedFarBands = config.Bind("Gunshots", "RepairSilencedFarBands", true,
            Describe(GunshotsCategory, "Also repair suppressed far sounds", 90,
                "Also fills the missing far-distance sounds of suppressed weapons, so suppressed shots keep their tail and can be heard beyond 100 m. "
                + "In vanilla the far sounds of nearly every suppressed weapon are empty and the shot goes silent that far. Needs 'Repair gunshot sound data'. Takes effect immediately."));
        GunshotsRepairSlotMixups = config.Bind("Gunshots", "RepairSlotMixups", true,
            Describe(GunshotsCategory, "Repair indoor and outdoor mix-ups", 88,
                "In the sound data of a few weapons an outdoor distance holds an indoor recording, or an indoor distance an outdoor one. "
                + "This gives that distance the right recording of the same weapon, or the nearest distance's if it has none. "
                + "Weapons with no recording for a room at all (the AGS-30 and the UTES indoors) are left as they are. Needs 'Repair gunshot sound data'. Takes effect immediately."));
        GunshotsAlignBurstTail = config.Bind("Gunshots", "AlignBurstTail", true,
            Describe(GunshotsCategory, "Start the burst tail on the playing loop's beat", 85,
                "The tail of a held full-auto burst starts on a beat of the looping shot sound. The game times the beat from the sound data's stored loop length, which is wrong for a number of weapons "
                + "(the M60, the AK-74 family, the suppressed MP9 and the suppressed Glock 17/18C, for example), so their tail started off the beat of the loop that was actually playing. "
                + "This times it from the loop that plays. Takes effect on the next burst."));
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
        GunshotsMuffleCrossEnvironment = config.Bind("Gunshots", "MuffleCrossEnvironment", true,
            Describe(GunshotsCategory, "Muffle far gunshots between indoors and outdoors", 40,
                "A shot fired inside a building and heard from outside (or the other way round) from far away was barely muffled, because the game's room data puts every room of a big building "
                + "only a door or two from the outdoors and so counts the shot as almost unobstructed. For such shots this caps the volume and the low-pass cutoff on top of the game's own muffling, "
                + "closing the cutoff and the volume ceiling further the farther the shooter is; it never makes a shot louder or brighter. Only gunshots are affected, only when the shooter is at least the start distance away. "
                + "The settings below tune it. Takes effect at the next occlusion update of each shot; switching it off returns shots to the game's own values at that update."));
        GunshotsCrossEnvMinDistance = config.Bind("Gunshots", "CrossEnvMinDistance", 100f,
            Describe(GunshotsCategory, "Cross-environment muffling starts at (m)", 39,
                "Distance in metres between you and the shooter below which cross-environment shots are left as the game plays them. "
                + "Applies on the next occlusion update.", new AcceptableValueRange<float>(0f, 300f)));
        GunshotsCrossEnvFarDistance = config.Bind("Gunshots", "CrossEnvFarDistance", 400f,
            Describe(GunshotsCategory, "Cross-environment muffling is full at (m)", 38,
                "Distance in metres from which the far low-pass cutoff and the far volume ceiling apply. Between the start distance and this one both glide from the near to the far value "
                + "(the cutoff and the volume change by the same ratio per metre). Should be larger than the start distance, otherwise the far values apply from the start distance on. "
                + "Applies on the next occlusion update.", new AcceptableValueRange<float>(100f, 1200f)));
        GunshotsCrossEnvLowpassNear = config.Bind("Gunshots", "CrossEnvLowpassNear", 6000f,
            Describe(GunshotsCategory, "Cross-environment low-pass at the start distance (Hz)", 37,
                "Highest frequency in Hz a cross-environment shot keeps at the start distance; higher frequencies are cut. The game's own cutoff is used when it is lower. "
                + "Applies on the next occlusion update.", new AcceptableValueRange<float>(500f, 22000f)));
        GunshotsCrossEnvLowpassFar = config.Bind("Gunshots", "CrossEnvLowpassFar", 2500f,
            Describe(GunshotsCategory, "Cross-environment low-pass at the far distance (Hz)", 36,
                "Highest frequency in Hz a cross-environment shot keeps at and beyond the full-muffling distance. The game's own cutoff is used when it is lower. "
                + "Applies on the next occlusion update.", new AcceptableValueRange<float>(500f, 22000f)));
        GunshotsCrossEnvVolumeNear = config.Bind("Gunshots", "CrossEnvVolumeNear", 0.6f,
            Describe(GunshotsCategory, "Cross-environment volume ceiling at the start distance (factor)", 35,
                "Highest occlusion volume factor a cross-environment shot can have at the start distance: 1 leaves the volume as the game computes it, 0.6 caps it at 60 % of the shot's normal volume, "
                + "and the game's own muffling can only lower it further. Applies on the next occlusion update.",
                new AcceptableValueRange<float>(0.05f, 1f)));
        GunshotsCrossEnvVolumeFar = config.Bind("Gunshots", "CrossEnvVolumeFar", 0.3f,
            Describe(GunshotsCategory, "Cross-environment volume ceiling at the far distance (factor)", 34,
                "Highest occlusion volume factor a cross-environment shot can have at and beyond the full-muffling distance; the ceiling glides there from the start distance value. "
                + "The game's own muffling can only lower it further. 0 is not offered because the game does not start a shot whose volume factor is 0. Applies on the next occlusion update.",
                new AcceptableValueRange<float>(0.05f, 1f)));

        TerrainRefineHeightmap = config.Bind("Terrain", "RefineHeightmap", true,
            Describe(TerrainCategory, "Stop the ground reshaping as you walk", 100,
                "The game draws the ground of the outdoor maps with a coarse level of detail that switches to a finer one only when you are close, "
                + "so hills, ditches and bumps visibly change shape as you move. This draws the ground with much less simplification. "
                + "Costs some GPU time on the outdoor maps. Takes effect immediately."));
        TerrainHeightmapPixelError = config.Bind("Terrain", "HeightmapPixelError", 3f,
            Describe(TerrainCategory, "Ground detail error (pixels)", 90,
                "How far, in screen pixels, the simplified ground may stray from its real shape before a finer level of detail is used. "
                + "Lower is more accurate and costs more GPU time; 1 is the most accurate. The game uses 15 (Woods) to 40 (Shoreline, Lighthouse). "
                + "Needs 'Stop the ground reshaping as you walk'. Takes effect immediately.", new AcceptableValueRange<float>(1f, 40f)));

        DebugLogging = config.Bind("Debug", "Logging", false,
            Describe(DebugCategory, "Debug logging", 100, "Write extra diagnostics to BepInEx/LogOutput.log.", advanced: true));
        DebugLoggingHotkey = config.Bind("Debug", "LoggingHotkey", KeyboardShortcut.Empty,
            Describe(DebugCategory, "Toggle debug logging hotkey", 90, "Toggles Debug logging on and off. Unbound by default.", advanced: true));
        DebugSoundProbe = config.Bind("Debug", "SoundProbe", false,
            Describe(DebugCategory, "Sound probe", 80,
                "Writes rate-limited audio diagnostics ([probe] lines) to BepInEx/LogOutput.log: gunshot timing, burst end, distance-band clip choice, "
                + "clip formats and load state, occlusion release, bullet cracks, reverb sources, mixer values, the audio rooms, occlusion state and filter cutoffs of far or cross-environment shots, "
                + "and whether other players' stereo gear sounds and mono footsteps are placed in 3D by the spatializer (level and correlation of the source's left and right output). "
                + "Adds a short-lived script filter to a few sampled audio sources while on. Costs some performance while on. Takes effect immediately.", advanced: true));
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
