using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.Core.Tests;

public sealed class G9N9NEtwPacketParserTests
{
    [Fact]
    public void DecodesEightByteIndexedReport()
    {
        byte[] report = [0x0A, 0, 0, 0, 0, 0, 0, 0];
        Assert.True(G9N9NEtwPacketParser.TryDecodeReport(0x0029, report, out string key, out bool down));
        Assert.Equal("Home", key);
        Assert.True(down);
    }

    [Fact]
    public void RecognizesReleaseReport()
    {
        Assert.True(G9N9NEtwPacketParser.TryDecodeReport(0x0029, [0, 0, 0, 0, 0, 0, 0, 0], out string key, out bool down));
        Assert.Empty(key);
        Assert.False(down);
    }

    [Fact]
    public void DoesNotParseUnrelatedAttribute()
    {
        byte[] packet = BuildAclPacket(0x002A, [0x1B, 0x29, 0x00, 0x0A, 0, 0, 0, 0, 0, 0, 0]);
        Assert.False(G9N9NEtwPacketParser.TryParseEvent402(3, packet, out _, out _, out _));
    }

    [Fact]
    public void ParsesExpectedAclNotification()
    {
        byte[] packet = BuildAclPacket(0x0029, [0x1B, 0x29, 0x00, 0x0A, 0, 0, 0, 0, 0, 0, 0]);
        Assert.True(G9N9NEtwPacketParser.TryParseEvent402(3, packet, out ushort connection, out ushort attribute, out byte[] report));
        Assert.Equal(0x002A, connection);
        Assert.Equal(0x0029, attribute);
        Assert.Equal(8, report.Length);
    }


    [Theory]
    [InlineData(new byte[] { 0x0A }, "Home")]
    [InlineData(new byte[] { 0x0A, 0x00 }, "Home")]
    [InlineData(new byte[] { 0xE2, 0x00 }, "Mute")]
    [InlineData(new byte[] { 0x02, 0xCD, 0x00 }, "PlayPause")]
    [InlineData(new byte[] { 0xE2, 0x00, 0x00 }, "Mute")]
    public void DecodesSupportedShortAndConsumerUsageReports(byte[] report, string expected)
    {
        Assert.True(G9N9NEtwPacketParser.TryDecodeReport(0x0029, report, out string key, out bool down));
        Assert.Equal(expected, key);
        Assert.True(down);
    }


    [Theory]
    [InlineData(new byte[] { 0x01, 0x0A, 0x00 }, "Home")]
    [InlineData(new byte[] { 0x02, 0x42, 0x00 }, "Up")]
    [InlineData(new byte[] { 0x02, 0x42, 0x00, 0x00 }, "Up")]
    [InlineData(new byte[] { 0x89, 0x01, 0x00 }, "InputSource")]
    public void DecodesReportIdAndAlternateUsageFormats(byte[] report, string expected)
    {
        Assert.True(G9N9NEtwPacketParser.TryDecodeReport(0x0029, report, out string key, out bool down));
        Assert.Equal(expected, key);
        Assert.True(down);
    }

    [Theory]
    [InlineData(new byte[] { 0x01, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x02, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x02, 0x00, 0x00, 0x00 })]
    public void RecognizesReportIdReleaseFormats(byte[] report)
    {
        Assert.True(G9N9NEtwPacketParser.TryDecodeReport(0x0029, report, out string key, out bool down));
        Assert.Empty(key);
        Assert.False(down);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xFF, 0x00 })]
    [InlineData(new byte[] { 0x03, 0xFF, 0x00 })]
    [InlineData(new byte[] { 0x0A, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00 })]
    public void RejectsUnknownNonZeroPayloadInsteadOfTreatingItAsRelease(byte[] report)
    {
        Assert.False(G9N9NEtwPacketParser.TryDecodeReport(0x0029, report, out string key, out bool down));
        Assert.Empty(key);
        Assert.False(down);
    }

    [Fact]
    public void RejectsUnknownAttributeEvenWhenPayloadLooksLikeAKey()
    {
        Assert.False(G9N9NEtwPacketParser.TryDecodeReport(0x0030, [0x0A], out _, out _));
    }

    private static byte[] BuildAclPacket(ushort attribute, byte[] att)
    {
        att[1] = (byte)(attribute & 0xFF);
        att[2] = (byte)(attribute >> 8);
        ushort l2capLength = (ushort)att.Length;
        byte[] packet = new byte[8 + att.Length];
        packet[0] = 0x2A;
        packet[1] = 0x20;
        packet[2] = (byte)((l2capLength + 4) & 0xFF);
        packet[3] = (byte)((l2capLength + 4) >> 8);
        packet[4] = (byte)(l2capLength & 0xFF);
        packet[5] = (byte)(l2capLength >> 8);
        packet[6] = 0x04;
        att.CopyTo(packet, 8);
        return packet;
    }
}
