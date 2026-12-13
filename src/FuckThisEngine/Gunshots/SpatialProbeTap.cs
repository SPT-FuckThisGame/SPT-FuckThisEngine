using System.Threading;
using UnityEngine;

namespace FuckThisEngine.Gunshots;

/// <summary>
/// Sound-probe only: a script filter added to the object of a sampled audio source. Unity calls
/// <see cref="OnAudioFilterRead"/> on the audio thread with the audio that has left the source's own chain (the
/// spatializer runs before the effect components while <c>spatializePostEffects</c> is false, which the game sets),
/// and it also sees the voices <c>PlayOneShot</c> starts, which <c>AudioSource.GetOutputData</c> may not.
/// </summary>
/// <remarks>
/// <para>
/// The main thread arms it, the audio thread sums the squares of the first two channels over
/// <see cref="Windows"/> consecutive windows of <see cref="FramesPerWindow"/> frames and then flags it done, which
/// the main thread reads. Nothing here allocates or calls Unity API, as the audio thread requires.
/// </para>
/// </remarks>
internal sealed class SpatialProbeTap : MonoBehaviour
{
    /// <summary>Windows measured per arming.</summary>
    internal const int Windows = 3;

    /// <summary>Frames in one window (about 43 ms at 48 kHz).</summary>
    internal const int FramesPerWindow = 2048;

    private const int Idle = 0;
    private const int Collecting = 1;
    private const int Done = 2;

    /// <summary>Sum of left squares per window.</summary>
    internal readonly double[] SumLeft = new double[Windows];

    /// <summary>Sum of right squares per window.</summary>
    internal readonly double[] SumRight = new double[Windows];

    /// <summary>Sum of left times right per window.</summary>
    internal readonly double[] SumCross = new double[Windows];

    /// <summary>Frames in each finished window.</summary>
    internal readonly int[] Frames = new int[Windows];

    /// <summary>Channel count of the last callback.</summary>
    internal int Channels;

    private int _state;
    private int _window;
    private int _frames;
    private double _left;
    private double _right;
    private double _cross;

    /// <summary>Whether all windows are measured.</summary>
    internal bool Finished => Volatile.Read(ref _state) == Done;

    /// <summary>Windows measured so far.</summary>
    internal int WindowsDone => Volatile.Read(ref _window);

    /// <summary>Starts a measurement; the next audio blocks fill the windows.</summary>
    internal void Arm()
    {
        Volatile.Write(ref _state, Idle);
        _window = 0;
        _frames = 0;
        _left = 0;
        _right = 0;
        _cross = 0;
        Channels = 0;
        Volatile.Write(ref _state, Collecting);
    }

    /// <summary>Stops collecting.</summary>
    internal void Disarm()
    {
        Volatile.Write(ref _state, Idle);
    }

    // Called by Unity on the audio thread for every block while the object's source is playing.
    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (Volatile.Read(ref _state) != Collecting || channels < 1)
        {
            return;
        }

        Channels = channels;
        var second = channels > 1 ? 1 : 0;
        var frames = data.Length / channels;
        for (var i = 0; i < frames; i++)
        {
            double left = data[i * channels];
            double right = data[i * channels + second];
            _left += left * left;
            _right += right * right;
            _cross += left * right;
        }

        _frames += frames;
        if (_frames < FramesPerWindow)
        {
            return;
        }

        var window = _window;
        SumLeft[window] = _left;
        SumRight[window] = _right;
        SumCross[window] = _cross;
        Frames[window] = _frames;
        _left = 0;
        _right = 0;
        _cross = 0;
        _frames = 0;
        Volatile.Write(ref _window, window + 1);
        if (window + 1 >= Windows)
        {
            Volatile.Write(ref _state, Done);
        }
    }
}
