using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Moq;
using SplitwiseClone.Domain;
using SplitwiseClone.Infrastructure.Exceptions;
using SplitwiseClone.Infrastructure.Storage;

namespace SplitwiseClone.Tests;

public sealed class S3FileStorageServiceTests
{
    private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private readonly Mock<IAmazonS3> _s3Mock = new();
    private readonly ManualTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero));

    private static StorageOptions CreateValidOptions(int expirationMinutes = 15) => new()
    {
        ServiceUrl = "https://example.r2.cloudflarestorage.com",
        Region = "auto",
        BucketName = "test-receipts-bucket",
        AccessKeyId = "test-access-key",
        SecretAccessKey = "test-secret-key",
        PresignedUrlExpirationMinutes = expirationMinutes
    };

    private S3FileStorageService CreateService(StorageOptions? options = null) =>
        new(
            Microsoft.Extensions.Options.Options.Create(options ?? CreateValidOptions()),
            _timeProvider,
            _s3Mock.Object);

    [Fact]
    public async Task UploadReceiptAsync_ValidInput_PutsObjectWithMetadataAndReturnsPresignedUrl()
    {
        var service = CreateService();
        byte[] payload = "fake-jpeg-content"u8.ToArray();
        using var stream = new MemoryStream(payload);

        PutObjectRequest? capturedRequest = null;
        GetPreSignedUrlRequest? capturedUrlRequest = null;

        _s3Mock
            .Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK });

        _s3Mock
            .Setup(s => s.GetPreSignedURL(It.IsAny<GetPreSignedUrlRequest>()))
            .Callback<GetPreSignedUrlRequest>(req => capturedUrlRequest = req)
            .Returns("https://storage.test/test-receipts-bucket/receipts/1/abc.jpg?sig=123");

        var lifetime = TimeSpan.FromMinutes(15);
        var expectedExpiresAt = _timeProvider.GetUtcNow().Add(lifetime);

        var result = await service.UploadReceiptAsync(
            objectKey: "receipts/1/abc.jpg",
            content: stream,
            contentType: "image/jpeg",
            originalFileName: "my receipt (1).jpg",
            urlLifetime: lifetime);

        Assert.NotNull(capturedRequest);
        Assert.Equal("test-receipts-bucket", capturedRequest.BucketName);
        Assert.Equal("receipts/1/abc.jpg", capturedRequest.Key);
        Assert.Equal("image/jpeg", capturedRequest.ContentType);
        Assert.False(capturedRequest.AutoCloseStream);
        Assert.Same(stream, capturedRequest.InputStream);
        Assert.Equal(Uri.EscapeDataString("my receipt (1).jpg"), capturedRequest.Metadata["original-filename"]);

        Assert.NotNull(capturedUrlRequest);
        Assert.Equal("test-receipts-bucket", capturedUrlRequest.BucketName);
        Assert.Equal("receipts/1/abc.jpg", capturedUrlRequest.Key);
        Assert.Equal(HttpVerb.GET, capturedUrlRequest.Verb);
        Assert.Equal(expectedExpiresAt.UtcDateTime, capturedUrlRequest.Expires);

        Assert.Equal("receipts/1/abc.jpg", result.Key);
        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal("https://storage.test/test-receipts-bucket/receipts/1/abc.jpg?sig=123", result.PresignedUrl);
        Assert.Equal(expectedExpiresAt, result.ExpiresAt);
    }

    [Fact]
    public async Task GetPresignedGetUrlAsync_UsesTimeProviderAndDefaultExpirationWhenLifetimeZero()
    {
        var service = CreateService(new StorageOptions
        {
            BucketName = "test-receipts-bucket",
            AccessKeyId = "test-access-key",
            SecretAccessKey = "test-secret-key",
            PresignedUrlExpirationMinutes = 15
        });

        GetPreSignedUrlRequest? capturedRequest = null;
        _s3Mock
            .Setup(s => s.GetPreSignedURL(It.IsAny<GetPreSignedUrlRequest>()))
            .Callback<GetPreSignedUrlRequest>(req => capturedRequest = req)
            .Returns("https://storage.test/signed");

        var firstResult = await service.GetPresignedGetUrlAsync("receipts/exp/file.png", TimeSpan.Zero);
        Assert.Equal(_timeProvider.GetUtcNow().AddMinutes(15), firstResult.ExpiresAt);
        Assert.Equal(firstResult.ExpiresAt.UtcDateTime, capturedRequest!.Expires);

        _timeProvider.Advance(TimeSpan.FromMinutes(10));

        var secondResult = await service.GetPresignedGetUrlAsync("receipts/exp/file.png", TimeSpan.Zero);
        Assert.Equal(firstResult.ExpiresAt.AddMinutes(10), secondResult.ExpiresAt);
        Assert.True(secondResult.ExpiresAt > firstResult.ExpiresAt);
    }

    [Fact]
    public async Task GetPresignedPutUrlAsync_ValidInput_GeneratesPutUrlWithContentTypeAndExpiration()
    {
        var service = CreateService();
        GetPreSignedUrlRequest? capturedRequest = null;

        _s3Mock
            .Setup(s => s.GetPreSignedURL(It.IsAny<GetPreSignedUrlRequest>()))
            .Callback<GetPreSignedUrlRequest>(req => capturedRequest = req)
            .Returns("https://storage.test/put-signed");

        var lifetime = TimeSpan.FromMinutes(5);
        var expectedExpiresAt = _timeProvider.GetUtcNow().Add(lifetime);

        var result = await service.GetPresignedPutUrlAsync(
            objectKey: "receipts/1/direct.png",
            contentType: "image/png",
            lifetime: lifetime);

        Assert.NotNull(capturedRequest);
        Assert.Equal("test-receipts-bucket", capturedRequest.BucketName);
        Assert.Equal("receipts/1/direct.png", capturedRequest.Key);
        Assert.Equal(HttpVerb.PUT, capturedRequest.Verb);
        Assert.Equal("image/png", capturedRequest.ContentType);
        Assert.Equal(expectedExpiresAt.UtcDateTime, capturedRequest.Expires);

        Assert.Equal("https://storage.test/put-signed", result.Url);
        Assert.Equal(expectedExpiresAt, result.ExpiresAt);
    }

    [Fact]
    public async Task DeleteObjectAsync_ValidKey_CallsDeleteObjectAsyncWithBucketAndKey()
    {
        var service = CreateService();
        DeleteObjectRequest? capturedRequest = null;

        _s3Mock
            .Setup(s => s.DeleteObjectAsync(It.IsAny<DeleteObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<DeleteObjectRequest, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(new DeleteObjectResponse { HttpStatusCode = HttpStatusCode.NoContent });

        await service.DeleteObjectAsync("receipts/exp/old.webp");

        Assert.NotNull(capturedRequest);
        Assert.Equal("test-receipts-bucket", capturedRequest.BucketName);
        Assert.Equal("receipts/exp/old.webp", capturedRequest.Key);
    }

    [Fact]
    public async Task UploadReceiptAsync_MissingConfiguration_ThrowsStorageUnavailableWithoutCallingS3()
    {
        var service = CreateService(new StorageOptions
        {
            BucketName = "",
            AccessKeyId = "",
            SecretAccessKey = ""
        });
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("data"));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.UploadReceiptAsync("receipts/1/a.jpg", stream, "image/jpeg", "a.jpg", TimeSpan.FromMinutes(15)));

        _s3Mock.Verify(
            s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task S3Operations_WhenClientThrows_ThrowStorageUnavailableException()
    {
        var service = CreateService();
        using var stream = new MemoryStream("abc"u8.ToArray());

        _s3Mock
            .Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("S3 down"));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.UploadReceiptAsync("receipts/1/a.jpg", stream, "image/jpeg", "a.jpg", TimeSpan.FromMinutes(15)));

        _s3Mock
            .Setup(s => s.GetPreSignedURL(It.IsAny<GetPreSignedUrlRequest>()))
            .Throws(new InvalidOperationException("Signing error"));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.GetPresignedGetUrlAsync("receipts/1/a.jpg", TimeSpan.FromMinutes(15)));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.GetPresignedPutUrlAsync("receipts/1/a.jpg", "image/jpeg", TimeSpan.FromMinutes(5)));

        _s3Mock
            .Setup(s => s.DeleteObjectAsync(It.IsAny<DeleteObjectRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("Delete error"));

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.DeleteObjectAsync("receipts/1/a.jpg"));
    }
}