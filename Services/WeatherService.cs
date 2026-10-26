using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Devices.Geolocation;

namespace TopDock.Services;

/// <summary>
/// Anlık hava durumu: konum Windows konum servisinden (veya ayarlardaki şehirden), veri Open-Meteo'dan (ücretsiz, anahtarsız).
/// Gizlilik için koordinatlar ~1 km hassasiyete yuvarlanarak gönderilir.
/// </summary>
public sealed class WeatherService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    (double Lat, double Lon)? _location;
    string? _locationKey;
    DateTime _lastAttemptUtc = DateTime.MinValue;
    bool _busy;

    public double? Temperature { get; private set; }
    public int? Code { get; private set; }
    public bool IsDay { get; private set; } = true;
    public string? City { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    public async void Refresh(TimeSpan minInterval, string? cityOverride)
    {
        if (_busy || DateTime.UtcNow - _lastAttemptUtc < minInterval) return;
        _busy = true;
        _lastAttemptUtc = DateTime.UtcNow;
        try
        {
            var location = await ResolveLocationAsync(cityOverride);
            if (location == null)
            {
                Error ??= "Konum bulunamadı";
                return;
            }

            string url = string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:0.00}&longitude={1:0.00}&current=temperature_2m,weather_code,is_day&timezone=auto",
                location.Value.Lat, location.Value.Lon);

            using var json = JsonDocument.Parse(await Http.GetStringAsync(url));
            var current = json.RootElement.GetProperty("current");
            Temperature = current.GetProperty("temperature_2m").GetDouble();
            Code = current.GetProperty("weather_code").GetInt32();
            IsDay = !current.TryGetProperty("is_day", out var day) || day.GetInt32() == 1;
            Error = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error = "Bağlanılamadı";
        }
        catch (Exception ex)
        {
            Error = "Okunamadı";
            App.Log(ex);
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    async Task<(double Lat, double Lon)?> ResolveLocationAsync(string? city)
    {
        string key = string.IsNullOrWhiteSpace(city) ? "@gps" : city.Trim();
        if (_location != null && _locationKey == key) return _location;

        _location = key == "@gps" ? await FromWindowsLocationAsync() : await FromCityNameAsync(key);
        _locationKey = _location != null ? key : null;
        return _location;
    }

    async Task<(double, double)?> FromWindowsLocationAsync()
    {
        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
            {
                Error = "Konum izni kapalı";
                return null;
            }
            var position = await new Geolocator().GetGeopositionAsync(TimeSpan.FromHours(1), TimeSpan.FromSeconds(10));
            City = null;
            var point = position.Coordinate.Point.Position;
            return (point.Latitude, point.Longitude);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Error = "Konum bulunamadı";
            return null;
        }
    }

    async Task<(double, double)?> FromCityNameAsync(string city)
    {
        string url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=tr";
        using var json = JsonDocument.Parse(await Http.GetStringAsync(url));
        if (!json.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
        {
            Error = $"“{city}” bulunamadı";
            return null;
        }
        var first = results[0];
        City = first.TryGetProperty("name", out var name) ? name.GetString() : city;
        return (first.GetProperty("latitude").GetDouble(), first.GetProperty("longitude").GetDouble());
    }

    /// <summary>WMO hava kodu → (sembol, açıklama).</summary>
    public static (string Glyph, string Text) Describe(int code, bool isDay) => code switch
    {
        0 => (isDay ? "☀" : "☾", "Açık"),
        1 or 2 => (isDay ? "⛅" : "☁", "Parçalı bulut"),
        3 => ("☁", "Kapalı"),
        45 or 48 => ("🌫", "Sisli"),
        >= 51 and <= 57 => ("🌧", "Çisenti"),
        >= 61 and <= 67 or >= 80 and <= 82 => ("🌧", "Yağmurlu"),
        >= 71 and <= 77 or 85 or 86 => ("❄", "Karlı"),
        >= 95 => ("⛈", "Fırtına"),
        _ => ("☁", "Bulutlu"),
    };
}
