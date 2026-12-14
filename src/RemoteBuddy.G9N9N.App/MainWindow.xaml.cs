using System.Windows;
using System.Windows.Threading;
using RemoteBuddy.G9N9N.App.Bluetooth;
using RemoteBuddy.G9N9N.App.Input;
using RemoteBuddy.G9N9N.Core.Audio;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.App;

public partial class MainWindow : Window
{
    private readonly G9N9NBleClient _ble = new();
    private readonly BthPortEtwMonitor _etw = new();
    private readonly AtvvVoiceSession _voice = new();
    private readonly DispatcherTimer _keepAliveTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly object _audioLock = new();
    private AtvvAudioStreamDecoder? _audioDecoder;
    private WavPcmWriter? _wavWriter;
    private string? _recordingPath;

    public MainWindow()
    {
        InitializeComponent();
        _ble.Log += (_, message) => UiLog(message);
        _etw.Log += (_, message) => UiLog(message);
        _etw.CandidateButton += (_, edge) =>
            UiLog($"按键候选：{edge.ButtonName} {(edge.IsDown ? "Down" : "Up")}，ACL=0x{edge.ConnectionHandle:X4}，Attribute=0x{edge.AttributeHandle:X4}。当前仅诊断，不执行系统动作。");
        _ble.ControlPacketReceived += OnControlPacketReceived;
        _ble.AudioPacketReceived += OnAudioPacketReceived;
        _voice.Diagnostic += (_, message) => UiLog(message);
        _voice.StateChanged += (_, state) => Dispatcher.Invoke(() =>
        {
            VoiceStatus.Text = $"语音：{state}";
            VoiceStopButton.IsEnabled = state == VoiceSessionState.Streaming;
            if (state == VoiceSessionState.Streaming) StartRecordingIfReady();
            if (state is VoiceSessionState.Idle or VoiceSessionState.Faulted) StopRecording();
        });
        _keepAliveTimer.Tick += async (_, _) => await SendKeepAliveAsync();

        AppendLog("程序启动。目标设备：G9N9N（VID 18D1 / PID 9450）。");
        AppendLog("BLE 扫描、ATVV GATT 连接与语音会话状态机已接入。");
        AppendLog("音频采用协商帧长重组和 IMA ADPCM 解码；输出 WAV，需实机验证音频帧布局。");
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
            DisconnectButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            AppendLog($"连接失败：{ex.Message}");
            ConnectionStatus.Text = "连接失败";
            await _ble.DisconnectAsync();
        }
        finally { SetBusy(false); }
    }

    private void EtwStartButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _etw.Start();
            EtwStartButton.IsEnabled = false;
            EtwStopButton.IsEnabled = true;
        }
        catch (Exception ex) { AppendLog($"按键监控启动失败：{ex.Message}"); }
    }

    private void EtwStopButton_Click(object sender, RoutedEventArgs e)
    {
        _etw.Stop();
        EtwStartButton.IsEnabled = true;
        EtwStopButton.IsEnabled = false;
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        _keepAliveTimer.Stop();
        StopRecording();
        await _ble.DisconnectAsync();
        ConnectionStatus.Text = "尚未连接";
        VoiceStartButton.IsEnabled = false;
        VoiceStopButton.IsEnabled = false;
    }

    private async void VoiceStartButton_Click(object sender, RoutedEventArgs e) =>
        await OpenVoiceSessionAsync();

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
            if (packet.Length > 0 && packet[0] == AtvvProtocol.CapabilitiesResponse)
            {
                var capabilities = AtvvProtocol.ParseCapabilities(packet);
                if (capabilities is not null)
                {
                    _audioDecoder = new AtvvAudioStreamDecoder(capabilities);
                    _audioDecoder.Diagnostic += (_, message) => UiLog(message);
                    _audioDecoder.PcmDecoded += OnPcmDecoded;
                    AppendLog($"音频参数：codec=0x{capabilities.SelectedCodec:X2}, rate={capabilities.SampleRate}Hz, frame={_audioDecoder.FrameSize} bytes。");
                    StartRecordingIfReady();
                }
            }

            if (packet.Length > 0 && packet[0] == AtvvProtocol.AudioSync &&
                AtvvProtocol.TryParseAudioSync(packet, out short predictor, out byte step, out ushort frameNumber))
            {
                _audioDecoder?.Synchronize(predictor, step, frameNumber);
                AppendLog($"AUDIO_SYNC：predictor={predictor}, step={step}, frame={frameNumber}。");
            }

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
        if (_voice.State != VoiceSessionState.Streaming)
            return;

        if (_audioDecoder is null)
        {
            UiLog("收到音频通知，但尚未收到有效能力协商；暂不解码。");
            return;
        }

        _audioDecoder.Append(packet);
    }

    private void OnPcmDecoded(object? sender, short[] samples)
    {
        lock (_audioLock)
        {
            if (_wavWriter is null) return;
            try { _wavWriter.WriteSamples(samples); }
            catch (Exception ex) { UiLog($"WAV 写入失败：{ex.Message}"); }
        }
    }

    private void StartRecordingIfReady()
    {
        if (_voice.State != VoiceSessionState.Streaming || _audioDecoder is null)
            return;

        lock (_audioLock)
        {
            if (_wavWriter is not null) return;
            try
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "RemoteBuddy.G9N9N", "Recordings");
                Directory.CreateDirectory(folder);
                _recordingPath = Path.Combine(folder, $"G9N9N-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
                _wavWriter = new WavPcmWriter(_recordingPath, (int)_audioDecoder.SampleRate);
                AppendLog($"开始保存解码音频：{_recordingPath}");
            }
            catch (Exception ex) { AppendLog($"无法创建 WAV 文件：{ex.Message}"); }
        }
    }

    private void StopRecording()
    {
        lock (_audioLock)
        {
            if (_wavWriter is null) return;
            try
            {
                _wavWriter.Dispose();
                AppendLog($"WAV 已完成：{_recordingPath}");
            }
            catch (Exception ex) { AppendLog($"结束 WAV 录制失败：{ex.Message}"); }
            finally
            {
                _wavWriter = null;
                _recordingPath = null;
            }
        }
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
        StopRecording();
        _etw.Dispose();
        await _ble.DisposeAsync();
        base.OnClosed(e);
    }
}