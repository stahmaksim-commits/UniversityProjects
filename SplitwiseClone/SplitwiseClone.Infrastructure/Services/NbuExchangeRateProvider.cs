using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using SplitwiseClone.Application.Services;
using SplitwiseClone.Infrastructure.Exceptions;

namespace SplitwiseClone.Infrastructure.Services;

public class NbuExchangeRateProvider : IExchangeRateProvider
{
    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;

    public NbuExchangeRateProvider(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    public async Task<decimal> GetRateToUahAsync(string currencyCode, DateOnly date, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            throw new ArgumentException("Код валюти не може бути порожнім.");
        }

        if (date == default)
        {
            throw new ArgumentException("Вказана невалідна дата.");
        }

        var normalizedCurrency = currencyCode.Trim().ToUpperInvariant();

        // Для UAH у НБУ не ходимо
        if (normalizedCurrency == "UAH")
        {
            return 1m;
        }

        // Визначаємо сьогоднішню дату за Києвом
        var todayKyiv = GetTodayKyiv();
        var effectiveDate = date > todayKyiv ? todayKyiv : date;

        var cacheKey = $"nbu_rate_{normalizedCurrency}_{effectiveDate:yyyyMMdd}";

        if (_cache.TryGetValue(cacheKey, out decimal cachedRate))
        {
            return cachedRate;
        }

        var url = $"NBUStatService/v1/statdirectory/exchange?valcode={normalizedCurrency}&date={effectiveDate:yyyyMMdd}&json";

        try
        {
            var response = await _httpClient.GetFromJsonAsync<List<NbuRateResponse>>(url, cancellationToken);

            if (response == null || response.Count == 0)
            {
                throw new ArgumentException($"Курс для валюти '{normalizedCurrency}' на дату {effectiveDate:yyyy-MM-dd} не знайдено.");
            }

            var rate = response[0].Rate;

            var cacheOptions = new MemoryCacheEntryOptions();
            if (effectiveDate < todayKyiv)
            {
                cacheOptions.AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(30);
            }
            else
            {
                cacheOptions.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            }

            _cache.Set(cacheKey, rate, cacheOptions);

            return rate;
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new NbuServiceUnavailableException("Сервіс курсів НБУ тимчасово недоступний.", ex);
        }
    }

    private static DateOnly GetTodayKyiv()
    {
        TimeZoneInfo kyivZone;
        try
        {
            kyivZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
        }
        catch (TimeZoneNotFoundException)
        {
            kyivZone = TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");
        }

        var kyivNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, kyivZone);
        return DateOnly.FromDateTime(kyivNow);
    }
}