using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinDock.Models;

namespace WinDock.Services;

public sealed class WeatherService : IWeatherService, IDisposable
{
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(6)
    };

    private readonly object _syncLock = new();
    private readonly System.Threading.Timer? _refreshTimer;
    private WeatherStatus _currentStatus = new();
    private bool _isRefreshing;
    private bool _disposed;

    public event EventHandler<WeatherStatus>? WeatherUpdated;

    static WeatherService()
    {
        try
        {
            HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WinDock/1.0 (Windows NT 10.0; Win64; x64)");
        }
        catch
        {
            // Ignore header parsing failure
        }
    }

    public WeatherService(TimeSpan? refreshInterval = null)
    {
        var interval = refreshInterval ?? TimeSpan.FromMinutes(20);

        // Immediate initial query in background to avoid blocking constructor/startup
        Task.Run(async () =>
        {
            await Task.Delay(1500).ConfigureAwait(false);
            await RefreshWeatherAsync().ConfigureAwait(false);
        });

        _refreshTimer = new System.Threading.Timer(async _ =>
        {
            await RefreshWeatherAsync().ConfigureAwait(false);
        }, null, interval, interval);
    }

    public WeatherStatus GetStatus()
    {
        lock (_syncLock)
        {
            return _currentStatus;
        }
    }

    public async Task<WeatherStatus> RefreshWeatherAsync()
    {
        if (_disposed)
        {
            lock (_syncLock) return _currentStatus;
        }

        lock (_syncLock)
        {
            if (_isRefreshing) return _currentStatus;
            _isRefreshing = true;
        }

        try
        {
            using var response = await HttpClient.GetAsync("https://wttr.in/?format=j1").ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("current_condition", out var ccArray) && ccArray.GetArrayLength() > 0)
                {
                    var cc = ccArray[0];

                    double tempC = 24.0;
                    if (cc.TryGetProperty("temp_C", out var tempProp) &&
                        double.TryParse(tempProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedTemp))
                    {
                        tempC = parsedTemp;
                    }

                    string codeStr = cc.TryGetProperty("weatherCode", out var codeProp) ? codeProp.GetString() ?? "" : "";
                    string descStr = "";
                    if (cc.TryGetProperty("weatherDesc", out var descArray) && descArray.GetArrayLength() > 0)
                    {
                        descStr = descArray[0].TryGetProperty("value", out var valProp) ? valProp.GetString() ?? "" : "";
                    }

                    string cityName = "São Paulo";
                    if (root.TryGetProperty("nearest_area", out var areaArray) && areaArray.GetArrayLength() > 0)
                    {
                        var area = areaArray[0];
                        if (area.TryGetProperty("areaName", out var nameArray) && nameArray.GetArrayLength() > 0)
                        {
                            cityName = nameArray[0].TryGetProperty("value", out var nVal) ? nVal.GetString() ?? cityName : cityName;
                        }
                    }

                    var (condition, icon) = MapWeather(codeStr, descStr);

                    var newStatus = new WeatherStatus
                    {
                        TemperatureC = tempC,
                        ConditionText = condition,
                        CityName = cityName,
                        WeatherIconKind = icon,
                        LastUpdated = DateTime.Now,
                        IsSuccess = true
                    };

                    lock (_syncLock)
                    {
                        _currentStatus = newStatus;
                    }

                    WeatherUpdated?.Invoke(this, newStatus);
                    return newStatus;
                }
            }
        }
        catch
        {
            // Resilient fallback: preserve previous status or soft defaults without throwing
        }
        finally
        {
            lock (_syncLock)
            {
                _isRefreshing = false;
            }
        }

        lock (_syncLock)
        {
            return _currentStatus;
        }
    }

    private static (string ConditionText, string WeatherIconKind) MapWeather(string? codeStr, string? desc)
    {
        int code = 0;
        if (!string.IsNullOrEmpty(codeStr) && int.TryParse(codeStr, out int parsed))
        {
            code = parsed;
        }

        string rawDesc = (desc ?? string.Empty).ToLowerInvariant();

        switch (code)
        {
            case 113:
                return ("Ensolarado", "sun");
            case 116:
                return ("Parcialmente Nublado", "cloud-sun");
            case 119:
                return ("Nublado", "cloud");
            case 122:
                return ("Encoberto", "cloud");
            case 143:
            case 248:
            case 260:
                return ("Nevoeiro", "cloud-fog");
            case 176:
            case 263:
            case 266:
            case 281:
            case 284:
            case 293:
            case 296:
                return ("Chuva Fraca", "cloud-rain");
            case 299:
            case 302:
            case 305:
            case 308:
            case 311:
            case 314:
            case 353:
            case 356:
            case 359:
                return ("Chuva", "cloud-rain");
            case 200:
            case 386:
            case 389:
            case 392:
            case 395:
                return ("Tempestade", "phone-off");
            case 179:
            case 182:
            case 227:
            case 230:
            case 317:
            case 320:
            case 323:
            case 326:
            case 329:
            case 332:
            case 335:
            case 338:
            case 350:
            case 362:
            case 365:
            case 368:
            case 371:
            case 374:
            case 377:
                return ("Neve", "cloud-snow");
        }

        if (rawDesc.Contains("thunder") || rawDesc.Contains("tempest"))
            return ("Tempestade", "phone-off");
        if (rawDesc.Contains("drizzle") || rawDesc.Contains("light rain"))
            return ("Chuva Fraca", "cloud-rain");
        if (rawDesc.Contains("rain") || rawDesc.Contains("chuva") || rawDesc.Contains("shower"))
            return ("Chuva", "cloud-rain");
        if (rawDesc.Contains("snow") || rawDesc.Contains("neve") || rawDesc.Contains("ice") || rawDesc.Contains("blizzard"))
            return ("Neve", "cloud-snow");
        if (rawDesc.Contains("fog") || rawDesc.Contains("mist") || rawDesc.Contains("nevoeiro") || rawDesc.Contains("neblina"))
            return ("Nevoeiro", "cloud-fog");
        if (rawDesc.Contains("cloud") || rawDesc.Contains("nublado") || rawDesc.Contains("overcast"))
            return ("Nublado", "cloud");
        if (rawDesc.Contains("sun") || rawDesc.Contains("clear") || rawDesc.Contains("ensolarado") || rawDesc.Contains("limpo"))
            return ("Ensolarado", "sun");

        return ("Ensolarado", "sun");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refreshTimer?.Dispose();
    }
}
