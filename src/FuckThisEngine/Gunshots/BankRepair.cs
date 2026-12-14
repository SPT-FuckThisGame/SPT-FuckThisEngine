using System;
using EFT;
using HarmonyLib;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Repairs holes and mix-ups in the <see cref="SoundBank"/> data of every <see cref="WeaponSoundPlayer"/> the game
/// creates, and undoes them on request.
/// </summary>
/// <remarks>
/// <para>
/// Data only, at <c>WeaponSoundPlayer.Init</c> and on settings changes: no code runs per shot. Banks are shared
/// ScriptableObject assets, so a bank is processed once per instance (a reloaded asset is a new instance and is
/// processed again) and every change goes through the <see cref="BankRecord"/> journal, which turns the repair off
/// again exactly. The registry and the rules live in <see cref="BankRegistry"/> and <see cref="BankRecord"/>; this
/// class ties them to the settings and to <c>Init</c>.
/// </para>
/// <para>
/// <c>WeaponSoundPlayer.IsSilenced</c>'s setter only copies <c>Body</c> and <c>Tail</c> into empty silenced slots,
/// so every bank that <c>FireBullet</c> or <c>StopFiringLoop</c> can pick is already registered by <c>Init</c>
/// (bank objects, not slot assignments, carry the data). The setter needs no patch of its own.
/// </para>
/// </remarks>
internal static class BankRepair
{
    private static readonly BankRegistry Registry = new();
    private static bool _faulted;

    /// <summary>Whether the repair is currently applied to banks.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsRepairBanks.Value;

    /// <summary>The optional rules as currently set.</summary>
    internal static BankRepairOptions Options => new(
        Settings.GunshotsRepairSilencedFarBands.Value,
        Settings.GunshotsRepairSilencedRolloff.Value,
        Settings.GunshotsRepairSlotMixups.Value);

    /// <summary>Whether <paramref name="bank"/> was found on a weapon sound player since the plugin started.</summary>
    internal static bool IsWeaponBank(SoundBank bank)
    {
        return Registry.Contains(bank);
    }

    /// <summary>Applies the patch and starts following the settings.</summary>
    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(InitPatch)).Patch();
        Settings.Enabled.SettingChanged += OnSettingChanged;
        Settings.GunshotsRepairBanks.SettingChanged += OnSettingChanged;
        Settings.GunshotsRepairSilencedFarBands.SettingChanged += OnSettingChanged;
        Settings.GunshotsRepairSilencedRolloff.SettingChanged += OnSettingChanged;
        Settings.GunshotsRepairSlotMixups.SettingChanged += OnSettingChanged;
    }

    /// <summary>Stops following the settings and gives the game its original data back.</summary>
    internal static void Uninstall()
    {
        Settings.Enabled.SettingChanged -= OnSettingChanged;
        Settings.GunshotsRepairBanks.SettingChanged -= OnSettingChanged;
        Settings.GunshotsRepairSilencedFarBands.SettingChanged -= OnSettingChanged;
        Settings.GunshotsRepairSilencedRolloff.SettingChanged -= OnSettingChanged;
        Settings.GunshotsRepairSlotMixups.SettingChanged -= OnSettingChanged;
        Registry.Clear();
    }

    private static void OnSettingChanged(object sender, EventArgs args)
    {
        Registry.Reapply(Active, Options);
    }

    #region Harmony patches

    /// <summary>
    /// Postfix on <c>WeaponSoundPlayer.Init</c>, the override that runs once per created weapon. A failure is
    /// logged once and leaves the weapon's own initialisation untouched.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSoundPlayer), nameof(WeaponSoundPlayer.Init), typeof(BifacialTransform))]
    private static class InitPatch
    {
        private static void Postfix(WeaponSoundPlayer __instance)
        {
            try
            {
                Registry.Register(__instance, Active, Options);
            }
            catch (Exception exception)
            {
                PatchFault.Report(ref _faulted, "Gunshot bank repair", exception);
            }
        }
    }

    #endregion
}
