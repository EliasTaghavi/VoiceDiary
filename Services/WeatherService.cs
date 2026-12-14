using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VoiceDiary.Services;

public record WeatherPlace(string City, double Latitude, double Longitude);
public record WeatherSnapshot(WeatherPlace Place, string Icon, string Text, DateTimeOffset Received);

public static class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<WeatherPlace> ResolveAsync(string city, CancellationToken token)
    {
        var auto = city.Length == 0;
        var url = auto ? "https://ipwho.is/?fields=success,city,latitude,longitude"
            : "https://geocoding-api.open-meteo.com/v1/search?count=1&language=fa&name=" + Uri.EscapeDataString(city);
        using var location = JsonDocument.Parse(await Http.GetStringAsync(url, token));
        var place = auto ? location.RootElement : location.RootElement.GetProperty("results")[0];
        var name = place.GetProperty(auto ? "city" : "name").GetString();
        var lat = place.GetProperty("latitude").GetDouble();
        var lon = place.GetProperty("longitude").GetDouble();
        return new WeatherPlace(name!, Math.Round(lat, 1), Math.Round(lon, 1));
    }

    public static async Task<WeatherSnapshot> ReadAsync(WeatherPlace place, CancellationToken token)
    {
        var (name, lat, lon) = place;
        var forecast = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat:F1}&longitude={lon:F1}&current=temperature_2m,weather_code,is_day");
        using var response = JsonDocument.Parse(await Http.GetStringAsync(forecast, token));
        var now = response.RootElement.GetProperty("current");
        var day = now.GetProperty("is_day").GetInt32() == 1;
        var (icon, label) = now.GetProperty("weather_code").GetInt32() switch
        {
            0 => day ? ("☀️", "آفتابی") : ("🌙", "صاف"),
            1 or 2 => (day ? "🌤️" : "☁️", "نیمه‌ابری"),
            3 => ("☁️", "ابری"),
            45 or 48 => ("🌫️", "مه‌آلود"),
            >= 95 => ("⛈️", "رعدوبرق"),
            >= 71 and <= 77 or 85 or 86 => ("❄️", "برفی"),
            _ => ("🌧️", "بارانی")
        };
        return new WeatherSnapshot(place, icon, $"{now.GetProperty("temperature_2m").GetDouble():0}°C\n{name}، {label}", DateTimeOffset.UtcNow);
    }
}
