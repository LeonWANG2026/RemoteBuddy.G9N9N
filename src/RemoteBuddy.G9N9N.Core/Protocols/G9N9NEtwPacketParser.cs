using System.Buffers.Binary;

namespace RemoteBuddy.G9N9N.Core.Protocols;

public sealed record G9N9NButtonEdge(string ButtonName, bool IsDown, ushort AttributeHandle, ushort ConnectionHandle);

/// <summary>Parses BthPort Event 402 ACL payloads for documented G9N9N HID report shapes.</summary>
public static class G9N9NEtwPacketParser
{
    public const ushort PrimaryInputAttribute = 0x0029;
    public const ushort ShortReportAttribute = 0x0046;
    private const byte AclReceived = 3;

    public static bool TryReadAclAttPacket(
        ReadOnlySpan<byte> packet,
        out ushort connectionHandle,
        out byte[] att)
    {
        connectionHandle = 0;
        att = [];
        if (packet.Length < 8) return false;

        ushort header = BinaryPrimitives.ReadUInt16LittleEndian(packet);
        connectionHandle = (ushort)(header & 0x0FFF);
        if (connectionHandle > 0x0EFF || (header & 0xD000) != 0) return false;

        int aclLength = BinaryPrimitives.ReadUInt16LittleEndian(packet[2..]);
        int l2capLength = BinaryPrimitives.ReadUInt16LittleEndian(packet[4..]);
        if (aclLength != l2capLength + 4 || packet.Length < 8 + l2capLength) return false;
        if (BinaryPrimitives.ReadUInt16LittleEndian(packet[6..]) != 0x0004) return false;

        att = packet.Slice(8, l2capLength).ToArray();
        return true;
    }

    public static byte[] ToAttWireUuid(Guid value)
    {
        byte[] bytes = Convert.FromHexString(value.ToString("N"));
        Array.Reverse(bytes);
        return bytes;
    }

    public static bool TryParseEvent402(
        byte packetKind,
        ReadOnlySpan<byte> packet,
        out ushort connectionHandle,
        out ushort attributeHandle,
        out byte[] report)
    {
        connectionHandle = 0;
        attributeHandle = 0;
        report = [];

        if (packetKind != AclReceived ||
            !TryReadAclAttPacket(packet, out connectionHandle, out byte[] attBytes))
            return false;

        ReadOnlySpan<byte> att = attBytes;
        if (att.Length < 3 || att[0] is not (0x1B or 0x1D))
            return false;

        attributeHandle = BinaryPrimitives.ReadUInt16LittleEndian(att[1..3]);
        if (attributeHandle is not (PrimaryInputAttribute or ShortReportAttribute))
            return false;

        report = att[3..].ToArray();
        return true;
    }

    public static bool TryDecodeReport(
        ushort attributeHandle,
        ReadOnlySpan<byte> report,
        out string buttonName,
        out bool isDown)
    {
        buttonName = string.Empty;
        isDown = false;
        if (attributeHandle is not (PrimaryInputAttribute or ShortReportAttribute) || report.IsEmpty)
            return false;

        // Eight-byte indexed report: [index, 0, 0, 0, 0, 0, 0, 0].
        if (report.Length == 8 && report[1..].IndexOfAnyExcept((byte)0) < 0)
        {
            if (report[0] == 0) return true;
            return TryMapIndex(report[0], out buttonName, out isDown);
        }

        // One-byte indexed report.
        if (report.Length == 1)
        {
            if (report[0] == 0) return true;
            return TryMapIndex(report[0], out buttonName, out isDown);
        }

        // Two-byte indexed report [index1, index2], or a little-endian Consumer Usage.
        if (report.Length == 2)
        {
            if (report[0] == 0 && report[1] == 0) return true;

            if (report[0] <= 0x11 && report[1] <= 0x11)
            {
                byte index = report[0] != 0 ? report[0] : report[1];
                return TryMapIndex(index, out buttonName, out isDown);
            }

            ushort usage = BinaryPrimitives.ReadUInt16LittleEndian(report);
            return TryMapUsage(usage, out buttonName, out isDown);
        }

        // Three-byte report-ID forms:
        // Report ID 1 carries indexed slots; Report ID 2 carries a Consumer Usage.
        if (report.Length == 3)
        {
            if (report[0] == 0x01)
            {
                if (report[1] == 0 && report[2] == 0) return true;
                byte index = report[1] != 0 ? report[1] : report[2];
                return TryMapIndex(index, out buttonName, out isDown);
            }

            if (report[0] == 0x02)
            {
                ushort usage = BinaryPrimitives.ReadUInt16LittleEndian(report[1..]);
                if (usage == 0) return true;
                return TryMapUsage(usage, out buttonName, out isDown);
            }

            // Consumer Usage without a report ID, padded with a trailing zero.
            if (report[2] == 0)
            {
                ushort usage = BinaryPrimitives.ReadUInt16LittleEndian(report[..2]);
                if (usage == 0) return true;
                return TryMapUsage(usage, out buttonName, out isDown);
            }

            return false;
        }

        // Some Windows/HID paths preserve Report ID 2 as a four-byte padded value.
        if (report.Length == 4 && report[0] == 0x02 && report[3] == 0)
        {
            ushort usage = BinaryPrimitives.ReadUInt16LittleEndian(report[1..3]);
            if (usage == 0) return true;
            return TryMapUsage(usage, out buttonName, out isDown);
        }

        // Unknown non-zero payloads are not release reports. Treating them as releases
        // would synthesize false key-up edges and could interrupt a held key action.
        return false;
    }

    private static bool TryMapIndex(byte index, out string buttonName, out bool isDown)
    {
        if (G9N9NButtonMap.ByIndex.TryGetValue(index, out G9N9NButton? button))
        {
            buttonName = button.Name;
            isDown = true;
            return true;
        }

        buttonName = string.Empty;
        isDown = false;
        return false;
    }

    private static bool TryMapUsage(ushort usage, out string buttonName, out bool isDown)
    {
        // Input Source is reported as either 0x0089 or 0x0189 by documented batches.
        if (usage == 0x0189)
        {
            buttonName = "InputSource";
            isDown = true;
            return true;
        }

        G9N9NButton? button = G9N9NButtonMap.ByIndex.Values
            .FirstOrDefault(candidate => candidate.ConsumerUsage == usage);
        if (button is not null)
        {
            buttonName = button.Name;
            isDown = true;
            return true;
        }

        buttonName = string.Empty;
        isDown = false;
        return false;
    }
}
