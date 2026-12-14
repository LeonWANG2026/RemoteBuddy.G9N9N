using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Win32;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.App.Input;

/// <summary>
/// Captures BthPort Event 402 and binds inbound HID reports to the selected BLE
/// peripheral using a one-time, randomly generated GATT service-UUID probe.
/// </summary>
public sealed class BthPortEtwMonitor : IDisposable
{
    public static readonly Guid ProviderGuid = new("8A1F9517-3A8C-4A9E-A018-4F17A200F277");
    private const ulong HciRawKeyword = 0x8000000000000000UL;
    private const byte HciEvent = 2;
    private const byte AclReceived = 3;
    private const byte AclSent = 4;
    private readonly object _gate = new();
    private TraceEventSession? _session;
    private string? _sessionName;
    private readonly Dictionary<ushort, string> _heldButtons = [];
    private ulong _targetAddress;
    private Guid _marker;
    private ushort? _boundConnection;

    public event EventHandler<string>? Log;
    public event EventHandler<G9N9NButtonEdge>? CandidateButton;
    public event EventHandler? SourceBound;
    public event EventHandler? SourceLost;

    public bool IsRunning { get { lock (_gate) return _session is not null; } }
    public bool IsBound { get { lock (_gate) return _boundConnection.HasValue; } }

    public void Start(ulong targetAddress, Guid marker)
    {
        if (targetAddress == 0) throw new ArgumentOutOfRangeException(nameof(targetAddress));
        if (marker == Guid.Empty) throw new ArgumentException("A unique marker UUID is required.", nameof(marker));

        lock (_gate)
        {
            if (_session is not null) return;
            if (TraceEventSession.IsElevated() != true)
                throw new InvalidOperationException("BthPort ETW 实时会话需要管理员权限。请关闭程序后选择“以管理员身份运行”。");

            _targetAddress = targetAddress;
            _marker = marker;
            _boundConnection = null;
            _heldButtons.Clear();
            _sessionName = $"RemoteBuddy_G9N9N_BthPort_{Environment.ProcessId}";

            TraceEventSession? created = null;
            try
            {
                var session = new TraceEventSession(_sessionName) { StopOnDispose = true };
                created = session;
                session.Source.Dynamic.All += OnEvent;
                session.EnableProvider(ProviderGuid, TraceEventLevel.Verbose, HciRawKeyword);
                _session = session;
                _ = Task.Run(() =>
                {
                    try { session.Source.Process(); }
                    catch (Exception ex) { LogMessage($"ETW 事件处理已停止：{ex.Message}"); }
                });

                if (!IsRawLoggingConfigured())
                    LogMessage("警告：BthPort 原始数据日志参数未启用，Event 402 可能被截断/脱敏。程序不会自动修改系统注册表；请先阅读 scripts/Enable-BthPortEtwRawLogging.ps1。");

                LogMessage($"BthPort ETW 已启动，目标设备地址={targetAddress:X12}，等待一次性 GATT 标记探测。");
            }
            catch (Exception ex)
            {
                created?.Dispose();
                _session = null;
                throw new InvalidOperationException(
                    $"无法启动 BthPort ETW。请检查管理员权限、会话冲突和 Windows Bluetooth ETW 状态。原始错误：{ex.Message}", ex);
            }
        }
    }

    private void OnEvent(TraceEvent data)
    {
        if ((int)data.ID != 402 || data.ProviderGuid != ProviderGuid)
            return;

        try
        {
            object? kindValue = data.PayloadByName("BIP_Type");
            object? packetValue = data.PayloadByName("BIP_Data");
            object? lengthValue = data.PayloadByName("BIP_DataLen");
            if (kindValue is null || packetValue is not byte[] packet)
                return;
            if (lengthValue is not null && Convert.ToUInt32(lengthValue) != packet.Length)
            {
                LogMessage("BthPort Event 402 数据长度不一致，已丢弃该事件。");
                return;
            }

            byte kind = Convert.ToByte(kindValue);
            if (kind == HciEvent)
            {
                HandleHciEvent(packet);
                return;
            }

            if (kind == AclSent)
            {
                HandleOutboundProbe(packet);
                return;
            }

            if (kind != AclReceived ||
                !G9N9NEtwPacketParser.TryParseEvent402(
                    kind, packet, out ushort connection, out ushort attribute, out byte[] report))
                return;

            lock (_gate)
            {
                if (_boundConnection != connection)
                    return;
            }

            if (!G9N9NEtwPacketParser.TryDecodeReport(attribute, report, out string button, out bool isDown))
                return;

            G9N9NButtonEdge? released = null;
            G9N9NButtonEdge? current = null;
            lock (_gate)
            {
                if (_boundConnection != connection)
                    return;

                if (isDown)
                {
                    if (_heldButtons.TryGetValue(connection, out string? previous))
                    {
                        if (string.Equals(previous, button, StringComparison.Ordinal))
                            return; // Ignore repeated ETW reports; the UI owns long-hold repeat timing.
                        released = new G9N9NButtonEdge(previous, false, attribute, connection);
                    }
                    _heldButtons[connection] = button;
                    current = new G9N9NButtonEdge(button, true, attribute, connection);
                }
                else if (_heldButtons.Remove(connection, out string? releasedButton))
                {
                    current = new G9N9NButtonEdge(releasedButton, false, attribute, connection);
                }
            }

            if (released is not null) CandidateButton?.Invoke(this, released);
            if (current is not null)
            {
                LogMessage($"G9N9N 按键：{current.ButtonName} {(current.IsDown ? "Down" : "Up")}，ACL=0x{connection:X4}，Attribute=0x{attribute:X4}。");
                CandidateButton?.Invoke(this, current);
            }
        }
        catch (Exception ex)
        {
            LogMessage($"忽略无法解析的 BthPort Event 402：{ex.Message}");
        }
    }

    private void HandleOutboundProbe(ReadOnlySpan<byte> packet)
    {
        if (!G9N9NEtwPacketParser.TryReadAclAttPacket(packet, out ushort connection, out byte[] att))
            return;

        if (att.Length != 23 || att[0] != 0x06 ||
            att[1] != 0x01 || att[2] != 0x00 ||
            att[3] != 0xFF || att[4] != 0xFF ||
            att[5] != 0x00 || att[6] != 0x28)
            return;

        byte[] expected = G9N9NEtwPacketParser.ToAttWireUuid(_marker);
        if (!att.AsSpan(7, 16).SequenceEqual(expected))
            return;

        bool newlyBound;
        lock (_gate)
        {
            newlyBound = _boundConnection != connection;
            _boundConnection = connection;
            _heldButtons.Clear();
        }

        if (newlyBound)
        {
            LogMessage($"G9N9N ETW 已绑定到目标 BLE 设备 {_targetAddress:X12}（ACL=0x{connection:X4}）。");
            SourceBound?.Invoke(this, EventArgs.Empty);
        }
    }

    private void HandleHciEvent(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 6 || packet[0] != 0x05 || packet[1] != 0x04 || packet[2] != 0x00)
            return;

        ushort handle = (ushort)(BitConverter.ToUInt16(packet[3..5]) & 0x0FFF);
        bool lost = false;
        lock (_gate)
        {
            if (_boundConnection == handle)
            {
                _boundConnection = null;
                _heldButtons.Clear();
                lost = true;
            }
        }

        if (lost)
        {
            LogMessage($"G9N9N 蓝牙 ACL 连接 0x{handle:X4} 已断开，按键绑定清除。");
            SourceLost?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool IsRawLoggingConfigured()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\BthPort\Parameters", false);
            return key?.GetValue("EtwLogSensitiveData") is int sensitive && sensitive == 1 &&
                   key.GetValue("MaxEtwBytes") is int maxBytes && maxBytes >= 1024 &&
                   key.GetValue("EtwDropLargeEvents") is int dropLarge && dropLarge == 0;
        }
        catch { return false; }
    }

    private void LogMessage(string message) => Log?.Invoke(this, message);

    public void Stop()
    {
        TraceEventSession? session;
        bool wasBound;
        lock (_gate)
        {
            session = _session;
            _session = null;
            _sessionName = null;
            wasBound = _boundConnection.HasValue;
            _boundConnection = null;
            _heldButtons.Clear();
        }
        if (session is not null)
        {
            try { session.Dispose(); }
            catch (Exception ex) { LogMessage($"停止 ETW 会话时出现异常：{ex.Message}"); }
        }
        if (wasBound) SourceLost?.Invoke(this, EventArgs.Empty);
        if (session is not null) LogMessage("BthPort ETW 已停止。");
    }

    public void Dispose() => Stop();
}
