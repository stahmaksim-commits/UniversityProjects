using System.Text;
using Moq;
using SplitwiseClone.Application;
using SplitwiseClone.Application.Receipts;
using SplitwiseClone.Domain;

namespace SplitwiseClone.Tests;

public sealed class ReceiptServiceTests
{
    private readonly Mock<IRepository<Expense>> _expenseRepositoryMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<IFileStorageService> _fileStorageMock = new();
    private readonly ReceiptFileValidator _validator = new();

    private ReceiptService CreateService(Func<Guid, CancellationToken, Task<Expense?>>? expenseLoader = null) =>
        new(
            _expenseRepositoryMock.Object,
            _unitOfWorkMock.Object,
            _fileStorageMock.Object,
            _validator,
            expenseLoader);

    private static byte[] CreateValidJpegBytes() =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. Encoding.ASCII.GetBytes("JFIF")];

    [Fact]
    public async Task UploadOrReplaceReceiptAsync_ExpenseNotFound_ThrowsNotFoundException()
    {
        var service = CreateService((_, _) => Task.FromResult<Expense?>(null));
        byte[] jpeg = CreateValidJpegBytes();
        using var stream = new MemoryStream(jpeg);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.UploadOrReplaceReceiptAsync(
                Guid.NewGuid(),
                Guid.NewGuid(),
                stream,
                jpeg.Length,
                "receipt.jpg"));
    }

    [Fact]
    public async Task UploadOrReplaceReceiptAsync_UserIsNotCreator_ThrowsForbiddenException()
    {
        var creatorId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = creatorId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        byte[] jpeg = CreateValidJpegBytes();
        using var stream = new MemoryStream(jpeg);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.UploadOrReplaceReceiptAsync(
                expense.Id,
                otherUserId,
                stream,
                jpeg.Length,
                "receipt.jpg"));
    }

    [Fact]
    public async Task UploadOrReplaceReceiptAsync_InvalidFile_ThrowsBadRequestAndDoesNotCallStorage()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        byte[] invalidBytes = "definitely not an image"u8.ToArray();
        using var stream = new MemoryStream(invalidBytes);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.UploadOrReplaceReceiptAsync(
                expense.Id,
                userId,
                stream,
                invalidBytes.Length,
                "fake.jpg"));

        _fileStorageMock.Verify(
            s => s.UploadReceiptAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task UploadOrReplaceReceiptAsync_ValidFile_UploadsSavesAndReturnsResponse()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        byte[] jpeg = CreateValidJpegBytes();
        using var stream = new MemoryStream(jpeg);

        string? uploadedKey = null;
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        _fileStorageMock
            .Setup(s => s.UploadReceiptAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                "image/jpeg",
                "my_receipt.jpg",
                ReceiptService.DefaultPresignedUrlLifetime,
                It.IsAny<CancellationToken>()))
            .Callback<string, Stream, string, string, TimeSpan, CancellationToken>(
                (key, _, _, _, _, _) => uploadedKey = key)
            .ReturnsAsync((string key, Stream _, string ct, string name, TimeSpan _, CancellationToken _) =>
                new StoredObjectResult(key, ct, name, expiresAt));

        _unitOfWorkMock
            .Setup(u => u.SaveChangesAsync())
            .ReturnsAsync(1);

        var response = await service.UploadOrReplaceReceiptAsync(
            expense.Id,
            userId,
            stream,
            jpeg.Length,
            "my receipt.jpg");

        Assert.NotNull(uploadedKey);
        Assert.StartsWith($"receipts/{expense.Id}/", uploadedKey);
        Assert.EndsWith(".jpg", uploadedKey);
        Assert.Equal(expense.Id, response.ExpenseId);
        Assert.True(response.HasReceipt);
        Assert.Equal("image/jpeg", response.ReceiptContentType);
        Assert.Equal("my_receipt.jpg", response.ReceiptOriginalFileName);
        Assert.Equal(uploadedKey, expense.ReceiptKey);
        _expenseRepositoryMock.Verify(r => r.Update(expense), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task UploadOrReplaceReceiptAsync_ExistingReceipt_ReplacesKeyAndMetadata()
    {
        var userId = Guid.NewGuid();
        const string oldKey = "receipts/existing/old.png";
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = userId,
            ReceiptKey = oldKey,
            ReceiptContentType = "image/png",
            ReceiptOriginalFileName = "old.png"
        };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        byte[] jpeg = CreateValidJpegBytes();
        using var stream = new MemoryStream(jpeg);
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        _fileStorageMock
            .Setup(s => s.UploadReceiptAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                "image/jpeg",
                "new_receipt.jpg",
                ReceiptService.DefaultPresignedUrlLifetime,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Stream _, string ct, string name, TimeSpan _, CancellationToken _) =>
                new StoredObjectResult(key, ct, name, expiresAt));

        _unitOfWorkMock
            .Setup(u => u.SaveChangesAsync())
            .ReturnsAsync(1);

        var response = await service.UploadOrReplaceReceiptAsync(
            expense.Id,
            userId,
            stream,
            jpeg.Length,
            "new receipt.jpg");

        Assert.NotNull(expense.ReceiptKey);
        Assert.NotEqual(oldKey, expense.ReceiptKey);
        Assert.StartsWith($"receipts/{expense.Id}/", expense.ReceiptKey);
        Assert.Equal("image/jpeg", expense.ReceiptContentType);
        Assert.Equal("new_receipt.jpg", expense.ReceiptOriginalFileName);
        Assert.Equal("new_receipt.jpg", response.ReceiptOriginalFileName);
        _expenseRepositoryMock.Verify(r => r.Update(expense), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task UploadOrReplaceReceiptAsync_SaveChangesFails_CompensatesByDeletingUploadedObject()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        byte[] jpeg = CreateValidJpegBytes();
        using var stream = new MemoryStream(jpeg);
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        _fileStorageMock
            .Setup(s => s.UploadReceiptAsync(
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Stream _, string ct, string name, TimeSpan _, CancellationToken _) =>
                new StoredObjectResult(key, ct, name, expiresAt));

        _unitOfWorkMock
            .Setup(u => u.SaveChangesAsync())
            .ThrowsAsync(new InvalidOperationException("DB error"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UploadOrReplaceReceiptAsync(
                expense.Id,
                userId,
                stream,
                jpeg.Length,
                "receipt.jpg"));

        _fileStorageMock.Verify(
            s => s.DeleteObjectAsync(
                It.Is<string>(k => k.StartsWith($"receipts/{expense.Id}/")),
                CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task GetReceiptUrlAsync_WhenReceiptMissing_ThrowsNotFoundException()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId, ReceiptKey = null };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.GetReceiptUrlAsync(expense.Id, userId));
    }

    [Fact]
    public async Task GetReceiptUrlAsync_UserIsNotCreator_ThrowsForbiddenException()
    {
        var creatorId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = creatorId,
            ReceiptKey = "receipts/test/abc.jpg"
        };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.GetReceiptUrlAsync(expense.Id, otherUserId));

        _fileStorageMock.Verify(
            s => s.GetPresignedGetUrlAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetReceiptUrlAsync_WhenReceiptExists_ReturnsPresignedUrlResponse()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = userId,
            ReceiptKey = "receipts/test/abc.jpg"
        };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        _fileStorageMock
            .Setup(s => s.GetPresignedGetUrlAsync(
                expense.ReceiptKey,
                ReceiptService.DefaultPresignedUrlLifetime,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PresignedUrlResult("https://example.test/signed-url", expiresAt));

        var result = await service.GetReceiptUrlAsync(expense.Id, userId);

        Assert.Equal(expense.Id, result.ExpenseId);
        Assert.Equal("https://example.test/signed-url", result.PresignedUrl);
        Assert.Equal(expiresAt, result.ExpiresAt);
    }

    [Fact]
    public async Task DeleteReceiptAsync_UserIsNotCreator_ThrowsForbiddenException()
    {
        var creatorId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = creatorId,
            ReceiptKey = "receipts/test/abc.jpg"
        };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.DeleteReceiptAsync(expense.Id, otherUserId));

        _fileStorageMock.Verify(
            s => s.DeleteObjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task DeleteReceiptAsync_WhenReceiptExists_DeletesObjectAndClearsFields()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = userId,
            ReceiptKey = "receipts/test/to-delete.png",
            ReceiptContentType = "image/png",
            ReceiptOriginalFileName = "to-delete.png"
        };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        _unitOfWorkMock
            .Setup(u => u.SaveChangesAsync())
            .ReturnsAsync(1);

        await service.DeleteReceiptAsync(expense.Id, userId);

        _fileStorageMock.Verify(
            s => s.DeleteObjectAsync("receipts/test/to-delete.png", It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.Null(expense.ReceiptKey);
        Assert.Null(expense.ReceiptContentType);
        Assert.Null(expense.ReceiptOriginalFileName);
        _expenseRepositoryMock.Verify(r => r.Update(expense), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task CreateUploadUrlAsync_ValidRequest_ReturnsPutUrlForExpenseKey()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(5);

        string? requestedKey = null;
        _fileStorageMock
            .Setup(s => s.GetPresignedPutUrlAsync(
                It.IsAny<string>(),
                "image/png",
                ReceiptService.DirectUploadUrlLifetime,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, TimeSpan, CancellationToken>((key, _, _, _) => requestedKey = key)
            .ReturnsAsync(new PresignedUrlResult("https://storage.test/put-url", expiresAt));

        var response = await service.CreateUploadUrlAsync(
            expense.Id,
            userId,
            new CreateReceiptUploadUrlRequest("image/png", 1024, "check.png"));

        Assert.Equal(expense.Id, response.ExpenseId);
        Assert.NotNull(requestedKey);
        Assert.Equal(requestedKey, response.ObjectKey);
        Assert.StartsWith($"receipts/{expense.Id}/", response.ObjectKey);
        Assert.EndsWith(".png", response.ObjectKey);
        Assert.Equal("image/png", response.ContentType);
        Assert.Equal("https://storage.test/put-url", response.UploadUrl);
        Assert.Equal(expiresAt, response.ExpiresAt);
    }

    [Fact]
    public async Task CreateUploadUrlAsync_InvalidContentTypeOrTooLarge_ThrowsBadRequest()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.CreateUploadUrlAsync(
                expense.Id,
                userId,
                new CreateReceiptUploadUrlRequest("application/pdf", 500, "doc.pdf")));

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.CreateUploadUrlAsync(
                expense.Id,
                userId,
                new CreateReceiptUploadUrlRequest("image/jpeg", 6L * 1024 * 1024, "huge.jpg")));

        _fileStorageMock.Verify(
            s => s.GetPresignedPutUrlAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ConfirmUploadAsync_ValidKey_SavesMetadataDeletesPreviousAndReturnsGetUrl()
    {
        var userId = Guid.NewGuid();
        const string oldKey = "receipts/other/old.jpg";
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            CreatedByUserId = userId,
            ReceiptKey = oldKey,
            ReceiptContentType = "image/jpeg",
            ReceiptOriginalFileName = "old.jpg"
        };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));
        var validKey = $"receipts/{expense.Id}/{Guid.NewGuid():N}.webp";
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        _unitOfWorkMock.Setup(u => u.SaveChangesAsync()).ReturnsAsync(1);
        _fileStorageMock
            .Setup(s => s.GetPresignedGetUrlAsync(
                validKey,
                ReceiptService.DefaultPresignedUrlLifetime,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PresignedUrlResult("https://storage.test/get-url", expiresAt));

        var response = await service.ConfirmUploadAsync(
            expense.Id,
            userId,
            new ConfirmReceiptUploadRequest(validKey, "image/webp", "folder/receipt.webp"));

        Assert.Equal(validKey, expense.ReceiptKey);
        Assert.Equal("image/webp", expense.ReceiptContentType);
        Assert.Equal("receipt.webp", expense.ReceiptOriginalFileName);
        Assert.Equal("https://storage.test/get-url", response.PresignedUrl);
        Assert.Equal(expiresAt, response.ExpiresAt);
        _fileStorageMock.Verify(
            s => s.DeleteObjectAsync(oldKey, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ConfirmUploadAsync_KeyForDifferentExpense_ThrowsBadRequest()
    {
        var userId = Guid.NewGuid();
        var expense = new Expense { Id = Guid.NewGuid(), CreatedByUserId = userId };
        var service = CreateService((_, _) => Task.FromResult<Expense?>(expense));
        var foreignKey = $"receipts/{Guid.NewGuid()}/{Guid.NewGuid():N}.png";

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.ConfirmUploadAsync(
                expense.Id,
                userId,
                new ConfirmReceiptUploadRequest(foreignKey, "image/png", "check.png")));

        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(), Times.Never);
    }
}