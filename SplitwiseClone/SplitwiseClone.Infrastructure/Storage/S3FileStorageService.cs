using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using SplitwiseClone.Domain;
using SplitwiseClone.Infrastructure.Exceptions;

namespace SplitwiseClone.Infrastructure.Storage;

public sealed class S3FileStorageService : IFileStorageService, IDisposable
{
    private readonly StorageOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IAmazonS3 _s3Client;
    private bool _disposed;

    public S3FileStorageService(
        IOptions<StorageOptions> options,
        TimeProvider timeProvider)
        : this(options, timeProvider, CreateClient(options.Value))
    {
    }

    internal S3FileStorageService(
        IOptions<StorageOptions> options,
        TimeProvider timeProvider,
        IAmazonS3 s3Client)
    {
        _options = options.Value ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
    }

    public async Task<StoredObjectResult> UploadReceiptAsync(
        string objectKey,
        Stream content,
        string contentType,
        string originalFileName,
        TimeSpan urlLifetime,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        try
        {
            var putRequest = new PutObjectRequest
            {
                BucketName = _options.BucketName,
                Key = objectKey,
                InputStream = content,
                ContentType = contentType,
                AutoCloseStream = false
            };

            putRequest.Metadata["original-filename"] = Uri.EscapeDataString(originalFileName);

            await _s3Client.PutObjectAsync(putRequest, cancellationToken);

            var presigned = await GetPresignedGetUrlAsync(objectKey, urlLifetime, cancellationToken);

            return new StoredObjectResult(
                Key: objectKey,
                ContentType: contentType,
                PresignedUrl: presigned.Url,
                ExpiresAt: presigned.ExpiresAt);
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new StorageUnavailableException($"Failed to upload receipt '{objectKey}' to storage.", ex);
        }
    }

    public Task<PresignedUrlResult> GetPresignedGetUrlAsync(
        string objectKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        try
        {
            var effectiveLifetime = lifetime > TimeSpan.Zero
                ? lifetime
                : TimeSpan.FromMinutes(Math.Max(1, _options.PresignedUrlExpirationMinutes));

            var expiresAt = _timeProvider.GetUtcNow().Add(effectiveLifetime);

            var urlRequest = new GetPreSignedUrlRequest
            {
                BucketName = _options.BucketName,
                Key = objectKey,
                Verb = HttpVerb.GET,
                Expires = expiresAt.UtcDateTime
            };

            var url = _s3Client.GetPreSignedURL(urlRequest);
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new StorageUnavailableException($"Failed to generate presigned URL for '{objectKey}'.");
            }

            return Task.FromResult(new PresignedUrlResult(Url: url, ExpiresAt: expiresAt));
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new StorageUnavailableException($"Failed to generate presigned URL for '{objectKey}'.", ex);
        }
    }

    public Task<PresignedUrlResult> GetPresignedPutUrlAsync(
        string objectKey,
        string contentType,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        try
        {
            var effectiveLifetime = lifetime > TimeSpan.Zero
                ? lifetime
                : TimeSpan.FromMinutes(5);

            var expiresAt = _timeProvider.GetUtcNow().Add(effectiveLifetime);

            var urlRequest = new GetPreSignedUrlRequest
            {
                BucketName = _options.BucketName,
                Key = objectKey,
                Verb = HttpVerb.PUT,
                ContentType = contentType,
                Expires = expiresAt.UtcDateTime
            };

            var url = _s3Client.GetPreSignedURL(urlRequest);
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new StorageUnavailableException($"Failed to generate presigned PUT URL for '{objectKey}'.");
            }

            return Task.FromResult(new PresignedUrlResult(Url: url, ExpiresAt: expiresAt));
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new StorageUnavailableException($"Failed to generate presigned PUT URL for '{objectKey}'.", ex);
        }
    }

    public async Task DeleteObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        try
        {
            var deleteRequest = new DeleteObjectRequest
            {
                BucketName = _options.BucketName,
                Key = objectKey
            };

            await _s3Client.DeleteObjectAsync(deleteRequest, cancellationToken);
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new StorageUnavailableException($"Failed to delete object '{objectKey}' from storage.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _s3Client.Dispose();
        _disposed = true;
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.BucketName) ||
            string.IsNullOrWhiteSpace(_options.AccessKeyId) ||
            string.IsNullOrWhiteSpace(_options.SecretAccessKey))
        {
            throw new StorageUnavailableException(
                "Storage configuration is incomplete (BucketName, AccessKeyId, or SecretAccessKey is missing).");
        }
    }

    private static IAmazonS3 CreateClient(StorageOptions options)
    {
        var accessKey = string.IsNullOrWhiteSpace(options.AccessKeyId)
            ? "missing-access-key"
            : options.AccessKeyId.Trim();
        var secretKey = string.IsNullOrWhiteSpace(options.SecretAccessKey)
            ? "missing-secret-key"
            : options.SecretAccessKey.Trim();

        var credentials = new BasicAWSCredentials(accessKey, secretKey);
        var config = new AmazonS3Config
        {
            ForcePathStyle = true,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            config.ServiceURL = options.ServiceUrl.Trim();
        }

        if (!string.IsNullOrWhiteSpace(options.Region))
        {
            var region = options.Region.Trim();
            config.AuthenticationRegion = region;
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }
        else if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            config.AuthenticationRegion = "us-east-1";
            config.RegionEndpoint = RegionEndpoint.USEast1;
        }

        return new AmazonS3Client(credentials, config);
    }
}