using System.Windows;
using System.Windows.Threading;
using RemoteBuddy.G9N9N.App.Bluetooth;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.App;

public partial class MainWindow : Window
{
    private readonly G9N9NBleClient _ble = new();
    private readonly AtvvVoiceSession _voice = new();
    private readonly DispatcherTimer _keepAliveTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    public MainWindow()
    {
        InitializeComponent();
        _ble.Log += (_, message) => UiLog(message);
        _ble.ControlPacketReceived += OnControlPacketReceived;
        _ble.AudioPacketReceived += OnAudioPacketReceived;
        _voice.Diagnostic += (_, message) => UiLog(message);
        _voice.StateChanged += (_, state) => Dispatcher.Invoke(() =>
        {
            VoiceStatus.Text = $"语音：{state}";
            VoiceStopButton.IsEnabled = state == VoiceSessionState.Streaming;
        });
        _keepAliveTimer.Tick += async (_, _) => await SendKeepAliveAsync();

        AppendLog("程序启动。目标设备：G9N9N（VID 18D1 / PID 9450）。");
        AppendLog("BLE 扫描、ATVV GATT 连接与语音会话状态机已接入。");
        AppendLog("音频帧格式仍需实机抓包验证；当前只记录原始通知，不输出伪造音频。");
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SetBusy(true);
            DeviceList.ItemsSource = null;
            var devices = await _ble.ScanAsync();
            DeviceList.ItemsSource = devices;
            if (devices.Count > 0) DeviceList.SelectedIndex = 0;
            AppendLog($"扫描结果：{devices.Count} 个匹配设备。");
            if (devices.Count == 0)
                AppendLog("未发现匹配设备。请先在 Windows 设置中配对遥控器，再重新扫描。");
        }
        catch (Exception ex) { AppendLog($"扫描失败：{ex.Message}"); }
        finally { SetBusy(false); }
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not RemoteDevice remote)
        {
            AppendLog("请先扫描并选择设备。");
            return;
        }

        try
        {
            SetBusy(true);
            await _ble.ConnectAsync(remote);
            ConnectionStatus.Text = $"已连接：{remote.Name}";
            VoiceStartButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            AppendLog($"连接失败：{ex.Message}");
            ConnectionStatus.Text = "连接失败";
            await _ble.DisconnectAsync();
        }
        finally { SetBusy(false); }
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        _keepAliveTimer.Stop();
        await _ble.DisconnectAsync();
        ConnectionStatus.Text = "尚未连接";
        VoiceStartButton.IsEnabled = false;
        VoiceStopButton.IsEnabled = false;
    }

    private async void VoiceStartButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenVoiceSessionAsync();
    }

    private async Task OpenVoiceSessionAsync()
    {
        if (!_ble.IsConnected)
        {
            AppendLog("请先连接 G9N9N。");
            return;
        }
        try
        {
            _voice.MarkOpenRequested();
            await _ble.WriteAsync(_voice.BuildOpenCommand());
            AppendLog("MIC_OPEN 已发送，等待 AudioStart 确认。");
        }
        catch (Exception ex)
        {
            _voice.MarkTransportFailure(ex.Message);
            AppendLog($"启动语音失败：{ex.Message}");
        }
    }

    private async void VoiceStopButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _keepAliveTimer.Stop();
            byte[] close = _voice.BuildCloseCommand();
            await _ble.WriteAsync(close);
            AppendLog("MIC_CLOSE 已发送。等待设备停止通知。");
        }
        catch (Exception ex) { AppendLog($"结束语音失败：{ex.Message}"); }
    }

    private async void OnControlPacketReceived(object? sender, byte[] packet)
    {
        await Dispatcher.InvokeAsync(async () =>
        {
            _voice.HandleControl(packet);
            if (packet.Length > 0 && packet[0] == AtvvProtocol.StartSearch)
                await OpenVoiceSessionAsync();

            if (_voice.State == VoiceSessionState.Streaming)
                _keepAliveTimer.Start();
            else
                _keepAliveTimer.Stop();
        }).Task.Unwrap();
    }

    private void OnAudioPacketReceived(object? sender, byte[] packet)
    {
        _voice.HandleAudio(packet);
        UiLog($"Audio RX：{packet.Length} bytes（{Convert.ToHexString(packet.AsSpan(0, Math.Min(packet.Length, 24)))}{(packet.Length > 24 ? "…" : "")}）");
    }

    private async Task SendKeepAliveAsync()
    {
        try
        {
            if (_voice.State == VoiceSessionState.Streaming)
                await _ble.WriteAsync(_voice.BuildKeepAliveCommand());
        }
        catch (Exception ex)
        {
            _keepAliveTimer.Stop();
            _voice.MarkTransportFailure($"MIC_EXTEND 失败：{ex.Message}");
        }
    }

    private void SetBusy(bool busy)
    {
        ScanButton.IsEnabled = !busy;
        ConnectButton.IsEnabled = !busy;
        DisconnectButton.IsEnabled = !busy && _ble.IsConnected;
        VoiceStartButton.IsEnabled = !busy && _ble.IsConnected;
    }

    private void UiLog(string message) => Dispatcher.BeginInvoke(() => AppendLog(message));

    private void AppendLog(string message)
    {
        LogOutput.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
        LogOutput.ScrollToEnd();
    }

    protected override async void OnClosed(EventArgs e)
    {
        _keepAliveTimer.Stop();
        await _ble.DisposeAsync();
        base.OnClosed(e);
    }
}