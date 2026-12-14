using RemoteBuddy.G9N9N.Core.Audio;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.Core.Tests;

public sealed class AtvvAudioStreamDecoderTests
{
    [Fact]
    public void BuffersPartialNotificationsUntilFullFrameArrives()
    {
        var decoder = new AtvvAudioStreamDecoder(new AtvvCapabilities(0x0100, 0x02, 0x03, 4, 0x02, 16_000));
        short[]? decoded = null;
        decoder.PcmDecoded += (_, samples) => decoded = samples;

        decoder.Append([0x11, 0x11]);
        Assert.Null(decoded);
        Assert.Equal(2, decoder.PendingBytes);

        decoder.Append([0x11, 0x11]);
        Assert.NotNull(decoded);
        Assert.Equal(8, decoded!.Length);
        Assert.Equal(0, decoder.PendingBytes);
    }

    [Fact]
    public void AppliesAudioSyncBeforeNextFrame()
    {
        var decoder = new AtvvAudioStreamDecoder(new AtvvCapabilities(0x0100, 0x02, 0x03, 2, 0x02, 16_000));
        short[]? decoded = null;
        decoder.Synchronize(1000, 10, 0);
        decoder.PcmDecoded += (_, samples) => decoded = samples;
        decoder.Append([0x00, 0x00]);
        Assert.NotNull(decoded);
        Assert.True(decoded![0] > 1000);
    }

    [Fact]
    public void LargeG9N9NFrameIsStillDecodedAsRawAdpcm()
    {
        var decoder = new AtvvAudioStreamDecoder(new AtvvCapabilities(0x0100, 0x02, 0x03, 134, 0x02, 16_000));
        short[]? decoded = null;
        decoder.PcmDecoded += (_, samples) => decoded = samples;
        decoder.Append(new byte[134]);
        Assert.NotNull(decoded);
        Assert.Equal(268, decoded!.Length);
    }
}
