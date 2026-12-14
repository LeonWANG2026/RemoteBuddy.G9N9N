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

        BluetoothLEDevice device = await BluetoothLEDevice.FromIdAsync(remote.Id)
            ?? throw new InvalidOperationException("Windows 无法打开该蓝牙设备。请确认遥控器已配对且未被其他主机占用。");
        _device = device;
        device.ConnectionStatusChanged += OnConnectionStatusChanged;

        GattDeviceServicesResult serviceResult = await device.GetGattServicesForUuidAsync(
            AtvvProtocol.ServiceUuid, BluetoothCacheMode.Uncached);
        if (serviceResult.Status != GattCommunicationStatus.Success || serviceResult.Services.Count == 0)
            throw new InvalidOperationException($"未能访问 ATVV GATT 服务：{serviceResult.Status}。请确认目标设备确实为 G9N9N。");

        GattDeviceService service = serviceResult.Services[0];
        _service = service;

        GattCharacteristic transmit = await GetCharacteristicAsync(service, AtvvProtocol.TransmitUuid);
        GattCharacteristic audio = await GetCharacteristicAsync(service, AtvvProtocol.AudioUuid);
        GattCharacteristic control = await GetCharacteristicAsync(service, AtvvProtocol.ControlUuid);
        _transmit = transmit;
        _audio = audio;
        _control = control;

        control.ValueChanged += OnControlValueChanged;
        audio.ValueChanged += OnAudioValueChanged;

        await EnableNotificationsAsync(control, "Control");
        await EnableNotificationsAsync(audio, "Audio");

        LogMessage($"已连接 ATVV：{device.Name ?? remote.Name}，蓝牙地址 {remote.BluetoothAddress:X12}。");
        await WriteAsync(AtvvProtocol.BuildGetCapabilities(), cancellationToken);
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
        GattCommunicationStatus status = await characteristic.WriteValueAsync(buffer, GattWriteOption.WriteWithResponse);
        if (status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"ATVV 写入失败：{status}。");
        LogMessage($"TX {Convert.ToHexString(packet)}");
    }

    private static async Task<GattCharacteristic> GetCharacteristicAsync(GattDeviceService service, Guid uuid)
    {
        GattCharacteristicsResult result = await service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Uncached);
        if (result.Status != GattCommunicationStatus.Success || result.Characteristics.Count == 0)
            throw new InvalidOperationException($"找不到 ATVV 特征 {uuid}：{result.Status}");
        return result.Characteristics[0];
    }

    private async Task EnableNotificationsAsync(GattCharacteristic characteristic, string name)
    {
        GattCharacteristicProperties properties = characteristic.CharacteristicProperties;
        GattClientCharacteristicConfigurationDescriptorValue mode;
        if (properties.HasFlag(GattCharacteristicProperties.Notify))
            mode = GattClientCharacteristicConfigurationDescriptorValue.Notify;
        else if (properties.HasFlag(GattCharacteristicProperties.Indicate))
            mode = GattClientCharacteristicConfigurationDescriptorValue.Indicate;
        else
            throw new InvalidOperationException($"{name} 特征不支持 Notify 或 Indicate。");

        GattCommunicationStatus status = await characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(mode);
        if (status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"无法订阅 {name} 通知：{status}");
        LogMessage($"{name} 通知已启用（{mode}）。");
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
            try { await control.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.None); } catch { }
        }
        if (audio is not null)
        {
            audio.ValueChanged -= OnAudioValueChanged;
            try { await audio.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.None); } catch { }
        }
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
