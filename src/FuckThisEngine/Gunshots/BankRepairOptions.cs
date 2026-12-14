namespace FuckThisEngine.Gunshots;

/// <summary>
/// The repair rules that have a setting of their own. R1 to R3 (empty bands of unsilenced banks, "silenced" clips
/// in unsilenced banks, leaked close clips) run whenever the repair is on. A value type, so the registration path
/// reads the settings without allocating, and so the editor fixture can pass options without BepInEx.
/// </summary>
internal readonly struct BankRepairOptions
{
    /// <summary>R1 also fills the empty far bands of silenced-only banks.</summary>
    internal readonly bool SilencedFarBands;

    /// <summary>R4: out-of-range rolloffs of silenced-only banks.</summary>
    internal readonly bool SilencedRolloff;

    /// <summary>R5: indoor clips in outdoor groups and outdoor clips in indoor groups.</summary>
    internal readonly bool SlotMixups;

    internal BankRepairOptions(bool silencedFarBands, bool silencedRolloff, bool slotMixups)
    {
        SilencedFarBands = silencedFarBands;
        SilencedRolloff = silencedRolloff;
        SlotMixups = slotMixups;
    }
}
