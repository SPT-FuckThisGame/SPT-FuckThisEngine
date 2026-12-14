using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// One <see cref="SoundBank"/> the plugin has seen on a <see cref="WeaponSoundPlayer"/>: the slots it was found in,
/// the repair rules for its distance bands and rolloff, and the journal that undoes every change.
/// </summary>
/// <remarks>
/// <para>
/// <c>SoundBank.PickClipsByDistance</c> reads three clip groups per environment (close, mid, far) and never falls
/// back to a neighbouring group, so an empty group means a null clip. The group rules replace one
/// <see cref="DistanceVarity"/> reference in <see cref="EnvironmentVariety.Clips"/> with another existing one (R5
/// allocates one new group only for a group that mixes environments; no bank holds one today); no array is edited
/// and no clip is created, so the original reference is all the journal needs to hold. R4 replaces
/// <see cref="SoundBank.Rolloff"/>, a float, and journals the old value.
/// </para>
/// <para>
/// The rules depend on the slot a bank is used in, not on its name: <c>Body</c>, <c>Tail</c> and <c>Doublet</c>
/// are unsilenced slots, their <c>*Silenced</c> counterparts silenced slots. A bank found in any unsilenced slot is
/// treated as unsilenced, whatever other slots reference it. R2 and R5 read clip names ("silenced", "indoor",
/// "outdoor"), the only thing that marks those mix-ups in the data.
/// </para>
/// </remarks>
internal sealed class BankRecord
{
    /// <summary>Clip groups per environment: close, mid, far.</summary>
    private const int GroupCount = 3;

    /// <summary><c>EnvironmentType.Outdoor</c>: the environment index of the outdoor groups.</summary>
    private const int OutdoorEnvironment = 0;

    /// <summary><c>EnvironmentType.Indoor</c>: the environment index of the indoor groups.</summary>
    private const int IndoorEnvironment = 1;

    private const string SilencedMarker = "silenced";
    private const string SilencMarker = "silenc";
    private const string IndoorMarker = "indoor";
    private const string OutdoorMarker = "outdoor";

    /// <summary>Lowest <c>Rolloff</c> (metres) a silenced-only bank keeps; every other silenced bank has 110 or more.</summary>
    internal const float SilencedRolloffMin = 100f;

    /// <summary>Highest <c>Rolloff</c> (metres) a silenced-only bank keeps; every other silenced bank has 160 or less.</summary>
    internal const float SilencedRolloffMax = 300f;

    /// <summary>The rolloff of a silenced-only bank above <see cref="SilencedRolloffMax"/>: what most silenced banks use.</summary>
    private const float SilencedRolloffForTooHigh = 130f;

    /// <summary>The rolloff of a silenced-only bank below <see cref="SilencedRolloffMin"/>: what most silenced banks use.</summary>
    private const float SilencedRolloffForTooLow = 120f;

    private readonly List<BankChange> _journal = new(4);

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
    internal bool SilencedOnly => InSilencedSlot && !InUnsilencedSlot;

    /// <summary>The changes currently applied, oldest first.</summary>
    internal IReadOnlyList<BankChange> Changes => _journal;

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
    /// <param name="options">The rules that have a setting of their own.</param>
    internal void Apply(in BankRepairOptions options)
    {
        var bank = Bank;
        if (bank == null)
        {
            return;
        }

        if (SilencedOnly && options.SilencedRolloff)
        {
            ClampSilencedRolloff();
        }

        if (bank.BlendOptions == null || bank.Environments == null)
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
                // Before every other group rule: R3 must see the mid group as authored, not one R1 or R5 copied.
                ReplaceLeakedClose(environment, groups);
            }

            if (options.SlotMixups && bank.HasEnvironment)
            {
                // Before the band fill, so the fill never copies a group that is about to be replaced.
                ReplaceWrongEnvironment(environment, groups);
            }

            if (SilencedOnly)
            {
                if (options.SilencedFarBands)
                {
                    FillEmptyBands(environment, groups);
                }

                continue;
            }

            FillEmptyBands(environment, groups);
            ReplaceSilencedClipsInUnsilenced(environment, groups);
        }
    }

    /// <summary>Puts every replaced group and rolloff back, newest first.</summary>
    internal void Restore()
    {
        for (var i = _journal.Count - 1; i >= 0; i--)
        {
            var change = _journal[i];
            if (change.IsGroup)
            {
                change.Owner[change.Group] = change.OriginalGroup;
            }
            else if (Bank != null)
            {
                Bank.Rolloff = change.OriginalRolloff;
            }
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
                Replace(BankRule.EmptyBand, environment, groups, group, groups[group - 1]);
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
                Replace(BankRule.SilencedClip, environment, groups, group, previous);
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
                Replace(BankRule.LeakedClose, environment, groups, 0, groups[1]);
                return;
            }
        }
    }

    /// <summary>
    /// R4: a silenced-only bank whose <c>Rolloff</c> lies outside [<see cref="SilencedRolloffMin"/>,
    /// <see cref="SilencedRolloffMax"/>] gets the value most silenced banks use. The body bank's rolloff is the
    /// audible range of the shot (the audio source's rolloff distance, also the supersonic crack's range); a tail
    /// bank's is never read.
    /// </summary>
    private void ClampSilencedRolloff()
    {
        var rolloff = Bank.Rolloff;
        float replacement;
        if (rolloff > SilencedRolloffMax)
        {
            replacement = SilencedRolloffForTooHigh;
        }
        else if (rolloff < SilencedRolloffMin)
        {
            replacement = SilencedRolloffForTooLow;
        }
        else
        {
            return;
        }

        _journal.Add(BankChange.ForRolloff(BankRule.SilencedRolloff, rolloff));
        Bank.Rolloff = replacement;

        if (Plugin.DebugEnabled)
        {
            Plugin.LogDebug("Gunshot bank repair: " + Bank.name + " " + BankRule.SilencedRolloff + ": " + rolloff + " -> " + replacement);
        }
    }

    /// <summary>
    /// R5: an outdoor group (environment 0) holding a clip named "indoor", or an indoor group (environment 1)
    /// holding one named "outdoor", plays the wrong room. It keeps its own clips of the right environment when it
    /// has any; otherwise it takes the nearest group of the same environment that has clips and none of the wrong
    /// one (the nearer band wins a tie). A bank with no right clip in the environment is left as authored (the AGS
    /// and UTES have outdoor recordings only).
    /// </summary>
    private void ReplaceWrongEnvironment(int environment, DistanceVarity[] groups)
    {
        string wrong;
        if (environment == OutdoorEnvironment)
        {
            wrong = IndoorMarker;
        }
        else if (environment == IndoorEnvironment)
        {
            wrong = OutdoorMarker;
        }
        else
        {
            return;
        }

        for (var group = 0; group < GroupCount; group++)
        {
            if (!HasClipNamed(groups[group], wrong))
            {
                continue;
            }

            var kept = ClipsWithout(groups[group], wrong);
            if (kept != null)
            {
                Replace(BankRule.SlotMixup, environment, groups, group, kept);
                continue;
            }

            var nearest = NearestGroupWithout(groups, group, wrong);
            if (nearest >= 0)
            {
                Replace(BankRule.SlotMixup, environment, groups, group, groups[nearest]);
            }
        }
    }

    private void Replace(BankRule rule, int environment, DistanceVarity[] groups, int index, DistanceVarity replacement)
    {
        var change = BankChange.ForGroup(rule, environment, groups, index);
        _journal.Add(change);
        groups[index] = replacement;

        if (Plugin.DebugEnabled)
        {
            Plugin.LogDebug("Gunshot bank repair: " + Bank.name + " env " + environment + " group " + index + " " + rule
                + ": [" + ClipNames(change.OriginalGroup) + "] -> [" + ClipNames(replacement) + "]");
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

    /// <summary>A new group with the clips of <paramref name="group"/> not named <paramref name="marker"/>; null when none remain.</summary>
    private static DistanceVarity ClipsWithout(DistanceVarity group, string marker)
    {
        var clips = group.Clips;
        var count = 0;
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i] != null && !NameContains(clips[i], marker))
            {
                count++;
            }
        }

        if (count == 0)
        {
            return null;
        }

        var kept = new AudioClip[count];
        var next = 0;
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i] != null && !NameContains(clips[i], marker))
            {
                kept[next++] = clips[i];
            }
        }

        return new DistanceVarity { Clips = kept };
    }

    /// <summary>
    /// The group nearest to <paramref name="group"/> that has clips and none named <paramref name="marker"/>; the
    /// nearer band wins a tie. -1 when there is none.
    /// </summary>
    private static int NearestGroupWithout(DistanceVarity[] groups, int group, string marker)
    {
        for (var distance = 1; distance < GroupCount; distance++)
        {
            var lower = group - distance;
            if (lower >= 0 && HasClips(groups[lower]) && !HasClipNamed(groups[lower], marker))
            {
                return lower;
            }

            var higher = group + distance;
            if (higher < GroupCount && HasClips(groups[higher]) && !HasClipNamed(groups[higher], marker))
            {
                return higher;
            }
        }

        return -1;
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
}
