using EFT;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// One journalled change to a <see cref="SoundBank"/>: a replaced <see cref="DistanceVarity"/> reference or a
/// replaced <c>Rolloff</c>, with what it takes to put the original back.
/// </summary>
internal readonly struct BankChange
{
    /// <summary>The rule that made the change.</summary>
    internal readonly BankRule Rule;

    /// <summary>Environment index of a group change; 0 for a rolloff change.</summary>
    internal readonly int Environment;

    /// <summary>Index of the replaced group in <see cref="Owner"/>; 0 for a rolloff change.</summary>
    internal readonly int Group;

    /// <summary>The <c>EnvironmentVariety.Clips</c> array holding the replaced group; null for a rolloff change.</summary>
    internal readonly DistanceVarity[] Owner;

    /// <summary>The group the rule replaced; null for a rolloff change.</summary>
    internal readonly DistanceVarity OriginalGroup;

    /// <summary>The <c>Rolloff</c> the rule replaced; 0 for a group change.</summary>
    internal readonly float OriginalRolloff;

    private BankChange(BankRule rule, int environment, int group, DistanceVarity[] owner, DistanceVarity originalGroup, float originalRolloff)
    {
        Rule = rule;
        Environment = environment;
        Group = group;
        Owner = owner;
        OriginalGroup = originalGroup;
        OriginalRolloff = originalRolloff;
    }

    /// <summary>Whether the change replaced a clip group (otherwise the rolloff).</summary>
    internal bool IsGroup => Owner != null;

    internal static BankChange ForGroup(BankRule rule, int environment, DistanceVarity[] owner, int group)
    {
        return new BankChange(rule, environment, group, owner, owner[group], 0f);
    }

    internal static BankChange ForRolloff(BankRule rule, float originalRolloff)
    {
        return new BankChange(rule, 0, 0, null, null, originalRolloff);
    }
}
