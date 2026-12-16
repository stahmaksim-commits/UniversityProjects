namespace SplitwiseClone.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string ServiceUrl { get; init; } = string.Empty;
    public string Region { get; init; } = string.Empty;
    public string BucketName { get; init; } = string.Empty;
    public string AccessKeyId { get; init; } = string.Empty;
    public string SecretAccessKey { get; init; } = string.Empty;
    public int PresignedUrlExpirationMinutes { get; init; } = 15;
    public long MaxFileSizeBytes { get; init; } = 5 * 1024 * 1024;
}
