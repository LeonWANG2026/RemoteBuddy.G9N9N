using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.App.Input;

/// <summary>
/// Real-time BthPort Event 402 monitor. Candidate reports are exposed for diagnostics;
/// mapping is intentionally not promoted to trusted key input until the connected
/// device's HID attribute binding has been verified on the target Windows build.
/// </summary>
public sealed class BthPortEtwMonitor : IDisposable
{
    public static readonly Guid ProviderGuid = new("8A1F9517-3A8C-4A9E-A018-4F17A200F277");
    private const ulong HciRawKeyword = 0x8000000000000000UL;
    private readonly object _gate = new();
    private TraceEventSession? _session;
    private string? _sessionName;
    private readonly Dictionary<ushort, string> _heldButtons = [];

    public event EventHandler<string>? Log;
    public event EventHandler<G9N9NButtonEdge>? CandidateButton;

    public bool IsRunning
    {
        get { lock (_gate) return _session is not null; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_session is not null) return;
            if (!TraceEventSession.IsElevated())
                throw new InvalidOperationException("BthPort ETW 实时会话需要管理员权限。请关闭程序后选择“以管理员身份运行”。");

            _sessionName = $"RemoteBuddy_G9N9N_BthPort_{Environment.ProcessId}";
            try
            {
                var session = new TraceEventSession(_sessionName) { StopOnDispose = true };
                session.Source.Dynamic.All += OnEvent;
                session.EnableProvider(ProviderGuid, TraceEventLevel.Informational, HciRawKeyword);
                _session = session;
                _ = Task.Run(() =>
                {
                    try { session.Source.Process(); }
                    catch (Exception ex) { LogMessage($"ETW 事件处理已停止：{ex.Message}"); }
                });
                LogMessage($"BthPort ETW 已启动，Session={_sessionName}。");
            }
            catch (Exception ex)
            {
                _session?.Dispose();
                _session = null;
                throw new InvalidOperationException(
                    $"无法启动 BthPort ETW。Windows 可能要求以管理员身份运行，或已有同名 ETW 会话。原始错误：{ex.Message}", ex);
            }
        }
    }

    private void OnEvent(TraceEvent data)
    {
        if (data.ID != 402 || data.ProviderGuid != ProviderGuid)
            return;

        try
        {
            object? kindValue = data.PayloadByName("BIP_Type");
            object? packetValue = data.PayloadByName("BIP_Data");
            if (kindValue is null || packetValue is not byte[] packet)
                return;

            byte kind = Convert.ToByte(kindValue);
            if (!G9N9NEtwPacketParser.TryParseEvent402(
                    kind, packet, out ushort connection, out ushort attribute, out byte[] report))
                return;

            if (!G9N9NEtwPacketParser.TryDecodeReport(attribute, report, out string button, out bool isDown))
                return;

            lock (_gate)
            {
                if (isDown)
                {
                    if (_heldButtons.TryGetValue(connection, out string? previous) && previous != button)
                        CandidateButton?.Invoke(this, new G9N9NButtonEdge(previous, false, attribute, connection));
                    _heldButtons[connection] = button;
                }
                else if (_heldButtons.Remove(connection, out string? released))
                {
                    button = released;
                }
            }

            LogMessage($"ETW candidate: ACL=0x{connection:X4}, attr=0x{attribute:X4}, report={Convert.ToHexString(report)}, key={(button.Length == 0 ? "(release)" : button)}, down={isDown}");
            if (button.Length > 0)
                CandidateButton?.Invoke(this, new G9N9NButtonEdge(button, isDown, attribute, connection));
        }
        catch (Exception ex)
        {
            LogMessage($"忽略无法解析的 BthPort Event 402：{ex.Message}");
        }
    }

    private void LogMessage(string message) => Log?.Invoke(this, message);

    public void Stop()
    {
        TraceEventSession? session;
        lock (_gate)
        {
            session = _session;
            _session = null;
            _sessionName = null;
            _heldButtons.Clear();
        }
        if (session is null) return;
        try { session.Dispose(); }
        catch (Exception ex) { LogMessage($"停止 ETW 会话时出现异常：{ex.Message}"); }
        LogMessage("BthPort ETW 已停止。");
    }

    public void Dispose() => Stop();
}
