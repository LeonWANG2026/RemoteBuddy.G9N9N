using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.App.Bluetooth;

public sealed record RemoteDevice(string Name, string Id, ulong BluetoothAddress);

/// <summary>Windows BLE transport for the G9N9N ATVV GATT service.</summary>
public sealed class G9N9NBleClient : IAsyncDisposable
{
    private BluetoothLEDevice? _device;
    private GattDeviceService? _service;
    private GattCharacteristic? _transmit;
    private GattCharacteristic? _audio;
    private GattCharacteristic? _control;
    private bool _audioNotificationsEnabled;
    private bool _controlNotificationsEnabled;

    private static readonly Guid DeviceInformationServiceUuid = new("0000180A-0000-1000-8000-00805F9B34FB");
    private static readonly Guid ModelNumberUuid = new("00002A24-0000-1000-8000-00805F9B34FB");
    private static readonly Guid FirmwareRevisionUuid = new("00002A26-0000-1000-8000-00805F9B34FB");
    private static readonly Guid HardwareRevisionUuid = new("00002A27-0000-1000-8000-00805F9B34FB");
    private static readonly Guid SoftwareRevisionUuid = new("00002A28-0000-1000-8000-00805F9B34FB");
    private static readonly Guid ManufacturerNameUuid = new("00002A29-0000-1000-8000-00805F9B34FB");
    private static readonly Guid PnpIdUuid = new("00002A50-0000-1000-8000-00805F9B34FB");

    public event EventHandler<string>? Log;
    public event EventHandler<byte[]>? ControlPacketReceived;
    public event EventHandler<byte[]>? AudioPacketReceived;
    public bool IsConnected => _device is not null && _service is not null;

    public async Task<IReadOnlyList<RemoteDevice>> ScanAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogMessage("正在枚举已配对的低功耗蓝牙设备…");
        string selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        DeviceInformationCollection devices = await DeviceInformation.FindAllAsync(selector);
        var results = new List<RemoteDevice>();

        foreach (DeviceInformation info in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(info.Name))
                continue;

            if (!info.Name.Contains("Chromecast", StringComparison.OrdinalIgnoreCase) &&
                !info.Name.Contains("Voice Remote", StringComparison.OrdinalIgnoreCase) &&
                !info.Name.Contains("G9N9N", StringComparison.OrdinalIgnoreCase))
                continue;

            using BluetoothLEDevice? candidate = await BluetoothLEDevice.FromIdAsync(info.Id);
            if (candidate is null)
                continue;

            results.Add(new RemoteDevice(info.Name, info.Id, candidate.BluetoothAddress));
        }

        LogMessage($"扫描完成，找到 {results.Count} 个名称匹配的已配对设备。");
        return results;
    }

    public async Task ConnectAsync(RemoteDevice remote, CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();
        cancellationToken.ThrowIfCancellationRequested();
        LogMessage($"正在连接 {remote.Name}…");

        string stage = "打开 Windows BLE 设备对象";
        try
        {
            LogMessage($"连接诊断：DeviceId={remote.Id}，地址={remote.BluetoothAddress:X12}。");
            // Acquire by the paired peripheral's Bluetooth address, matching the
            // reference Windows transport rather than reopening the enumerated DeviceId.
            BluetoothLEDevice device = await BluetoothLEDevice.FromBluetoothAddressAsync(remote.BluetoothAddress)
                ?? throw new InvalidOperationException("Windows 未能按蓝牙地址打开设备对象。请确认遥控器仍处于配对状态。");
            _device = device;
            device.ConnectionStatusChanged += OnConnectionStatusChanged;
            LogMessage($"设备对象已打开：Name={device.Name ?? remote.Name}，ConnectionStatus={device.ConnectionStatus}。");

            stage = "发现 ATVV GATT 服务";
            LogMessage($"正在查询 ATVV 服务 UUID：{AtvvProtocol.ServiceUuid}。");
            // Follow the reference client: use the Windows GATT cache first and
            // retry uncached only when discovery itself fails.
            GattDeviceServicesResult serviceResult =
                await device.GetGattServicesForUuidAsync(AtvvProtocol.ServiceUuid);
            LogMessage($"ATVV 服务缓存查询：Status={serviceResult.Status}；Count={serviceResult.Services.Count}。");
            if (serviceResult.Status != GattCommunicationStatus.Success || serviceResult.Services.Count == 0)
            {
                foreach (GattDeviceService stale in serviceResult.Services) stale.Dispose();
                serviceResult = await device.GetGattServicesForUuidAsync(
                    AtvvProtocol.ServiceUuid, BluetoothCacheMode.Uncached);
                LogMessage($"ATVV 服务未缓存查询：Status={serviceResult.Status}；Count={serviceResult.Services.Count}。");
            }
            if (serviceResult.Status != GattCommunicationStatus.Success || serviceResult.Services.Count == 0)
                throw new InvalidOperationException($"未能访问 ATVV GATT 服务：{serviceResult.Status}。");

            GattDeviceService service = serviceResult.Services[0];
            _service = service;
            for (int i = 1; i < serviceResult.Services.Count; i++)
                serviceResult.Services[i].Dispose();

            stage = "枚举 ATVV 全部特征";
            // Match the reference Windows implementation: enumerate the service's
            // characteristic collection once, then select the three ATVV UUIDs.
            GattCharacteristicsResult characteristicsResult = await service.GetCharacteristicsAsync();
            LogMessage($"ATVV 特征缓存枚举：Status={characteristicsResult.Status}；Count={characteristicsResult.Characteristics.Count}。");
            if (characteristicsResult.Status != GattCommunicationStatus.Success)
            {
                characteristicsResult = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                LogMessage($"ATVV 特征未缓存枚举：Status={characteristicsResult.Status}；Count={characteristicsResult.Characteristics.Count}。");
            }
            if (characteristicsResult.Status != GattCommunicationStatus.Success)
                throw new InvalidOperationException($"枚举 ATVV 特征失败：{characteristicsResult.Status}。");

            GattCharacteristic? transmit = characteristicsResult.Characteristics
                .FirstOrDefault(ch => ch.Uuid == AtvvProtocol.TransmitUuid);
            GattCharacteristic? audio = characteristicsResult.Characteristics
                .FirstOrDefault(ch => ch.Uuid == AtvvProtocol.AudioUuid);
            GattCharacteristic? control = characteristicsResult.Characteristics
                .FirstOrDefault(ch => ch.Uuid == AtvvProtocol.ControlUuid);
            if (transmit is null || audio is null || control is null)
                throw new InvalidOperationException(
                    $"ATVV 特征不完整：Transmit={transmit is not null}；Audio={audio is not null}；Control={control is not null}。");

            _transmit = transmit;
            _audio = audio;
            _control = control;

            LogCharacteristic("Transmit", transmit);
            LogCharacteristic("Audio", audio);
            LogCharacteristic("Control", control);

            control.ValueChanged += OnControlValueChanged;
            audio.ValueChanged += OnAudioValueChanged;

            await LogDeviceInformationAsync(device);

            // Match the validated Windows implementation: subscribe Audio first,
            // then Control. This also isolates which CCCD the firmware rejects.
            stage = "订阅 Audio 通知";
            await EnableNotificationsAsync(audio, "Audio", cancellationToken);
            stage = "订阅 Control 通知";
            await EnableNotificationsAsync(control, "Control", cancellationToken);

            LogMessage($"已连接 ATVV：{device.Name ?? remote.Name}，蓝牙地址 {remote.BluetoothAddress:X12}，ConnectionStatus={device.ConnectionStatus}。");
            stage = "发送 ATVV 能力查询";
            await WriteAsync(AtvvProtocol.BuildGetCapabilities(), cancellationToken);
        }
        catch (Exception ex)
        {
            LogMessage($"BLE 连接阶段失败：{stage}；异常类型={ex.GetType().FullName}；HRESULT=0x{ex.HResult:X8}；详情={ex}");
            throw new InvalidOperationException(
                $"BLE 连接阶段失败：{stage}；异常类型={ex.GetType().Name}；HRESULT=0x{ex.HResult:X8}；{ex.Message}", ex);
        }
    }

    public Task WriteAsync(byte[] packet, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_transmit is null)
            throw new InvalidOperationException("ATVV Transmit 特征尚未连接.");

        return WriteCoreAsync(packet);
    }

    private async Task WriteCoreAsync(byte[] packet)
    {
        GattCharacteristic characteristic = _transmit
            ?? throw new InvalidOperationException("ATVV Transmit 特征已断开.");
        using var writer = new DataWriter();
        writer.WriteBytes(packet);
        IBuffer buffer = writer.DetachBuffer();
        GattCharacteristicProperties properties = characteristic.CharacteristicProperties;
        GattWriteOption option;
        if (properties.HasFlag(GattCharacteristicProperties.Write))
            option = GattWriteOption.WriteWithResponse;
        else if (properties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
            option = GattWriteOption.WriteWithoutResponse;
        else
            throw new InvalidOperationException($"ATVV Transmit 特征不支持写入：Properties={properties}。");

        LogMessage($"ATVV 写入诊断：Properties={properties}；WriteOption={option}；Length={packet.Length}。");
        GattCommunicationStatus status = await characteristic.WriteValueAsync(buffer, option);
        if (status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"ATVV 写入失败：Status={status}；WriteOption={option}。");
        LogMessage($"TX {Convert.ToHexString(packet)}");
    }

    private void LogCharacteristic(string name, GattCharacteristic characteristic)
    {
        LogMessage($"{name} 特征诊断：UUID={characteristic.Uuid}；Properties={characteristic.CharacteristicProperties} (0x{(int)characteristic.CharacteristicProperties:X})。");
    }

    private async Task EnableNotificationsAsync(
        GattCharacteristic characteristic,
        string name,
        CancellationToken cancellationToken)
    {
        GattCharacteristicProperties properties = characteristic.CharacteristicProperties;
        if (!properties.HasFlag(GattCharacteristicProperties.Notify))
            throw new InvalidOperationException($"{name} 特征不支持 Notify。Properties={properties}。");

        LogMessage($"正在启用 {name} 通知：Mode=Notify；Properties={properties}。");
        // Match the upstream retry policy: retry only transient Unreachable
        // results. ProtocolError (including ATT 0x03 Write Not Permitted) is
        // deterministic and must not be retried or hidden.
        int[] retryDelaysMs = [250, 400];
        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GattCommunicationStatus status;
            try
            {
                // The WithResult API exposes a GATT protocol error separately
                // from WinRT exceptions, which is essential for distinguishing
                // a remote ATT rejection from a Windows-side CCCD failure.
                GattWriteResult writeResult =
                    await characteristic.WriteClientCharacteristicConfigurationDescriptorWithResultAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Notify);
                status = writeResult.Status;
                LogMessage($"{name} CCCD 写入结果：Status={status}；ProtocolError={(writeResult.ProtocolError.HasValue ? $"0x{writeResult.ProtocolError.Value:X2}" : "(none)")}；Attempt={attempt + 1}。");

                // If WinRT reports ATT 0x03, inspect and write the CCCD
                // descriptor directly once. This is diagnostic only: a
                // successful direct write is required before notifications
                // are considered enabled; failures remain fatal.
                if (status == GattCommunicationStatus.ProtocolError &&
                    writeResult.ProtocolError is byte protocolError &&
                    protocolError == 0x03)
                {
                    LogMessage($"{name} 收到 ATT 0x03（Write Not Permitted）；改用 UUID 0x2902 描述符 API 做一次交叉验证。");
                    status = await TryWriteCccdDescriptorDirectlyAsync(characteristic, name, cancellationToken);
                }
            }
            catch (System.Runtime.InteropServices.COMException ex)
                when (unchecked((uint)ex.HResult) == 0x80650003)
            {
                LogMessage($"{name} CCCD 标准订阅 API 抛出 0x80650003（The attribute cannot be written）。尝试直接检查并写入 UUID 0x2902 描述符，以区分 WinRT helper 路径与描述符本身的写入问题。");
                status = await TryWriteCccdDescriptorDirectlyAsync(characteristic, name, cancellationToken);
            }

            if (status == GattCommunicationStatus.Success)
            {
                if (name == "Audio") _audioNotificationsEnabled = true;
                if (name == "Control") _controlNotificationsEnabled = true;
                LogMessage($"{name} 通知已启用（Notify）。");
                return;
            }

            if (status != GattCommunicationStatus.Unreachable || attempt >= retryDelaysMs.Length)
                throw new InvalidOperationException($"无法订阅 {name} 通知：Status={status}；尝试次数={attempt + 1}。");

            int delay = retryDelaysMs[attempt];
            LogMessage($"{name} CCCD 暂时不可达，{delay} ms 后重试（第 {attempt + 1} 次重试）。");
            await Task.Delay(delay, cancellationToken);
        }
    }

    private static readonly Guid ClientCharacteristicConfigurationDescriptorUuid =
        new("00002902-0000-1000-8000-00805F9B34FB");

    /// <summary>
    /// Diagnostic fallback for WinRT's CCCD helper throwing 0x80650003.
    /// This still writes the standard CCCD (0x2902) with the Notify bit set;
    /// it never treats a failed write as a successful subscription.
    /// </summary>
    private async Task<GattCommunicationStatus> TryWriteCccdDescriptorDirectlyAsync(
        GattCharacteristic characteristic,
        string name,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GattDescriptorsResult descriptors =
            await characteristic.GetDescriptorsForUuidAsync(
                ClientCharacteristicConfigurationDescriptorUuid,
                BluetoothCacheMode.Uncached);
        LogMessage($"{name} CCCD 直接检查：Status={descriptors.Status}；Count={descriptors.Descriptors.Count}。");

        if (descriptors.Status != GattCommunicationStatus.Success || descriptors.Descriptors.Count == 0)
            throw new InvalidOperationException(
                $"{name} 的 UUID 0x2902 CCCD 描述符不可枚举：Status={descriptors.Status}；Count={descriptors.Descriptors.Count}。");

        GattDescriptor descriptor = descriptors.Descriptors[0];

        try
        {
            try
            {
                GattReadResult read = await descriptor.ReadValueAsync(BluetoothCacheMode.Uncached);
                if (read.Status == GattCommunicationStatus.Success && read.Value is not null)
                    LogMessage($"{name} CCCD 当前值：{Convert.ToHexString(ReadBytes(read.Value))}。");
                else
                    LogMessage($"{name} CCCD 当前值读取失败：Status={read.Status}。");
            }
            catch (Exception readException)
            {
                LogMessage($"{name} CCCD 当前值读取异常：{readException.GetType().Name}；HRESULT=0x{readException.HResult:X8}；{readException.Message}");
            }

            using var writer = new DataWriter();
            writer.WriteBytes([0x01, 0x00]); // CCCD bit 0 = Notifications enabled.
            GattWriteResult directWrite =
                await descriptor.WriteValueWithResultAsync(writer.DetachBuffer());
            GattCommunicationStatus status = directWrite.Status;
            LogMessage($"{name} CCCD 原始描述符写入结果：Status={status}；ProtocolError={(directWrite.ProtocolError.HasValue ? $"0x{directWrite.ProtocolError.Value:X2}" : "(none)")}。");
            return status;
        }
        catch (Exception writeException)
        {
            LogMessage($"{name} CCCD 原始描述符写入仍然失败：{writeException.GetType().Name}；HRESULT=0x{writeException.HResult:X8}；{writeException.Message}");
            throw new InvalidOperationException(
                $"{name} CCCD 直接写入也失败；这表明问题不只在 WinRT 的订阅 helper 路径。", writeException);
        }
    }

    private async Task LogDeviceInformationAsync(BluetoothLEDevice device)
    {
        GattDeviceService? infoService = null;
        try
        {
            GattDeviceServicesResult result =
                await device.GetGattServicesForUuidAsync(DeviceInformationServiceUuid);
            if (result.Status != GattCommunicationStatus.Success || result.Services.Count == 0)
            {
                foreach (GattDeviceService stale in result.Services) stale.Dispose();
                result = await device.GetGattServicesForUuidAsync(
                    DeviceInformationServiceUuid, BluetoothCacheMode.Uncached);
            }

            if (result.Status != GattCommunicationStatus.Success || result.Services.Count == 0)
            {
                LogMessage($"Device Information 服务不可用：Status={result.Status}。");
                return;
            }

            infoService = result.Services[0];
            for (int i = 1; i < result.Services.Count; i++) result.Services[i].Dispose();

            string? manufacturer = await ReadDeviceInfoTextAsync(infoService, ManufacturerNameUuid);
            string? model = await ReadDeviceInfoTextAsync(infoService, ModelNumberUuid);
            string? firmware = await ReadDeviceInfoTextAsync(infoService, FirmwareRevisionUuid);
            string? hardware = await ReadDeviceInfoTextAsync(infoService, HardwareRevisionUuid);
            string? software = await ReadDeviceInfoTextAsync(infoService, SoftwareRevisionUuid);
            byte[]? pnp = await ReadDeviceInfoBytesAsync(infoService, PnpIdUuid);

            LogMessage($"遥控器设备信息：Manufacturer={manufacturer ?? "(unavailable)"}；Model={model ?? "(unavailable)"}；Firmware={firmware ?? "(unavailable)"}；Hardware={hardware ?? "(unavailable)"}；Software={software ?? "(unavailable)"}。");
            if (pnp is { Length: >= 7 })
            {
                byte source = pnp[0];
                ushort vendor = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(pnp.AsSpan(1, 2));
                ushort product = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(pnp.AsSpan(3, 2));
                ushort version = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(pnp.AsSpan(5, 2));
                LogMessage($"PnP ID：Source=0x{source:X2}；VID=0x{vendor:X4}；PID=0x{product:X4}；Version=0x{version:X4}。");
            }
            else
            {
                LogMessage($"PnP ID 不可用：{(pnp is null ? "未读取到" : Convert.ToHexString(pnp))}。");
            }
        }
        catch (Exception ex)
        {
            // Device Information is diagnostic only; it must not block ATVV connection.
            LogMessage($"读取遥控器设备信息失败（不影响继续连接）：{ex.GetType().Name}；HRESULT=0x{ex.HResult:X8}；{ex.Message}");
        }
        finally
        {
            infoService?.Dispose();
        }
    }

    private static async Task<string?> ReadDeviceInfoTextAsync(GattDeviceService service, Guid uuid)
    {
        byte[]? value = await ReadDeviceInfoBytesAsync(service, uuid);
        return value is null ? null : System.Text.Encoding.UTF8.GetString(value).TrimEnd('\0', ' ', '\r', '\n');
    }

    private static async Task<byte[]?> ReadDeviceInfoBytesAsync(GattDeviceService service, Guid uuid)
    {
        GattCharacteristicsResult result =
            await service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Uncached);
        if (result.Status != GattCommunicationStatus.Success || result.Characteristics.Count == 0)
            return null;

        GattReadResult read = await result.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached);
        if (read.Status != GattCommunicationStatus.Success || read.Value is null)
            return null;

        using var reader = DataReader.FromBuffer(read.Value);
        byte[] bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }

    private void OnControlValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        byte[] packet = ReadBytes(args.CharacteristicValue);
        LogMessage($"Control RX {Convert.ToHexString(packet)}");
        ControlPacketReceived?.Invoke(this, packet);
    }

    private void OnAudioValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        byte[] packet = ReadBytes(args.CharacteristicValue);
        AudioPacketReceived?.Invoke(this, packet);
    }

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        LogMessage($"蓝牙连接状态：{sender.ConnectionStatus}");
    }

    private static byte[] ReadBytes(IBuffer buffer)
    {
        using var reader = DataReader.FromBuffer(buffer);
        byte[] bytes = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(bytes);
        return bytes;
    }

    /// <summary>
    /// Issues an uncached service-UUID lookup using a one-time marker UUID.
    /// The matching outbound ATT request lets the BthPort ETW monitor bind the
    /// active ACL handle to this already-selected BLE device.
    /// </summary>
    public async Task ProbeEtwBindingAsync(Guid marker, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BluetoothLEDevice device = _device
            ?? throw new InvalidOperationException("G9N9N BLE device is not connected.");

        // Allow the newly started ETW session time to attach to BthPort's
        // driver buffers before issuing the marker request.
        LogMessage("等待 BthPort ETW 会话就绪（150 ms）…");
        await Task.Delay(150, cancellationToken);
        LogMessage($"正在发送一次性 GATT 绑定探测：{marker}。");
        GattDeviceServicesResult result = await device.GetGattServicesForUuidAsync(
            marker, BluetoothCacheMode.Uncached);
        LogMessage($"绑定探测完成：{result.Status}，匹配服务数={result.Services.Count}（预期为 0）。");
        foreach (GattDeviceService service in result.Services)
            service.Dispose();
    }

    public async Task DisconnectAsync()
    {
        GattCharacteristic? control = _control;
        GattCharacteristic? audio = _audio;
        BluetoothLEDevice? device = _device;
        GattDeviceService? service = _service;

        _control = null;
        _audio = null;
        _transmit = null;
        _device = null;
        _service = null;

        if (control is not null)
        {
            control.ValueChanged -= OnControlValueChanged;
            if (_controlNotificationsEnabled)
            {
                try { await control.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.None); } catch { }
            }
        }
        if (audio is not null)
        {
            audio.ValueChanged -= OnAudioValueChanged;
            if (_audioNotificationsEnabled)
            {
                try { await audio.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.None); } catch { }
            }
        }
        _controlNotificationsEnabled = false;
        _audioNotificationsEnabled = false;
        if (device is not null)
        {
            device.ConnectionStatusChanged -= OnConnectionStatusChanged;
            device.Dispose();
        }
        service?.Dispose();
        LogMessage("蓝牙连接已释放。");
    }

    private void LogMessage(string message) => Log?.Invoke(this, message);

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
