using System.Collections.Generic;
using EFT;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// The <see cref="BankRecord"/> of every <see cref="SoundBank"/> found on a <see cref="WeaponSoundPlayer"/>, and the
/// registration and repair logic the plugin runs. Free of BepInEx settings and Harmony, so the editor fixture
/// drives the same code on the game's weapon prefabs.
/// </summary>
/// <remarks>
/// Banks are shared ScriptableObject assets, found by <c>GetInstanceID()</c>: a reloaded asset is a new instance and
/// is repaired again.
/// </remarks>
internal sealed class BankRegistry
{
    private readonly Dictionary<int, BankRecord> _records = new();

    /// <summary>Every registered bank.</summary>
    internal Dictionary<int, BankRecord>.ValueCollection Records => _records.Values;

    /// <summary>Whether <paramref name="bank"/> was registered.</summary>
    internal bool Contains(SoundBank bank)
    {
        return bank != null && _records.ContainsKey(bank.GetInstanceID());
    }

    /// <summary>Registers every bank on <paramref name="player"/> in its slot class and repairs the new ones.</summary>
    /// <param name="player">The weapon's sound player.</param>
    /// <param name="active">Whether to repair; false only registers.</param>
    /// <param name="options">The optional rules to apply.</param>
    internal void Register(WeaponSoundPlayer player, bool active, in BankRepairOptions options)
    {
        Prune();

        // Unsilenced slots first, so a bank aliased into a silenced slot is classified unsilenced from the start.
        Note(player.Body, false, null, active, options);
        Note(player.Tail, false, null, active, options);
        Note(player.Doublet, false, null, active, options);
        Note(player.BodySilenced, true, player.Body, active, options);
        Note(player.TailSilenced, true, player.Tail, active, options);
        Note(player.DoubletSilenced, true, player.Doublet, active, options);
    }

    /// <summary>Restores every bank, then repairs again under <paramref name="options"/> when <paramref name="active"/>: the result never depends on the history.</summary>
    internal void Reapply(bool active, in BankRepairOptions options)
    {
        foreach (var record in _records.Values)
        {
            record.Restore();
            if (active)
            {
                record.Apply(in options);
            }
        }
    }

    /// <summary>Gives the game's data back and forgets every bank.</summary>
    internal void Clear()
    {
        foreach (var record in _records.Values)
        {
            record.Restore();
        }

        _records.Clear();
    }

    private void Note(SoundBank bank, bool silencedSlot, SoundBank partner, bool active, in BankRepairOptions options)
    {
        if (bank == null)
        {
            return;
        }

        var id = bank.GetInstanceID();
        if (!_records.TryGetValue(id, out var record))
        {
            record = new BankRecord(bank);
            _records.Add(id, record);
        }

        if (!record.Note(silencedSlot, partner))
        {
            return;
        }

        // A new bank, or one that was found in another kind of slot or next to another partner: its rules changed.
        record.Restore();
        if (active)
        {
            record.Apply(in options);
        }
    }

    /// <summary>Drops records of banks whose asset was unloaded; their data is gone with them.</summary>
    private void Prune()
    {
        List<int> unloaded = null;
        foreach (var pair in _records)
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
            _records.Remove(unloaded[i]);
        }
    }
}
