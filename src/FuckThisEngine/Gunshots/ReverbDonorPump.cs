using System;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Calls <see cref="ReverbOcclusion.FollowAll"/> every frame. <see cref="ReverbOcclusion"/> keeps it disabled
/// while no gunshot reverb source is registered, so it costs nothing then.
/// </summary>
internal sealed class ReverbDonorPump : MonoBehaviour
{
    private bool _faulted;

    private void LateUpdate()
    {
        try
        {
            ReverbOcclusion.FollowAll();
        }
        catch (Exception exception)
        {
            // Stop instead of failing every frame; the setting toggle or the next gunshot starts it again.
            enabled = false;
            PatchFault.Report(ref _faulted, "Gunshot reverb occlusion", exception);
        }
    }
}
