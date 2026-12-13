using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Sound-probe only: drives the spatial samples every frame. It is enabled only while a sample is running.
/// </summary>
internal sealed class SpatialProbePump : MonoBehaviour
{
    private void Update()
    {
        SoundProbe.PumpSpatial();
    }
}
