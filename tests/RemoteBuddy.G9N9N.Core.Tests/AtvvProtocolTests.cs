using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.Core.Tests;

public sealed class AtvvProtocolTests
{
    [Fact]
    public void AtvvCharacteristicUuidsAreStable()
    {
        Assert.Equal(Guid.Parse("AB5E0001-5A21-4F05-BC7D-AF01F617B664"), AtvvProtocol.ServiceUuid);
        Assert.Equal(Guid.Parse("AB5E0002-5A21-4F05-BC7D-AF01F617B664"), AtvvProtocol.TransmitUuid);
        Assert.Equal(Guid.Parse("AB5E0003-5A21-4F05-BC7D-AF01F617B664"), AtvvProtocol.AudioUuid);
        Assert.Equal(Guid.Parse("AB5E0004-5A21-4F05-BC7D-AF01F617B664"), AtvvProtocol.ControlUuid);
    }

    [Fact]
    public void ParsesAudioStartAndSessionId()
    {
        byte[] packet = [0x04, 0x01, 0x02, 0x7A];
        Assert.True(AtvvProtocol.TryParseAudioStart(packet, out byte interaction, out byte codec, out byte sessionId));
        Assert.Equal(1, interaction);
        Assert.Equal(2, codec);
        Assert.Equal(0x7A, sessionId);
    }

    [Fact]
    public void RejectsMalformedAudioStart()
    {
        Assert.False(AtvvProtocol.TryParseAudioStart([0x04, 0x01], out _, out _, out _));
    }

    [Fact]
    public void ParsesCapabilities()
    {
        byte[] packet = [0x0B, 0x01, 0x00, 0x02, 0x03, 0x00, 0x78];
        var capabilities = AtvvProtocol.ParseCapabilities(packet);
        Assert.NotNull(capabilities);
        Assert.Equal(16_000, capabilities.SampleRate);
        Assert.Equal(120, capabilities.ReportedFrameSize);
    }


    [Fact]
    public void BuildsLegacyMicrophoneCommandsWithoutSessionId()
    {
        Assert.Equal(new byte[] { 0x0C, 0x00, 0x02 }, AtvvProtocol.BuildMicrophoneOpen(version: 0x0004));
        Assert.Equal(new byte[] { 0x0D }, AtvvProtocol.BuildMicrophoneClose(0, version: 0x0004));
    }

    [Fact]
    public void ParsesAudioSyncAndRejectsInvalidStepIndex()
    {
        byte[] packet = [0x0A, 0x00, 0x00, 0x2A, 0x12, 0x34, 0x58];
        Assert.True(AtvvProtocol.TryParseAudioSync(packet, out short predictor, out byte step, out ushort frame));
        Assert.Equal(0x1234, predictor);
        Assert.Equal(88, step);
        Assert.Equal(42, frame);
        packet[6] = 89;
        Assert.False(AtvvProtocol.TryParseAudioSync(packet, out _, out _, out _));
    }
}
