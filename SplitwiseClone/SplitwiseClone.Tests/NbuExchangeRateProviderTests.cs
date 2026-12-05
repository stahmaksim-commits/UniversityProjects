using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using SplitwiseClone.Infrastructure.Exceptions;
using SplitwiseClone.Infrastructure.Services;
using Xunit;

namespace SplitwiseClone.Tests;

public class NbuExchangeRateProviderTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public int CallCount { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(_handler(request));
        }
    }

    private static NbuExchangeRateProvider CreateProvider(
        StubHttpMessageHandler handler,
        out MemoryCache cache)
    {
        cache = new MemoryCache(new MemoryCacheOptions());
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://bank.gov.ua/")
        };
        return new NbuExchangeRateProvider(client, cache);
    }

    [Fact]
    public async Task GetRateToUahAsync_Uah_ReturnsOneWithoutHttpCall()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = CreateProvider(handler, out var cache);
        using var _ = cache;

        var rate = await provider.GetRateToUahAsync("UAH", new DateOnly(2026, 12, 5));

        Assert.Equal(1m, rate);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetRateToUahAsync_ValidResponse_CachesRate()
    {
        var json = "[{\"r030\":840,\"txt\":\"Долар США\",\"rate\":41.25,\"cc\":\"USD\"}]";
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        var provider = CreateProvider(handler, out var cache);
        using var _ = cache;
        var date = new DateOnly(2026, 12, 5);

        var first = await provider.GetRateToUahAsync("USD", date);
        var second = await provider.GetRateToUahAsync("USD", date);

        Assert.Equal(41.25m, first);
        Assert.Equal(41.25m, second);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetRateToUahAsync_HttpFailure_ThrowsServiceUnavailable()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var provider = CreateProvider(handler, out var cache);
        using var _ = cache;

        await Assert.ThrowsAsync<NbuServiceUnavailableException>(() =>
            provider.GetRateToUahAsync("EUR", new DateOnly(2026, 12, 5)));
    }
}