using System;
using UnityEngine;

namespace FuckThisEngine.Rendering;

/// <summary>
/// Lowers the terrain heightmap pixel error so ground near the player is drawn at full mesh detail instead of
/// visibly reshaping as you walk.
/// </summary>
/// <remarks>
/// The outdoor map terrains are authored with <c>heightmapPixelError</c> 15 (Woods), 20 (Reserve), 30 (Customs)
/// and 40 (Shoreline, Lighthouse) against Unity's default of 5, and no game code changes it. Unity's terrain has no
/// geomorphing, so every LOD switch of a terrain patch is an instant change of its shape. The value is set through
/// the quality-level override (<see cref="QualitySettings.terrainQualityOverrides"/>), which every terrain obeys
/// unless it sets <c>ignoreQualitySettings</c> (none does): it covers terrains loaded now and later and needs no
/// per-terrain tracking. Switching it off puts the quality level's own flags and value back.
/// </remarks>
internal static class TerrainDetail
{
    private static bool _applied;
    private static TerrainQualityOverrides _savedOverrides;
    private static float _savedPixelError;

    /// <summary>Applies the current settings and starts following them.</summary>
    internal static void Install()
    {
        Settings.Enabled.SettingChanged += OnSettingChanged;
        Settings.TerrainRefineHeightmap.SettingChanged += OnSettingChanged;
        Settings.TerrainHeightmapPixelError.SettingChanged += OnSettingChanged;
        Apply();
    }

    /// <summary>Stops following the settings and puts the quality level's own values back.</summary>
    internal static void Uninstall()
    {
        Settings.Enabled.SettingChanged -= OnSettingChanged;
        Settings.TerrainRefineHeightmap.SettingChanged -= OnSettingChanged;
        Settings.TerrainHeightmapPixelError.SettingChanged -= OnSettingChanged;
        Restore();
    }

    private static void OnSettingChanged(object sender, EventArgs args)
    {
        Apply();
    }

    private static void Apply()
    {
        if (!Settings.Enabled.Value || !Settings.TerrainRefineHeightmap.Value)
        {
            Restore();
            return;
        }

        if (!_applied)
        {
            _savedOverrides = QualitySettings.terrainQualityOverrides;
            _savedPixelError = QualitySettings.terrainPixelError;
            _applied = true;
        }

        QualitySettings.terrainQualityOverrides = _savedOverrides | TerrainQualityOverrides.PixelError;
        QualitySettings.terrainPixelError = Settings.TerrainHeightmapPixelError.Value;
        Plugin.LogDebug("Terrain pixel error override " + QualitySettings.terrainPixelError + " (quality level "
            + QualitySettings.GetQualityLevel() + ", saved overrides " + _savedOverrides + ", saved pixel error " + _savedPixelError + ").");
    }

    private static void Restore()
    {
        if (!_applied)
        {
            return;
        }

        QualitySettings.terrainQualityOverrides = _savedOverrides;
        QualitySettings.terrainPixelError = _savedPixelError;
        _applied = false;
        Plugin.LogDebug("Terrain pixel error override removed.");
    }
}
