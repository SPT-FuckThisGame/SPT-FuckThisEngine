namespace FuckThisEngine.Gunshots;

/// <summary>The bank repair rules; the names appear in the debug log and in the editor fixture's report.</summary>
internal enum BankRule
{
    /// <summary>R1: an empty mid or far group takes over the nearer one.</summary>
    EmptyBand,

    /// <summary>R2: a group of an unsilenced bank holding a "silenced" clip takes over the nearer group.</summary>
    SilencedClip,

    /// <summary>R3: a silenced bank's close group holding the paired unsilenced bank's close clip takes over the mid group.</summary>
    LeakedClose,

    /// <summary>R4: a silenced-only bank's <c>Rolloff</c> outside the range every other silenced bank uses is set to its typical value.</summary>
    SilencedRolloff,

    /// <summary>R5: an outdoor group holding an "indoor" clip, or an indoor group holding an "outdoor" clip, takes the right clips.</summary>
    SlotMixup,
}
