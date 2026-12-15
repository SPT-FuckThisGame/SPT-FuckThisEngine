using EFT;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// One journalled change to a <see cref="SoundBank"/>: a replaced <see cref="DistanceVarity"/> reference, with what
/// it takes to put the original back.
/// </summary>
internal readonly struct BankChange
{
    /// <summary>The rule that made the change.</summary>
    internal readonly BankRule Rule;

    /// <summary>Environment index of the replaced group.</summary>
    internal readonly int Environment;

    /// <summary>Index of the replaced group in <see cref="Owner"/>.</summary>
    internal readonly int Group;

    /// <summary>The <c>EnvironmentVariety.Clips</c> array holding the replaced group.</summary>
    internal readonly DistanceVarity[] Owner;

    /// <summary>The group the rule replaced.</summary>
    internal readonly DistanceVarity OriginalGroup;

    /// <summary>Records the group currently at <paramref name="owner"/>[<paramref name="group"/>], before the rule replaces it.</summary>
    internal BankChange(BankRule rule, int environment, DistanceVarity[] owner, int group)
    {
        Rule = rule;
        Environment = environment;
        Group = group;
        Owner = owner;
        OriginalGroup = owner[group];
    }
}
