using System.Buffers.Binary;

namespace RemoteBuddy.G9N9N.Core.Protocols;

public sealed record G9N9NButtonEdge(string ButtonName, bool IsDown, ushort AttributeHandle, ushort ConnectionHandle);

/// <summary>Parses BthPort Event 402 ACL payloads for the G9N9N HID report shapes.</summary>
public static class G9N9NEtwPacketParser
{
    public const ushort PrimaryInputAttribute = 0x0029;
    public const ushort ShortReportAttribute = 0x0046;
    private const byte AclReceived = 3;
    private const byte AclSent = 4;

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
        if (report.IsEmpty) return false;

        byte index = 0;
        ushort usage = 0;

        if (report.Length == 8 && report[1..].IndexOfAnyExcept((byte)0) < 0)
        {
            index = report[0];
            if (index == 0) return true;
        }
        else if (report.Length == 1)
        {
            index = report[0];
            if (index == 0) return true;
        }
        else if (report.Length == 2)
        {
            if (report[0] == 0 && report[1] == 0) return true;
            if (report[0] >= 1 && report[0] <= G9N9NButtonMap.ByIndex.Count &&
                report[1] <= G9N9NButtonMap.ByIndex.Count)
                index = report[0];
            else
                usage = BinaryPrimitives.ReadUInt16LittleEndian(report);
        }
        else if (report.Length == 3)
        {
            if (report[0] is 0x01 or 0x02)
            {
                usage = BinaryPrimitives.ReadUInt16LittleEndian(report[1..]);
            }
            else if (report[2] == 0)
            {
                usage = BinaryPrimitives.ReadUInt16LittleEndian(report[..2]);
            }
        }

        if (index != 0 && G9N9NButtonMap.ByIndex.TryGetValue(index, out var byIndex))
        {
            buttonName = byIndex.Name;
            isDown = true;
            return true;
        }

        if (usage != 0)
        {
            var mapped = G9N9NButtonMap.ByIndex.Values.FirstOrDefault(x => x.ConsumerUsage == usage);
            if (mapped is not null)
            {
                buttonName = mapped.Name;
                isDown = true;
                return true;
            }
        }

        // A zero/empty report is a release edge for the one currently-held key.
        return report.Length is 1 or 2 or 3 or 8;
    }
}
