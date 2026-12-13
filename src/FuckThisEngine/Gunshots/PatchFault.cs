using System;

namespace FuckThisEngine.Gunshots;

/// <summary>Reports a failure inside a Harmony patch once, so a broken patch cannot flood the log every shot.</summary>
internal static class PatchFault
{
    /// <summary>Logs <paramref name="exception"/> the first time <paramref name="reported"/> is false and sets it.</summary>
    internal static void Report(ref bool reported, string feature, Exception exception)
    {
        if (reported)
        {
            return;
        }

        reported = true;
        Plugin.Log.LogError(feature + " failed; further failures are not logged: " + exception);
    }
}
