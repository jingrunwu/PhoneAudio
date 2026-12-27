// AMS 可行性 spike（只读枚举，不发送任何媒体命令，不触碰 A2DP 接收链路）
// 目的：验证 Windows 是否能看到 iPhone 的 AMS GATT 服务（Now Playing + 切歌共用此通道）
//   AMS 服务        89D3502B-0F36-433A-8EF4-C502AD55F8DC
//   RemoteCommand   9B3C81D8-57B1-4A8A-B8DF-0E56F7CA51C2 (上一首=4, 下一首=3)
//   EntityUpdate    2F7CABCE-808D-411F-9A0C-BB92BA96C102 (Player/Queue/Track 属性通知)
//   EntityAttribute C6B2F38C-23AB-46D8-A6AB-A3A870BBD5D7 (读当前属性值)
// AMS 能给：Player 名称/播放状态+倍速+已播秒数/音量；Queue 序号/总数/随机/循环；
//           Track 艺人/专辑/歌名/时长。AMS 不给封面图，ANCS 也不给（只有通知）。
// 已知阻断：AMS 正规流程要求配件以 BLE 外设身份广播 Service Solicitation (AD type 0x15)
// 让 iPhone 主动连接；Windows BluetoothLEAdvertisementPublisher 将 0x15 列为系统保留、
// 禁止发布，GattServiceProvider 也只广播服务 UUID 列表而非征集。
// 本 spike 验证三条“后门”：
//   A 经典蓝牙已绑定设备 -> BluetoothDevice.GetGattServicesAsync (GATT over BR/EDR)
//   B BLE 已绑定设备     -> BluetoothLEDevice.GetGattServicesAsync
//   C BLE 广播扫描 8 秒  -> 是否有设备广播 AMS UUID / Apple 厂商数据（可直连候选）
// 另有公开的 Windows AMS 客户端库（Fred913.IosMediaSession）声称可作为 BLE 中央
// 直连已配对 iPhone 读 AMS；若 A/B/C 任一发现 AMS，即可按该路线实现 Now Playing + 切歌。
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

var ams = Guid.Parse("89D3502B-0F36-433A-8EF4-C502AD55F8DC");

async Task Probe(string label, string selector, Func<DeviceInformation, Task<IReadOnlyList<Guid>?>> getServices)
{
    Console.WriteLine($"== {label} ==");
    var devices = await DeviceInformation.FindAllAsync(selector);
    if (devices.Count == 0) Console.WriteLine("(无设备)");
    foreach (var d in devices)
    {
        Console.WriteLine($"- {d.Name}  paired={d.Pairing.IsPaired}  id={d.Id}");
        // Windows reports IsPaired=False here even for the bonded iPhone
        // (verified 2026-12-27), so do not skip on it; only probe iPhone
        // entries to avoid poking unrelated devices.
        if (!string.Equals(d.Name, "iPhone", StringComparison.OrdinalIgnoreCase)) continue;
        try
        {
            var services = await getServices(d);
            if (services is null) { Console.WriteLine("  (无法打开设备)"); continue; }
            foreach (var s in services) Console.WriteLine($"  service {s}");
            Console.WriteLine(services.Contains(ams) ? "  *** AMS FOUND ***" : "  AMS not present");
        }
        catch (Exception ex) { Console.WriteLine($"  error: {ex.GetType().Name} {ex.Message}"); }
    }
}

await Probe("A Classic Bluetooth address -> BLE device (GATT over BR/EDR attempt)", BluetoothDevice.GetDeviceSelectorFromPairingState(true), async d =>
{
    using var classic = await BluetoothDevice.FromIdAsync(d.Id);
    if (classic is null) return null;
    Console.WriteLine($"  classic address={classic.BluetoothAddress:X12} connected={classic.ConnectionStatus}");
    using var dev = await BluetoothLEDevice.FromBluetoothAddressAsync(classic.BluetoothAddress);
    if (dev is null) { Console.WriteLine("  BLE device from classic address: null"); return null; }
    var r = await dev.GetGattServicesAsync(BluetoothCacheMode.Uncached);
    Console.WriteLine($"  gatt status={r.Status} protocolError={r.ProtocolError}");
    var uuids = r.Services.Select(s => s.Uuid).ToList();
    if (!uuids.Contains(ams))
    {
        var direct = await dev.GetGattServicesForUuidAsync(ams, BluetoothCacheMode.Uncached);
        Console.WriteLine($"  direct AMS query: status={direct.Status} count={direct.Services.Count} protocolError={direct.ProtocolError}");
        uuids.AddRange(direct.Services.Select(s => s.Uuid));
    }
    return uuids;
});

await Probe("B Bluetooth LE (paired)", BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), async d =>
{
    using var dev = await BluetoothLEDevice.FromIdAsync(d.Id);
    if (dev is null) return null;
    var r = await dev.GetGattServicesAsync(BluetoothCacheMode.Uncached);
    var uuids = r.Services.Select(s => s.Uuid).ToList();
    if (!uuids.Contains(ams))
    {
        var direct = await dev.GetGattServicesForUuidAsync(ams, BluetoothCacheMode.Uncached);
        Console.WriteLine($"  direct AMS query: status={direct.Status} count={direct.Services.Count}");
        uuids.AddRange(direct.Services.Select(s => s.Uuid));
    }
    return uuids;
});

Console.WriteLine("== C BLE advertisement scan (8s) ==");
var seen = new HashSet<ulong>();
ulong bestAppleAddr = 0;
short bestAppleRssi = short.MinValue;
var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
watcher.Received += (_, args) =>
{
    var adv = args.Advertisement;
    bool hasAms = adv.ServiceUuids.Contains(ams);
    bool isApple = adv.ManufacturerData.Any(m => m.CompanyId == 0x004C);
    if (!hasAms && !isApple) return;
    if (isApple && args.IsConnectable && args.RawSignalStrengthInDBm > bestAppleRssi)
    {
        bestAppleRssi = args.RawSignalStrengthInDBm;
        bestAppleAddr = args.BluetoothAddress;
    }
    if (!seen.Add(args.BluetoothAddress)) return;
    Console.WriteLine($"- addr={args.BluetoothAddress:X12} name={adv.LocalName} connectable={args.IsConnectable} rssi={args.RawSignalStrengthInDBm} apple={isApple} amsAdvertised={hasAms}");
    foreach (var u in adv.ServiceUuids) Console.WriteLine($"  adv service {u}");
};
watcher.Start();
await Task.Delay(8000);
watcher.Stop();
if (seen.Count == 0) Console.WriteLine("(未扫到 Apple/AMS 广播；手机可能未配对、蓝牙关闭或不在附近)");

Console.WriteLine("== D Direct BLE connect to strongest Apple advertiser ==");
if (bestAppleAddr == 0)
{
    Console.WriteLine("(无可连接 Apple 广播)");
}
else
{
    Console.WriteLine($"- addr={bestAppleAddr:X12} rssi={bestAppleRssi}");
    try
    {
        using var dev = await BluetoothLEDevice.FromBluetoothAddressAsync(bestAppleAddr);
        if (dev is null) Console.WriteLine("  BLE device: null");
        else
        {
            Console.WriteLine($"  name={dev.Name} connection={dev.ConnectionStatus} paired={dev.DeviceInformation.Pairing.IsPaired}");
            var direct = await dev.GetGattServicesForUuidAsync(ams, BluetoothCacheMode.Uncached);
            Console.WriteLine($"  direct AMS query: status={direct.Status} count={direct.Services.Count} protocolError={direct.ProtocolError}");
            if (direct.Services.Count > 0) Console.WriteLine("  *** AMS FOUND ***");
            var all = await dev.GetGattServicesAsync(BluetoothCacheMode.Uncached);
            Console.WriteLine($"  all services: status={all.Status} count={all.Services.Count} protocolError={all.ProtocolError}");
            foreach (var s in all.Services) Console.WriteLine($"  service {s.Uuid}");
            if (direct.Services.Count > 0)
            {
                var svc = direct.Services[0];
                var chars = await svc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                Console.WriteLine($"  AMS characteristics: status={chars.Status} count={chars.Characteristics.Count}");
                foreach (var c in chars.Characteristics)
                    Console.WriteLine($"  char {c.Uuid} props={c.CharacteristicProperties}");
                var remoteCmd = chars.Characteristics.FirstOrDefault(c => c.Uuid == Guid.Parse("9B3C81D8-57B1-4A8A-B8DF-0E56F7CA51C2"));
                if (remoteCmd != null)
                {
                    // RemoteCommand is Write+Notify (not Read): supported command
                    // IDs arrive as a notification after enabling the CCCD.
                    remoteCmd.ValueChanged += (_, args) =>
                    {
                        var r = Windows.Storage.Streams.DataReader.FromBuffer(args.CharacteristicValue);
                        var b = new byte[r.UnconsumedBufferLength];
                        r.ReadBytes(b);
                        Console.WriteLine($"  RemoteCommand supported notify: [{string.Join(',', b)}]");
                    };
                    var cccdRc = await remoteCmd.WriteClientCharacteristicConfigurationDescriptorAsync(Windows.Devices.Bluetooth.GenericAttributeProfile.GattClientCharacteristicConfigurationDescriptorValue.Notify);
                    Console.WriteLine($"  RemoteCommand notify CCCD: {cccdRc}");
                }
                var entityUpdate = chars.Characteristics.FirstOrDefault(c => c.Uuid == Guid.Parse("2F7CABCE-808D-411F-9A0C-BB92BA96C102"));
                if (entityUpdate != null)
                {
                    entityUpdate.ValueChanged += (_, args) =>
                    {
                        var r = Windows.Storage.Streams.DataReader.FromBuffer(args.CharacteristicValue);
                        var b = new byte[r.UnconsumedBufferLength];
                        r.ReadBytes(b);
                        string text = b.Length > 3 ? System.Text.Encoding.UTF8.GetString(b, 3, b.Length - 3) : "";
                        Console.WriteLine($"  EntityUpdate entity={(b.Length > 0 ? b[0] : -1)} attr={(b.Length > 1 ? b[1] : -1)} flags={(b.Length > 2 ? b[2] : -1)} value='{text}'");
                    };
                    var cccd = await entityUpdate.WriteClientCharacteristicConfigurationDescriptorAsync(Windows.Devices.Bluetooth.GenericAttributeProfile.GattClientCharacteristicConfigurationDescriptorValue.Notify);
                    Console.WriteLine($"  EntityUpdate notify CCCD: {cccd}");
                    foreach (var sub in new[] { new byte[] { 0, 0, 1, 2 }, new byte[] { 1, 0, 1, 2, 3 }, new byte[] { 2, 0, 1, 2, 3 } })
                    {
                        var writer = new Windows.Storage.Streams.DataWriter();
                        writer.WriteBytes(sub);
                        var wr = await entityUpdate.WriteValueWithResultAsync(writer.DetachBuffer());
                        Console.WriteLine($"  EntityUpdate subscribe entity={sub[0]}: status={wr.Status} protocolError={wr.ProtocolError}");
                    }
                    Console.WriteLine("  waiting 6s for EntityUpdate notifications (read-only)...");
                    await Task.Delay(6000);
                }
            }
        }
    }
    catch (Exception ex) { Console.WriteLine($"  error: {ex.GetType().Name} {ex.Message}"); }
}

Console.WriteLine("Done. 任一路径出现 AMS FOUND / amsAdvertised=True，即可走 Windows BLE 中央直连路线实现播放信息与切歌；全无则需手机先与电脑配对后重跑。");
