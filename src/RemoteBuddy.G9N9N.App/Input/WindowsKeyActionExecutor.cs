using System.Runtime.InteropServices;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.App.Input;

/// <summary>Sends ordinary Windows keyboard/media key input using user-mode SendInput.</summary>
public sealed class WindowsKeyActionExecutor
{
    private const uint InputKeyboard = 1;
    private const uint KeyUp = 0x0002;
    private const ushort VkUp = 0x26;
    private const ushort VkDown = 0x28;
    private const ushort VkLeft = 0x25;
    private const ushort VkRight = 0x27;
    private const ushort VkEnter = 0x0D;
    private const ushort VkVolumeUp = 0xAF;
    private const ushort VkVolumeDown = 0xAE;

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Message;
        public ushort ParameterLow, ParameterHigh;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

    public void Execute(string buttonName)
    {
        if (G9N9NDefaultMappings.Resolve(buttonName) is { } mapped)
        {
            SendChord(mapped.VirtualKeys);
            return;
        }

        ushort? key = buttonName switch
        {
            "Up" => VkUp,
            "Down" => VkDown,
            "Left" => VkLeft,
            "Right" => VkRight,
            "Select" => VkEnter,
            "VolumeUp" => VkVolumeUp,
            "VolumeDown" => VkVolumeDown,
            "Mute" => 0xAD,
            "PlayPause" => 0xB3,
            _ => null
        };

        if (key.HasValue) SendChord([key.Value]);
    }

    public void SendChord(IReadOnlyList<ushort> keys)
    {
        if (keys.Count == 0) return;
        var events = new List<Input>(keys.Count * 2);
        foreach (ushort key in keys)
            events.Add(CreateKey(key, 0));
        for (int i = keys.Count - 1; i >= 0; i--)
            events.Add(CreateKey(keys[i], KeyUp));

        Input[] inputArray = events.ToArray();
        uint sent = SendInput((uint)inputArray.Length, inputArray, Marshal.SizeOf<Input>());
        if (sent != inputArray.Length)
            throw new InvalidOperationException($"Windows SendInput inserted {sent}/{inputArray.Length} events (Win32={Marshal.GetLastWin32Error()}).");
    }

    private static Input CreateKey(ushort key, uint flags) =>
        new()
        {
            Type = InputKeyboard,
            Data = new InputUnion
            {
                Keyboard = new KeyboardInput { VirtualKey = key, Flags = flags }
            }
        };
}
