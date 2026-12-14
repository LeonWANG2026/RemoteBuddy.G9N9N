namespace RemoteBuddy.G9N9N.Core.Protocols;

public sealed record G9N9NButton(byte Index, string Name, ushort ConsumerUsage);

/// <summary>Documented G9N9N button identifiers; actual report decoding is handled separately.</summary>
public static class G9N9NButtonMap
{
    public static IReadOnlyDictionary<byte, G9N9NButton> ByIndex { get; } =
        new Dictionary<byte, G9N9NButton>
        {
            [0x01] = new(0x01, "Power", 0x019E),
            [0x02] = new(0x02, "PlayPause", 0x00CD),
            [0x03] = new(0x03, "Up", 0x0042),
            [0x04] = new(0x04, "Down", 0x0043),
            [0x05] = new(0x05, "Left", 0x0044),
            [0x06] = new(0x06, "Right", 0x0045),
            [0x07] = new(0x07, "Select", 0x0041),
            [0x08] = new(0x08, "Mute", 0x00E2),
            [0x09] = new(0x09, "Menu", 0x0221),
            [0x0A] = new(0x0A, "Home", 0x0223),
            [0x0B] = new(0x0B, "Back", 0x0224),
            [0x0C] = new(0x0C, "VolumeUp", 0x00E9),
            [0x0D] = new(0x0D, "VolumeDown", 0x00EA),
            [0x0E] = new(0x0E, "YouTube", 0x0077),
            [0x0F] = new(0x0F, "Netflix", 0x0078),
            [0x10] = new(0x10, "Custom", 0x0079),
            [0x11] = new(0x11, "InputSource", 0x0089)
        };
}
