using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// One <see cref="SoundBank"/> the plugin has seen on a <see cref="WeaponSoundPlayer"/>: the slots it was found in,
/// the repair rules for its distance bands, and the journal that undoes every change.
/// </summary>
/// <remarks>
/// <para>
/// <c>SoundBank.PickClipsByDistance</c> reads three clip groups per environment (close, mid, far) and never falls
/// back to a neighbouring group, so an empty group means a null clip. All rules replace one
/// <see cref="DistanceVarity"/> reference in <see cref="EnvironmentVariety.Clips"/> with another existing one; no
/// array is edited and no clip is created, so the original reference is all the journal needs to hold.
/// </para>
/// <para>
/// The rules depend on the slot a bank is used in, not on its name: <c>Body</c>, <c>Tail</c> and <c>Doublet</c>
/// are unsilenced slots, their <c>*Silenced</c> counterparts silenced slots. A bank found in any unsilenced slot is
/// treated as unsilenced, whatever other slots reference it.
/// </para>
/// </remarks>
internal sealed class BankRecord
{
    /// <summary>Clip groups per environment: close, mid, far.</summary>
    private const int GroupCount = 3;

    private const string SilencedMarker = "silenced";
    private const string SilencMarker = "silenc";

    private readonly List<Replacement> _journal = new(4);

    /// <summary>Unsilenced banks that shared a <c>WeaponSoundPlayer</c> with this bank's silenced slot.</summary>
    private readonly List<SoundBank> _partners = new(1);

    internal BankRecord(SoundBank bank)
    {
        Bank = bank;
    }

    internal SoundBank Bank { get; }

    internal bool InUnsilencedSlot { get; private set; }

    internal bool InSilencedSlot { get; private set; }

    /// <summary>True for a bank that was only ever found in silenced slots.</summary>
    private bool SilencedOnly => InSilencedSlot && !InUnsilencedSlot;

    #region Classification

    /// <summary>Records that the bank was found in a slot.</summary>
    /// <param name="silencedSlot">Whether the slot is a silenced one.</param>
    /// <param name="partner">For a silenced slot: the bank in the paired unsilenced slot on the same player, if any.</param>
    /// <returns>Whether this changes which rules apply, so the bank has to be restored and repaired again.</returns>
    internal bool Note(bool silencedSlot, SoundBank partner)
    {
        if (!silencedSlot)
        {
            var firstUnsilenced = !InUnsilencedSlot;
            InUnsilencedSlot = true;
            return firstUnsilenced;
        }

        var changed = !InSilencedSlot;
        InSilencedSlot = true;
        if (partner != null && !ReferenceEquals(partner, Bank) && !_partners.Contains(partner))
        {
            _partners.Add(partner);
            changed = true;
        }

        return changed;
    }

    #endregion

    #region Repair and restore

    /// <summary>Applies the repair rules to the bank's original data. Call <see cref="Restore"/> first.</summary>
    /// <param name="repairSilencedFarBands">Whether empty far bands of silenced-only banks are filled too.</param>
    internal void Apply(bool repairSilencedFarBands)
    {
        var bank = Bank;
        if (bank == null || bank.BlendOptions == null || bank.Environments == null)
        {
            // Without blend options only group 0 is ever used, so there is no band to repair.
            return;
        }

        // Without HasEnvironment the picker always uses environment 0.
        var environments = bank.HasEnvironment ? bank.Environments.Length : Math.Min(1, bank.Environments.Length);
        for (var environment = 0; environment < environments; environment++)
        {
            var groups = bank.Environments[environment]?.Clips;
            if (groups == null || groups.Length < GroupCount)
            {
                continue;
            }

            if (SilencedOnly)
            {
                // Before the far-band fill: R3 must see the mid group as authored, not one R1 copied from the leaked close group.
                ReplaceLeakedClose(environment, groups);
                if (repairSilencedFarBands)
                {
                    FillEmptyBands(environment, groups);
                }

                continue;
            }

            FillEmptyBands(environment, groups);
            ReplaceSilencedClipsInUnsilenced(environment, groups);
        }
    }

    /// <summary>Puts every replaced <see cref="DistanceVarity"/> reference back, newest first.</summary>
    internal void Restore()
    {
        for (var i = _journal.Count - 1; i >= 0; i--)
        {
            var replacement = _journal[i];
            replacement.Owner[replacement.Index] = replacement.Original;
        }

        _journal.Clear();
    }

    /// <summary>
    /// R1: an empty mid or far group takes over the nearer one, so the shot keeps its tail instead of ending
    /// in a null clip.
    /// </summary>
    private void FillEmptyBands(int environment, DistanceVarity[] groups)
    {
        for (var group = 1; group < GroupCount; group++)
        {
            if (!HasClips(groups[group]) && HasClips(groups[group - 1]))
            {
                Replace(environment, groups, group, groups[group - 1], "R1 empty band");
            }
        }
    }

    /// <summary>
    /// R2: an unsilenced bank whose mid or far group plays a "silenced" clip while the nearer group has none takes
    /// the nearer group (the RPK-16 indoor tail).
    /// </summary>
    private void ReplaceSilencedClipsInUnsilenced(int environment, DistanceVarity[] groups)
    {
        for (var group = 1; group < GroupCount; group++)
        {
            var previous = groups[group - 1];
            if (HasClipNamed(groups[group], SilencedMarker) && HasClips(previous) && !HasClipNamed(previous, SilencedMarker))
            {
                Replace(environment, groups, group, previous, "R2 silenced clip in unsilenced bank");
            }
        }
    }

    /// <summary>
    /// R3: a silenced bank whose close group still holds a clip of the paired unsilenced bank (the AK-74M suppressed
    /// tail) takes its mid group instead. The clip must not be named as a silenced one, and the mid group must exist.
    /// </summary>
    private void ReplaceLeakedClose(int environment, DistanceVarity[] groups)
    {
        if (!HasClips(groups[0]) || !HasClips(groups[1]))
        {
            return;
        }

        for (var i = 0; i < _partners.Count; i++)
        {
            var partnerGroups = _partners[i].Environments != null && environment < _partners[i].Environments.Length
                ? _partners[i].Environments[environment]?.Clips
                : null;
            if (partnerGroups != null && partnerGroups.Length > 0 && SharesUnsilencedClip(groups[0], partnerGroups[0]))
            {
                Replace(environment, groups, 0, groups[1], "R3 unsilenced close clip in silenced bank");
                return;
            }
        }
    }

    private void Replace(int environment, DistanceVarity[] groups, int index, DistanceVarity replacement, string rule)
    {
        var original = groups[index];
        _journal.Add(new Replacement(groups, index, original));
        groups[index] = replacement;

        if (Plugin.DebugEnabled)
        {
            Plugin.LogDebug("Gunshot bank repair: " + Bank.name + " env " + environment + " group " + index + " " + rule
                + ": [" + ClipNames(original) + "] -> [" + ClipNames(replacement) + "]");
        }
    }

    #endregion

    #region Clip helpers

    private static bool HasClips(DistanceVarity group)
    {
        var clips = group?.Clips;
        if (clips == null)
        {
            return false;
        }

        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i] != null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasClipNamed(DistanceVarity group, string marker)
    {
        var clips = group?.Clips;
        if (clips == null)
        {
            return false;
        }

        for (var i = 0; i < clips.Length; i++)
        {
            if (NameContains(clips[i], marker))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="close"/> holds a clip that <paramref name="partnerClose"/> holds too and that is not named as silenced.</summary>
    private static bool SharesUnsilencedClip(DistanceVarity close, DistanceVarity partnerClose)
    {
        var partnerClips = partnerClose?.Clips;
        if (partnerClips == null)
        {
            return false;
        }

        var clips = close.Clips;
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null || NameContains(clips[i], SilencMarker))
            {
                continue;
            }

            for (var j = 0; j < partnerClips.Length; j++)
            {
                if (clips[i] == partnerClips[j])
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool NameContains(AudioClip clip, string marker)
    {
        return clip != null && clip.name.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ClipNames(DistanceVarity group)
    {
        var clips = group?.Clips;
        if (clips == null || clips.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (var i = 0; i < clips.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(clips[i] != null ? clips[i].name : "null");
        }

        return builder.ToString();
    }

    #endregion

    private readonly struct Replacement
    {
        internal readonly DistanceVarity[] Owner;
        internal readonly int Index;
        internal readonly DistanceVarity Original;

        internal Replacement(DistanceVarity[] owner, int index, DistanceVarity original)
        {
            Owner = owner;
            Index = index;
            Original = original;
        }
    }
}
