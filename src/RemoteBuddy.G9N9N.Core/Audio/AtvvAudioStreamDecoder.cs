using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.Core.Audio;

/// <summary>Reassembles BLE audio notifications into negotiated ATVV frames and decodes IMA ADPCM.</summary>
public sealed class AtvvAudioStreamDecoder
{
    private readonly object _gate = new();
    private readonly ImaAdpcmDecoder _decoder = new();
    private readonly List<byte> _pending = [];
    private readonly int _frameSize;
    private readonly double _sampleRate;
    private (short Predictor, byte StepIndex, ushort FrameNumber)? _sync;
    private ushort _frameNumber;
    private bool _hasFrameCounter;

    public event EventHandler<short[]>? PcmDecoded;
    public event EventHandler<string>? Diagnostic;

    public AtvvAudioStreamDecoder(AtvvCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        _frameSize = capabilities.ReportedFrameSize ?? 120;
        if (_frameSize is < 1 or > 512)
            throw new ArgumentOutOfRangeException(nameof(capabilities), "ATVV frame size is outside the supported range.");

        _sampleRate = capabilities.SampleRate;
        _decoder.Reset();
    }

    public int PendingBytes { get { lock (_gate) return _pending.Count; } }
    public int FrameSize => _frameSize;
    public double SampleRate => _sampleRate;

    public void Synchronize(short predictor, byte stepIndex, ushort frameNumber)
    {
        lock (_gate)
        {
            if (stepIndex > 88)
            {
                Diagnostic?.Invoke(this, $"Discarded AUDIO_SYNC with invalid step index {stepIndex}.");
                return;
            }

            _sync = (predictor, stepIndex, frameNumber);
            if (frameNumber != 0) _hasFrameCounter = true;
        }
    }

    public void Append(ReadOnlySpan<byte> notification)
    {
        if (notification.IsEmpty) return;
        lock (_gate)
        {
            if (_pending.Count + notification.Length > 64 * 1024)
            {
                _pending.Clear();
                _decoder.Reset();
                _sync = null;
                Diagnostic?.Invoke(this, "Audio reassembly buffer exceeded 64 KiB; stream decoder reset.");
                return;
            }

            foreach (byte value in notification) _pending.Add(value);

            while (_pending.Count >= _frameSize)
            {
                byte[] frame = _pending.GetRange(0, _frameSize).ToArray();
                _pending.RemoveRange(0, _frameSize);
                DecodeFrame(frame);
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _pending.Clear();
            _decoder.Reset();
            _sync = null;
            _frameNumber = 0;
            _hasFrameCounter = false;
        }
    }

    private void DecodeFrame(ReadOnlySpan<byte> frame)
    {
        if (_sync is { } sync)
        {
            bool apply = !_hasFrameCounter || sync.FrameNumber == 0 ||
                         unchecked((short)(_frameNumber - sync.FrameNumber)) >= 0;
            if (apply)
            {
                _decoder.Synchronize(sync.Predictor, sync.StepIndex);
                _sync = null;
            }
        }

        short[] pcm = new short[frame.Length * 2];
        _decoder.Decode(frame, pcm);
        _frameNumber++;
        PcmDecoded?.Invoke(this, pcm);
    }
}
