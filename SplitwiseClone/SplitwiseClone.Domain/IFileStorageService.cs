namespace SplitwiseClone.Domain;

public sealed record StoredObjectResult(
    string Key,
    string ContentType,
    string PresignedUrl,
    DateTimeOffset ExpiresAt);

public sealed record PresignedUrlResult(
    string Url,
    DateTimeOffset ExpiresAt);

public interface IFileStorageService
{
    Task<StoredObjectResult> UploadReceiptAsync(
        string objectKey,
        Stream content,
        string contentType,
        string originalFileName,
        TimeSpan urlLifetime,
        CancellationToken cancellationToken = default);

    Task<PresignedUrlResult> GetPresignedGetUrlAsync(
        string objectKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default);

    Task<PresignedUrlResult> GetPresignedPutUrlAsync(
        string objectKey,
        string contentType,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default);

    Task DeleteObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default);
}