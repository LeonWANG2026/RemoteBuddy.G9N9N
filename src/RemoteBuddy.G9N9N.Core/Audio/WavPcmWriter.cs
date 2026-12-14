using System.Buffers.Binary;

namespace RemoteBuddy.G9N9N.Core.Audio;

/// <summary>Writes mono/stereo 16-bit PCM WAV data and finalizes RIFF sizes on disposal.</summary>
public sealed class WavPcmWriter : IDisposable
{
    private readonly FileStream _stream;
    private readonly int _sampleRate;
    private readonly short _channels;
    private long _dataLength;
    private bool _disposed;

    public WavPcmWriter(string path, int sampleRate = 16_000, short channels = 1)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels));

        _sampleRate = sampleRate;
        _channels = channels;
        _stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        WriteHeader(0);
    }

    public void WriteSamples(ReadOnlySpan<short> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (samples.Length == 0) return;

        int byteCount = checked(samples.Length * sizeof(short));
        byte[] bytes = new byte[byteCount];
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), samples[i]);

        _stream.Write(bytes);
        _dataLength += byteCount;
    }

    private void WriteHeader(uint dataLength)
    {
        Span<byte> header = stackalloc byte[44];
        header.Clear();
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..8], 36 + dataLength);
        "WAVE"u8.CopyTo(header[8..]);
        "fmt "u8.CopyTo(header[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..20], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(header[20..22], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[22..24], (ushort)_channels);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..28], (uint)_sampleRate);
        uint byteRate = (uint)(_sampleRate * _channels * sizeof(short));
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..32], byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..34], (ushort)(_channels * sizeof(short)));
        BinaryPrimitives.WriteUInt16LittleEndian(header[34..36], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..44], dataLength);
        _stream.Position = 0;
        _stream.Write(header);
        _stream.Position = _stream.Length;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_dataLength > uint.MaxValue - 36)
            throw new InvalidOperationException("WAV data exceeds the RIFF size limit.");

        WriteHeader((uint)_dataLength);
        _stream.Flush();
        _stream.Dispose();
        _disposed = true;
    }
}
