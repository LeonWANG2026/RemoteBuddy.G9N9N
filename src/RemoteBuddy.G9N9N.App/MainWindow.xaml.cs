using System.IO;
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
    private readonly DispatcherTimer _micOpenFallbackTimer = new() { Interval = TimeSpan.FromMilliseconds(AtvvProtocol.CaptureModeOpenFallbackDelayMs) };
    private readonly DispatcherTimer _noAudioTimer = new() { Interval = TimeSpan.FromMilliseconds(AtvvProtocol.NoAudioWatchdogMs) };
    private DateTimeOffset? _hostOpenAt;
    private bool _captureFallbackSent;
    private int _keepAliveWritePending;
    private int _keepAliveConsecutiveFailures;
    private DateTimeOffset? _voiceKeyDownAt;
    private bool _handsFreeMode;
    private readonly object _audioLock = new();
    private readonly WindowsKeyActionExecutor _keyExecutor = new();
    private readonly DispatcherTimer _repeatTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private string? _repeatButton;
    private AtvvAudioStreamDecoder? _audioDecoder;
    private WavPcmWriter? _wavWriter;
    private string? _recordingPath;

    public MainWindow()
    {
        InitializeComponent();
        _ble.Log += (_, message) => UiLog(message);
        _etw.Log += (_, message) => UiLog(message);
        _etw.SourceBound += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            EnableKeyActionsCheck.IsEnabled = true;
            AppendLog("G9N9N ETW 连接绑定成功。确认按键报告正确后，再手动启用按键映射。");
        });
        _etw.SourceLost += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            EnableKeyActionsCheck.IsChecked = false;
            EnableKeyActionsCheck.IsEnabled = false;
            _repeatTimer.Stop();
            _repeatButton = null;
            _etw.Stop();
            EtwStartButton.IsEnabled = true;
            EtwStopButton.IsEnabled = false;
            AppendLog("G9N9N ETW 连接绑定已丢失，按键映射自动关闭。重新连接后请重新启动监控。");
        });
        _etw.CandidateButton += (_, edge) =>
            Dispatcher.BeginInvoke(() => ProcessButtonCandidate(edge));
        _repeatTimer.Tick += (_, _) =>
        {
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(85);
            string? repeatButton = _repeatButton;
            if (repeatButton is not null && EnableKeyActionsCheck.IsChecked == true)
            {
                try { _keyExecutor.Execute(repeatButton); }
                catch (Exception ex) { AppendLog($"按键动作失败：{ex.Message}"); _repeatTimer.Stop(); }
            }
        };
        _ble.ControlPacketReceived += OnControlPacketReceived;
        _ble.AudioPacketReceived += OnAudioPacketReceived;
        _voice.Diagnostic += (_, message) => UiLog(message);
        _voice.StateChanged += (_, state) => Dispatcher.Invoke(() =>
        {
            VoiceStatus.Text = $"语音：{state}";
            VoiceStopButton.IsEnabled = state == VoiceSessionState.Streaming;
            if (state == VoiceSessionState.Streaming)
            {
                _micOpenFallbackTimer.Stop();
                _noAudioTimer.Stop();
                _noAudioTimer.Start();
                if (_voice.Interaction == AtvvProtocol.InteractionHoldToTalk)
                {
                    _handsFreeMode = true;
                    AppendLog("设备报告 HoldToTalk 交互模式，进入免提会话状态。");
                }
                StartRecordingIfReady();
            }
            if (state is VoiceSessionState.Idle or VoiceSessionState.Faulted)
            {
                _micOpenFallbackTimer.Stop();
                _noAudioTimer.Stop();
                _audioDecoder?.Reset();
                StopRecording();
            }
        });
        _keepAliveTimer.Tick += async (_, _) => await SendKeepAliveAsync();
        _noAudioTimer.Tick += (_, _) =>
        {
            _noAudioTimer.Stop();
            if (_voice.State == VoiceSessionState.Streaming)
            {
                _keepAliveTimer.Stop();
                _voice.MarkTransportFailure($"连续 {AtvvProtocol.NoAudioWatchdogMs} ms 未收到音频通知。");
            }
        };
        _micOpenFallbackTimer.Tick += async (_, _) =>
        {
            _micOpenFallbackTimer.Stop();
            if (_voice.State != VoiceSessionState.Opening) return;

            if (!_captureFallbackSent && (_voice.Capabilities?.Version ?? 0x0100) >= 0x0100)
            {
                try
                {
                    _captureFallbackSent = true;
                    AppendLog("Playback 模式未收到 AudioStart，尝试 G9N9N Capture 模式 MIC_OPEN。");
                    await _ble.WriteAsync(_voice.BuildOpenCommand(0x01));
                    _hostOpenAt = DateTimeOffset.UtcNow;
                    _micOpenFallbackTimer.Interval = TimeSpan.FromMilliseconds(AtvvProtocol.MicOpenResponseTimeoutMs);
                    _micOpenFallbackTimer.Start();
                }
                catch (Exception ex) { _voice.MarkTransportFailure($"Capture 模式 MIC_OPEN 失败：{ex.Message}"); }
                return;
            }

            _voice.MarkTransportFailure($"MIC_OPEN 后 {AtvvProtocol.MicOpenResponseTimeoutMs} ms 仍未收到 AudioStart。");
        };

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
        catch (Exception ex)
        {
            AppendLog($"扫描失败：类型={ex.GetType().FullName}；HRESULT=0x{ex.HResult:X8}；消息={ex.Message}");
            AppendLog($"扫描异常详情：{ex}");
        }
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
            AppendLog($"连接失败：类型={ex.GetType().FullName}；HRESULT=0x{ex.HResult:X8}；消息={ex.Message}");
            AppendLog($"异常详情：{ex}");
            if (ex.InnerException is not null)
                AppendLog($"内部异常：{ex.InnerException.GetType().FullName}；HRESULT=0x{ex.InnerException.HResult:X8}；{ex.InnerException}");
            ConnectionStatus.Text = "连接失败";
            await _ble.DisconnectAsync();
        }
        finally { SetBusy(false); }
    }

    private void ProcessButtonCandidate(RemoteBuddy.G9N9N.Core.Protocols.G9N9NButtonEdge edge)
    {
        AppendLog($"按键候选：{edge.ButtonName} {(edge.IsDown ? "Down" : "Up")}，ACL=0x{edge.ConnectionHandle:X4}，Attribute=0x{edge.AttributeHandle:X4}。");

        if (!_etw.IsBound || EnableKeyActionsCheck.IsChecked != true || string.IsNullOrWhiteSpace(edge.ButtonName))
            return;

        if (edge.IsDown)
        {
            try { _keyExecutor.Execute(edge.ButtonName); }
            catch (Exception ex) { AppendLog($"按键动作失败：{ex.Message}"); }

            if (G9N9NDefaultMappings.RepeatOnHold.Contains(edge.ButtonName))
            {
                _repeatButton = edge.ButtonName;
                _repeatTimer.Stop();
                _repeatTimer.Interval = TimeSpan.FromMilliseconds(700);
                _repeatTimer.Start();
            }
        }
        else if (string.Equals(_repeatButton, edge.ButtonName, StringComparison.OrdinalIgnoreCase))
        {
            _repeatTimer.Stop();
            _repeatButton = null;
        }
    }

    private async void EtwStartButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_ble.IsConnected || DeviceList.SelectedItem is not RemoteDevice remote)
        {
            AppendLog("请先连接 G9N9N，再启动按键监控。");
            return;
        }

        try
        {
            Guid marker = Guid.NewGuid();
            _etw.Start(remote.BluetoothAddress, marker);
            EtwStartButton.IsEnabled = false;
            EtwStopButton.IsEnabled = true;
            await _ble.ProbeEtwBindingAsync(marker);
            await Task.Delay(250);
            if (!_etw.IsBound)
            {
                AppendLog("首次 ETW 绑定探测尚未被观察到，正在重试一次…");
                await _ble.ProbeEtwBindingAsync(marker);
                await Task.Delay(250);
            }

            if (_etw.IsBound)
                AppendLog("ETW 已确认绑定到当前 G9N9N。请先验证按键 Down/Up 日志，再手动启用按键映射。");
            else
                AppendLog("尚未确认 ETW 设备绑定。按键映射保持关闭；请检查 BthPort 原始数据日志设置和 ETW 事件。");
        }
        catch (Exception ex)
        {
            AppendLog($"按键监控启动失败：{ex.Message}");
            _etw.Stop();
            EtwStartButton.IsEnabled = true;
            EtwStopButton.IsEnabled = false;
        }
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
        _noAudioTimer.Stop();
        _voice.ResetForDisconnect("用户主动断开蓝牙连接。");
        _voiceKeyDownAt = null;
        _handsFreeMode = false;
        _etw.Stop();
        EtwStartButton.IsEnabled = true;
        EtwStopButton.IsEnabled = false;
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
        if (_voice.State is VoiceSessionState.Opening or VoiceSessionState.Streaming)
            return;
        AtvvCapabilities? negotiatedCapabilities = _voice.Capabilities;
        if (negotiatedCapabilities is null)
        {
            AppendLog("ATVV 能力协商尚未完成或设备能力不受支持，暂不能启动语音。请重新连接遥控器。");
            return;
        }

        try
        {
            _keepAliveConsecutiveFailures = 0;
            _voice.MarkOpenRequested();
            await _ble.WriteAsync(_voice.BuildOpenCommand());
            _hostOpenAt = DateTimeOffset.UtcNow;
            _captureFallbackSent = false;
            _micOpenFallbackTimer.Stop();
            _micOpenFallbackTimer.Interval = TimeSpan.FromMilliseconds(
                negotiatedCapabilities.Version >= 0x0100
                    ? AtvvProtocol.CaptureModeOpenFallbackDelayMs
                    : AtvvProtocol.MicOpenResponseTimeoutMs);
            _micOpenFallbackTimer.Start();
            AppendLog("Playback 模式 MIC_OPEN 已发送，等待 AudioStart 确认。");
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
                if (AtvvProtocol.AcceptsCapabilities(capabilities))
                {
                    var decoder = new AtvvAudioStreamDecoder(capabilities!);
                    _audioDecoder = decoder;
                    decoder.Diagnostic += (_, message) => UiLog(message);
                    decoder.PcmDecoded += OnPcmDecoded;
                    AppendLog($"音频参数：codec=0x{capabilities!.SelectedCodec:X2}, rate={capabilities!.SampleRate}Hz, frame={decoder.FrameSize} bytes。");
                    StartRecordingIfReady();
                }
                else
                {
                    AppendLog("设备能力响应无效或 codec 不受支持；音频解码已禁用。");
                }
            }

            if (packet.Length > 0 && packet[0] == AtvvProtocol.AudioSync &&
                AtvvProtocol.TryParseAudioSync(packet, out short predictor, out byte step, out ushort frameNumber))
            {
                _audioDecoder?.Synchronize(predictor, step, frameNumber);
                AppendLog($"AUDIO_SYNC：predictor={predictor}, step={step}, frame={frameNumber}。");
            }

            if (packet.Length > 0 && packet[0] == AtvvProtocol.StartSearch)
            {
                bool insideHostAnswerWindow = _hostOpenAt.HasValue &&
                    DateTimeOffset.UtcNow - _hostOpenAt.Value < TimeSpan.FromMilliseconds(AtvvProtocol.HostOpenAnswerWindowMs);
                if (insideHostAnswerWindow && _voice.State == VoiceSessionState.Streaming)
                {
                    AppendLog("忽略主机 MIC_OPEN 响应窗口内的 StartSearch。");
                }
                else if (!_voiceKeyDownAt.HasValue)
                {
                    _voiceKeyDownAt = DateTimeOffset.UtcNow;
                    if (_voice.State is VoiceSessionState.Idle or VoiceSessionState.Faulted)
                    {
                        _handsFreeMode = false;
                        await OpenVoiceSessionAsync();
                    }
                    else if (_voice.State == VoiceSessionState.Streaming)
                    {
                        AppendLog("检测到语音键按下（当前语音会话已开启）。");
                    }
                }
            }

            if (packet.Length > 0 && packet[0] == AtvvProtocol.AudioStop)
            {
                bool wasStreaming = _voice.State == VoiceSessionState.Streaming;
                bool keyPressObserved = _voiceKeyDownAt.HasValue;
                TimeSpan holdDuration = keyPressObserved
                    ? DateTimeOffset.UtcNow - _voiceKeyDownAt!.Value
                    : TimeSpan.Zero;
                bool shouldToggleHandsFree = wasStreaming && keyPressObserved && holdDuration < TimeSpan.FromMilliseconds(700);

                _voice.HandleControl(packet);
                _voiceKeyDownAt = null;

                if (shouldToggleHandsFree && !_handsFreeMode)
                {
                    _handsFreeMode = true;
                    AppendLog("语音键短按：切换到免提模式。");
                    await OpenVoiceSessionAsync();
                }
                else
                {
                    if (_handsFreeMode && shouldToggleHandsFree)
                        AppendLog("语音键短按：退出免提模式。");
                    else if (wasStreaming && keyPressObserved)
                        AppendLog("语音键长按：结束语音会话。");
                    _handsFreeMode = false;
                }
            }
            else
            {
                _voice.HandleControl(packet);
            }

            if (packet.Length > 0 && packet[0] == AtvvProtocol.CapabilitiesResponse &&
                _voiceKeyDownAt.HasValue && _voice.State == VoiceSessionState.Idle)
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

        AtvvAudioStreamDecoder? decoder = _audioDecoder;
        if (decoder is null)
        {
            UiLog("收到音频通知，但尚未收到有效能力协商；暂不解码。");
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            _noAudioTimer.Stop();
            _noAudioTimer.Start();
        });
        decoder.Append(packet);
    }

    private void OnPcmDecoded(object? sender, short[] samples)
    {
        lock (_audioLock)
        {
            WavPcmWriter? writer = _wavWriter;
            if (writer is null) return;
            try { writer.WriteSamples(samples); }
            catch (Exception ex) { UiLog($"WAV 写入失败：{ex.Message}"); }
        }
    }

    private void StartRecordingIfReady()
    {
        AtvvAudioStreamDecoder? decoder = _audioDecoder;
        if (_voice.State != VoiceSessionState.Streaming || decoder is null)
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
                string recordingPath = Path.Combine(folder, $"G9N9N-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
                _recordingPath = recordingPath;
                _wavWriter = new WavPcmWriter(recordingPath, (int)decoder.SampleRate);
                AppendLog($"开始保存解码音频：{recordingPath}");
            }
            catch (Exception ex) { AppendLog($"无法创建 WAV 文件：{ex.Message}"); }
        }
    }

    private void StopRecording()
    {
        lock (_audioLock)
        {
            WavPcmWriter? writer = _wavWriter;
            if (writer is null) return;
            _wavWriter = null;
            try
            {
                writer.Dispose();
                AppendLog($"WAV 已完成：{_recordingPath}");
            }
            catch (Exception ex) { AppendLog($"结束 WAV 录制失败：{ex.Message}"); }
            finally
            {
                _recordingPath = null;
            }
        }
    }

    private async Task SendKeepAliveAsync()
    {
        // A slow BLE write must not overlap the next 8-second timer tick.
        if (Interlocked.Exchange(ref _keepAliveWritePending, 1) != 0)
            return;

        try
        {
            if (_voice.State != VoiceSessionState.Streaming || !_voice.SessionId.HasValue)
                return;

            await _ble.WriteAsync(_voice.BuildKeepAliveCommand());
            _keepAliveConsecutiveFailures = 0;
        }
        catch (Exception ex)
        {
            _keepAliveConsecutiveFailures++;
            AppendLog($"MIC_EXTEND 失败（连续 {_keepAliveConsecutiveFailures}/2 次）：{ex.Message}");
            if (_keepAliveConsecutiveFailures >= 2)
            {
                _keepAliveTimer.Stop();
                _voice.MarkTransportFailure($"MIC_EXTEND 连续失败：{ex.Message}");
            }
        }
        finally
        {
            Volatile.Write(ref _keepAliveWritePending, 0);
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
        _micOpenFallbackTimer.Stop();
        _noAudioTimer.Stop();
        _repeatTimer.Stop();
        StopRecording();
        _etw.Dispose();
        await _ble.DisposeAsync();
        base.OnClosed(e);
    }
}