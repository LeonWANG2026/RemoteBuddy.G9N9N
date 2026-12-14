namespace RemoteBuddy.G9N9N.Core.Protocols;

public sealed record KeyChord(string DisplayName, IReadOnlyList<ushort> VirtualKeys);

/// <summary>Initial G9N9N single-press defaults, based on the documented Remote Buddy behavior.</summary>
public static class G9N9NDefaultMappings
{
    private const ushort VkBack = 0x08;
    private const ushort VkMediaPlayPause = 0xB3;
    private const ushort VkLWin = 0x5B;
    private const ushort VkTab = 0x09;
    private const ushort VkEscape = 0x1B;
    private const ushort VkControl = 0x11;
    private const ushort VkR = 0x52;
    private const ushort VkW = 0x57;

    public static IReadOnlyDictionary<string, KeyChord> SinglePress { get; } =
        new Dictionary<string, KeyChord>(StringComparer.OrdinalIgnoreCase)
        {
            ["Power"] = new("Backspace", [VkBack]),
            ["InputSource"] = new("Media Play/Pause", [VkMediaPlayPause]),
            ["Home"] = new("Win+Tab", [VkLWin, VkTab]),
            ["Back"] = new("Escape", [VkEscape]),
            ["YouTube"] = new("Ctrl+R", [VkControl, VkR]),
            ["Netflix"] = new("Ctrl+W", [VkControl, VkW])
        };

    public static IReadOnlySet<string> RepeatOnHold { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Up", "Down", "Left", "Right", "Select", "VolumeUp", "VolumeDown", "Power"
        };

    public static KeyChord? Resolve(string buttonName) =>
        SinglePress.TryGetValue(buttonName, out var chord) ? chord : null;
}
