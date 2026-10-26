using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;

namespace TopDock.Services;

/// <summary>
/// Bluetooth ses cihazının pil yüzdesini Windows'un cihaz özelliklerinden okur (Ayarlar > Bluetooth'ta görünen değer).
/// Her cihaz bildirmez; bulunamazsa null döner.
/// </summary>
public static class BluetoothBattery
{
    // DEVPKEY_Bluetooth_Battery: eller serbest (hands-free) profilinin bildirdiği pil yüzdesi
    const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    static readonly Regex NameInParentheses = new(@"\((?:\d+-\s*)?(.+)\)\s*$");

    public static async Task<int?> FindAsync(string endpointName)
    {
        string name = DeviceName(endpointName);
        if (name.Length < 2) return null;

        try
        {
            string aqs = $"System.ItemNameDisplay:~~\"{name.Replace("\"", "")}\"";
            var devices = await DeviceInformation.FindAllAsync(aqs, new[] { BatteryProperty }, DeviceInformationKind.Device);
            foreach (var device in devices)
            {
                if (device.Properties.TryGetValue(BatteryProperty, out var value) && value != null)
                {
                    int percent = Convert.ToInt32(value);
                    if (percent is >= 0 and <= 100) return percent;
                }
            }
        }
        catch
        {
            // pil bilgisi opsiyonel
        }
        return null;
    }

    /// <summary>"Hoparlör (2- JBL Go 3)" → "JBL Go 3".</summary>
    public static string DeviceName(string endpointName)
    {
        var match = NameInParentheses.Match(endpointName);
        return (match.Success ? match.Groups[1].Value : endpointName).Trim();
    }

    /// <summary>Adından kulaklık mı hoparlör mü olduğunu tahmin eder (ikon için).</summary>
    public static bool LooksLikeHeadphones(string name)
    {
        string[] hints = { "head", "kulak", "bud", "airpod", "ear", "g733", "gk50", "wh-", "wf-", "kulaklık" };
        return hints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase));
    }
}
