using System.Text.RegularExpressions;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace Linked;

public sealed record PhoneDevice(
    string Name,
    string A2dpDeviceId,
    string Address,
    bool BluetoothConnected)
{
    public string DisplayName => $"{Name}（已绑定）";
}

/// <summary>
/// Finds A2DP Sink endpoints that are also bonded Bluetooth devices named "iPhone".
/// Pairing is verified against the Bluetooth device store, not DeviceInformation.Pairing.
/// </summary>
public static class DeviceCatalog
{
    // Example instance part: ...#7&6aef7ed&0&64BD6DBDABF6_C00000000#{...}\SNK
    private static readonly Regex MacInInterfaceId = new(@"[&_]([0-9A-Fa-f]{12})_C00000000", RegexOptions.Compiled);

    public static async Task<List<PhoneDevice>> FindBondedIphonesAsync(AppLog log)
    {
        var result = new List<PhoneDevice>();
        int pairedCount = 0;
        int a2dpCount = 0;
        int nonIphoneCount = 0;
        int unpairedCount = 0;

        try
        {
            var pairedInfos = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            var pairedByMac = new Dictionary<string, (string Name, bool Connected)>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in pairedInfos)
            {
                try
                {
                    var bt = await BluetoothDevice.FromIdAsync(info.Id);
                    if (bt == null) continue;
                    var mac = bt.BluetoothAddress.ToString("X12");
                    pairedByMac[mac] = (info.Name ?? bt.Name ?? "iPhone", bt.ConnectionStatus == BluetoothConnectionStatus.Connected);
                }
                catch
                {
                    // A paired entry that cannot be opened right now is ignored.
                }
            }
            pairedCount = pairedByMac.Count;

            var a2dpInfos = await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector());
            foreach (var info in a2dpInfos)
            {
                a2dpCount++;
                var endpointName = info.Name ?? string.Empty;
                var match = MacInInterfaceId.Match(info.Id ?? string.Empty);
                if (!match.Success || !pairedByMac.TryGetValue(match.Groups[1].Value, out var paired))
                {
                    // Not bonded (or unparseable): only count as non-iPhone when
                    // neither the endpoint nor a bonded name says iPhone.
                    if (endpointName.Contains("iPhone", StringComparison.OrdinalIgnoreCase)) unpairedCount++;
                    else nonIphoneCount++;
                    continue;
                }

                // The A2DP endpoint name is not stable across disconnects; the
                // bonded Bluetooth name for the same MAC is authoritative.
                if (!endpointName.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
                    && !(paired.Name ?? string.Empty).Contains("iPhone", StringComparison.OrdinalIgnoreCase))
                {
                    nonIphoneCount++;
                    continue;
                }

                result.Add(new PhoneDevice(paired.Name, info.Id, match.Groups[1].Value.ToUpperInvariant(), paired.Connected));
            }

            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            log?.Error("device-scan-failed", "Failed to enumerate bonded iPhone A2DP Sink endpoints", new { error = ex.Message, errorType = ex.GetType().Name });
        }

        log?.Info("device-scan", "Bonded iPhone A2DP Sink scan finished", new
        {
            pairedBluetoothDevices = pairedCount,
            a2dpSinkInterfaces = a2dpCount,
            acceptedIphones = result.Count,
            excludedNonIphone = nonIphoneCount,
            excludedNotBonded = unpairedCount,
            devices = result.Select(d => new { d.Name, d.Address, d.BluetoothConnected }).ToArray()
        });
        return result;
    }
}
