namespace SplitwiseClone.Application.Services;

public interface IExchangeRateProvider
{
    Task<decimal> GetRateToUahAsync(string currencyCode, DateOnly date, CancellationToken cancellationToken = default);
}
