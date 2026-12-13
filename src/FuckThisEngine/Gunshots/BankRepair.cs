using System;
using System.Collections.Generic;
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
/// again exactly.
/// </para>
/// <para>
/// <c>WeaponSoundPlayer.IsSilenced</c>'s setter only copies <c>Body</c> and <c>Tail</c> into empty silenced slots,
/// so every bank that <c>FireBullet</c> or <c>StopFiringLoop</c> can pick is already registered by <c>Init</c>
/// (bank objects, not slot assignments, carry the data). The setter needs no patch of its own.
/// </para>
/// </remarks>
internal static class BankRepair
{
    private static readonly Dictionary<int, BankRecord> Records = new();
    private static bool _faulted;

    /// <summary>Whether the repair is currently applied to banks.</summary>
    internal static bool Active => Settings.Enabled.Value && Settings.GunshotsRepairBanks.Value;

    /// <summary>Whether <paramref name="bank"/> was found on a weapon sound player since the plugin started.</summary>
    internal static bool IsWeaponBank(SoundBank bank)
    {
        return bank != null && Records.ContainsKey(bank.GetInstanceID());
    }

    /// <summary>Applies the patch and starts following the settings.</summary>
    internal static void Install(Harmony harmony)
    {
        harmony.CreateClassProcessor(typeof(InitPatch)).Patch();
        Settings.Enabled.SettingChanged += OnSettingChanged;
        Settings.GunshotsRepairBanks.SettingChanged += OnSettingChanged;
        Settings.GunshotsRepairSilencedFarBands.SettingChanged += OnSettingChanged;
    }

    /// <summary>Stops following the settings and gives the game its original data back.</summary>
    internal static void Uninstall()
    {
        Settings.Enabled.SettingChanged -= OnSettingChanged;
        Settings.GunshotsRepairBanks.SettingChanged -= OnSettingChanged;
        Settings.GunshotsRepairSilencedFarBands.SettingChanged -= OnSettingChanged;
        foreach (var record in Records.Values)
        {
            record.Restore();
        }

        Records.Clear();
    }

    #region Registry

    /// <summary>Registers every bank on <paramref name="player"/> in its slot class and repairs the new ones.</summary>
    private static void Register(WeaponSoundPlayer player)
    {
        Prune();

        // Unsilenced slots first, so a bank aliased into a silenced slot is classified unsilenced from the start.
        Note(player.Body, false, null);
        Note(player.Tail, false, null);
        Note(player.Doublet, false, null);
        Note(player.BodySilenced, true, player.Body);
        Note(player.TailSilenced, true, player.Tail);
        Note(player.DoubletSilenced, true, player.Doublet);
    }

    private static void Note(SoundBank bank, bool silencedSlot, SoundBank partner)
    {
        if (bank == null)
        {
            return;
        }

        var id = bank.GetInstanceID();
        if (!Records.TryGetValue(id, out var record))
        {
            record = new BankRecord(bank);
            Records.Add(id, record);
        }

        if (!record.Note(silencedSlot, partner))
        {
            return;
        }

        // A new bank, or one that was found in another kind of slot or next to another partner: its rules changed.
        record.Restore();
        if (Active)
        {
            record.Apply(Settings.GunshotsRepairSilencedFarBands.Value);
        }
    }

    /// <summary>Drops records of banks whose asset was unloaded; their data is gone with them.</summary>
    private static void Prune()
    {
        List<int> unloaded = null;
        foreach (var pair in Records)
        {
            if (pair.Value.Bank == null)
            {
                (unloaded ??= new List<int>()).Add(pair.Key);
            }
        }

        if (unloaded == null)
        {
            return;
        }

        for (var i = 0; i < unloaded.Count; i++)
        {
            Records.Remove(unloaded[i]);
        }
    }

    private static void OnSettingChanged(object sender, EventArgs args)
    {
        // Restore everything, then repair again under the new settings: the result never depends on the history.
        var active = Active;
        var silencedFarBands = Settings.GunshotsRepairSilencedFarBands.Value;
        foreach (var record in Records.Values)
        {
            record.Restore();
            if (active)
            {
                record.Apply(silencedFarBands);
            }
        }
    }

    #endregion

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
                Register(__instance);
            }
            catch (Exception exception)
            {
                if (!_faulted)
                {
                    _faulted = true;
                    Plugin.Log.LogError("Gunshot bank repair failed for a weapon; further failures are not logged: " + exception);
                }
            }
        }
    }

    #endregion
}
