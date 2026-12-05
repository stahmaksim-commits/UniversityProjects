using System.Text.Json.Serialization;

namespace SplitwiseClone.Infrastructure.Services;

public class NbuRateResponse
{
    [JsonPropertyName("r030")]
    public int R030 { get; set; }

    [JsonPropertyName("txt")]
    public string Txt { get; set; } = string.Empty;

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("cc")]
    public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("exchangedate")]
    public string ExchangeDate { get; set; } = string.Empty;
}