using System.Buffers.Binary;

namespace RemoteBuddy.G9N9N.Core.Protocols;

public static class AtvvProtocol
{
    public static readonly Guid ServiceUuid = new("AB5E0001-5A21-4F05-BC7D-AF01F617B664");
    public static readonly Guid TransmitUuid = new("AB5E0002-5A21-4F05-BC7D-AF01F617B664");
    public static readonly Guid AudioUuid = new("AB5E0003-5A21-4F05-BC7D-AF01F617B664");
    public static readonly Guid ControlUuid = new("AB5E0004-5A21-4F05-BC7D-AF01F617B664");

    public const byte AudioStop = 0x00;
    public const byte AudioStart = 0x04;
    public const byte StartSearch = 0x08;
    public const byte GetCapabilities = 0x0A;
    public const byte CapabilitiesResponse = 0x0B;
    public const byte MicrophoneOpen = 0x0C;
    public const byte MicrophoneClose = 0x0D;
    public const byte MicrophoneExtend = 0x0E;
    public const byte AudioSync = 0x0A;

    public const byte InteractionOnRequest = 0x00;
    public const byte InteractionPushToTalk = 0x01;
    public const byte InteractionHoldToTalk = 0x03;
    public const int CaptureModeOpenFallbackDelayMs = 1000;
    public const int HostOpenAnswerWindowMs = 1500;
    public const int NoAudioWatchdogMs = 4000;
    public const int MicOpenResponseTimeoutMs = 4000;

    public static byte[] BuildGetCapabilities() => [GetCapabilities, 0x01, 0x00, 0x00, 0x03, 0x03];
    public static byte[] BuildMicrophoneOpen(byte mode = 0x00, byte codec = 0x02, ushort version = 0x0100) =>
        version >= 0x0100 ? [MicrophoneOpen, mode] : [MicrophoneOpen, 0x00, codec];

    public static byte[] BuildMicrophoneClose(byte sessionId, ushort version = 0x0100) =>
        version >= 0x0100 ? [MicrophoneClose, sessionId] : [MicrophoneClose];
    public static byte[] BuildMicrophoneExtend(byte sessionId) => [MicrophoneExtend, sessionId];

    public static AtvvCapabilities? ParseCapabilities(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 7 || packet[0] != CapabilitiesResponse)
            return null;

        ushort version = BinaryPrimitives.ReadUInt16BigEndian(packet[1..3]);
        byte codecs = packet[3];
        byte interaction = packet[4];

        // Some older firmware revisions use a legacy field layout.
        if (version < 0x0100)
        {
            if (packet.Length < 9) return null;
            codecs = packet[4];
            interaction = 0;
        }
        else if (codecs == 0 && packet.Length >= 9 && (packet[4] & 0x03) != 0)
        {
            codecs = packet[4];
            interaction = 0x03;
        }

        int rawFrameSize = BinaryPrimitives.ReadUInt16BigEndian(packet[5..7]);
        int? frameSize = rawFrameSize is > 0 and <= 512 ? rawFrameSize : null;
        byte codec = (codecs & 0x02) != 0 ? (byte)0x02 : (byte)0x01;
        double sampleRate = codec == 0x02 ? 16_000 : 8_000;

        return new AtvvCapabilities(version, codecs, interaction, frameSize, codec, sampleRate);
    }

    public static bool TryParseAudioStart(
        ReadOnlySpan<byte> packet,
        out byte interaction,
        out byte codec,
        out byte sessionId)
    {
        interaction = 0;
        codec = 0;
        sessionId = 0;

        if (packet.IsEmpty || packet[0] != AudioStart)
            return false;

        // ATVV 0.4 may send only the opcode.
        if (packet.Length == 1)
        {
            codec = 0x02;
            return true;
        }

        if (packet.Length < 3)
            return false;

        interaction = packet[1];
        codec = packet[2];
        if (packet.Length >= 4)
            sessionId = packet[3];

        return true;
    }

    public static bool AcceptsCapabilities(AtvvCapabilities? capabilities) =>
        capabilities is not null &&
        capabilities.FrameSize is >= 1 and <= 512 &&
        (capabilities.Version < 0x0100 ||
         capabilities.SelectedCodec == 0x02 && (capabilities.Codecs & 0x02) != 0 ||
         capabilities.SelectedCodec == 0x01 && (capabilities.Codecs & 0x01) != 0);

    public static bool IsSupportedAudioStartCodec(byte codec, AtvvCapabilities? capabilities) =>
        codec is 0x01 or 0x02 &&
        (capabilities is null || capabilities.SelectedCodec == codec);

    public static bool TryParseAudioSync(
        ReadOnlySpan<byte> packet,
        out short predictor,
        out byte stepIndex,
        out ushort frameNumber)
    {
        predictor = 0;
        stepIndex = 0;
        frameNumber = 0;

        if (packet.Length < 7 || packet[0] != AudioSync)
            return false;

        frameNumber = BinaryPrimitives.ReadUInt16BigEndian(packet[2..4]);
        predictor = BinaryPrimitives.ReadInt16BigEndian(packet[4..6]);
        stepIndex = packet[6];
        return stepIndex <= 88;
    }
}

public sealed record AtvvCapabilities(
    ushort Version,
    byte Codecs,
    byte Interaction,
    int? ReportedFrameSize,
    byte SelectedCodec,
    double SampleRate)
{
    public int FrameSize => ReportedFrameSize ?? 120;
}
