using SplitwiseClone.Domain;

namespace SplitwiseClone.Application.Receipts;

public sealed class ReceiptService : IReceiptService
{
    public static readonly TimeSpan DefaultPresignedUrlLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DirectUploadUrlLifetime = TimeSpan.FromMinutes(5);
    private const long MaxDirectUploadBytes = 5L * 1024 * 1024;

    private static readonly Dictionary<string, string> AllowedContentTypesToExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp"
    };

    private readonly IRepository<Expense> _expenseRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFileStorageService _fileStorageService;
    private readonly ReceiptFileValidator _validator;
    private readonly Func<Guid, CancellationToken, Task<Expense?>>? _expenseLoader;

    public ReceiptService(
        IRepository<Expense> expenseRepository,
        IUnitOfWork unitOfWork,
        IFileStorageService fileStorageService,
        ReceiptFileValidator validator,
        Func<Guid, CancellationToken, Task<Expense?>>? expenseLoader = null)
    {
        _expenseRepository = expenseRepository;
        _unitOfWork = unitOfWork;
        _fileStorageService = fileStorageService;
        _validator = validator;
        _expenseLoader = expenseLoader;
    }

    public async Task<ReceiptUploadResponse> UploadOrReplaceReceiptAsync(
        Guid expenseId,
        Guid currentUserId,
        Stream content,
        long? declaredLength,
        string? rawFileName,
        CancellationToken cancellationToken = default)
    {
        var expense = await LoadExpenseAsync(expenseId, cancellationToken);
        if (expense is null)
        {
            throw new NotFoundException($"Expense '{expenseId}' was not found.");
        }

        EnsureUserHasAccess(expense, currentUserId);

        var validated = _validator.ValidateAndSanitize(content, declaredLength, rawFileName);

        var newKey = $"receipts/{expense.Id}/{Guid.NewGuid():N}{validated.Extension}";
        var previousKey = expense.ReceiptKey;

        var uploaded = await _fileStorageService.UploadReceiptAsync(
            objectKey: newKey,
            content: content,
            contentType: validated.CanonicalContentType,
            originalFileName: validated.SanitizedFileName,
            urlLifetime: DefaultPresignedUrlLifetime,
            cancellationToken: cancellationToken);

        expense.ReceiptKey = uploaded.Key;
        expense.ReceiptContentType = uploaded.ContentType;
        expense.ReceiptOriginalFileName = validated.SanitizedFileName;

        _expenseRepository.Update(expense);

        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch
        {
            try
            {
                await _fileStorageService.DeleteObjectAsync(newKey, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup on database save failure
            }

            throw;
        }

        if (!string.IsNullOrWhiteSpace(previousKey) &&
            !string.Equals(previousKey, newKey, StringComparison.Ordinal))
        {
            await _fileStorageService.DeleteObjectAsync(previousKey, cancellationToken);
        }

        return new ReceiptUploadResponse(
            ExpenseId: expense.Id,
            HasReceipt: expense.HasReceipt,
            ReceiptContentType: expense.ReceiptContentType!,
            ReceiptOriginalFileName: expense.ReceiptOriginalFileName!,
            PresignedUrl: uploaded.PresignedUrl,
            ExpiresAt: uploaded.ExpiresAt);
    }

    public async Task<ReceiptUrlResponse> GetReceiptUrlAsync(
        Guid expenseId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var expense = await LoadExpenseAsync(expenseId, cancellationToken);
        if (expense is null)
        {
            throw new NotFoundException($"Expense '{expenseId}' was not found.");
        }

        EnsureUserHasAccess(expense, currentUserId);

        if (string.IsNullOrWhiteSpace(expense.ReceiptKey))
        {
            throw new NotFoundException($"Expense '{expenseId}' does not have a receipt.");
        }

        var presigned = await _fileStorageService.GetPresignedGetUrlAsync(
            objectKey: expense.ReceiptKey,
            lifetime: DefaultPresignedUrlLifetime,
            cancellationToken: cancellationToken);

        return new ReceiptUrlResponse(
            ExpenseId: expense.Id,
            PresignedUrl: presigned.Url,
            ExpiresAt: presigned.ExpiresAt);
    }

    public async Task DeleteReceiptAsync(
        Guid expenseId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var expense = await LoadExpenseAsync(expenseId, cancellationToken);
        if (expense is null)
        {
            throw new NotFoundException($"Expense '{expenseId}' was not found.");
        }

        EnsureUserHasAccess(expense, currentUserId);

        if (string.IsNullOrWhiteSpace(expense.ReceiptKey))
        {
            throw new NotFoundException($"Expense '{expenseId}' does not have a receipt.");
        }

        var keyToDelete = expense.ReceiptKey;
        await _fileStorageService.DeleteObjectAsync(keyToDelete, cancellationToken);

        expense.ReceiptKey = null;
        expense.ReceiptContentType = null;
        expense.ReceiptOriginalFileName = null;

        _expenseRepository.Update(expense);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<ReceiptUploadUrlResponse> CreateUploadUrlAsync(
        Guid expenseId,
        Guid currentUserId,
        CreateReceiptUploadUrlRequest request,
        CancellationToken cancellationToken = default)
    {
        var expense = await LoadExpenseAsync(expenseId, cancellationToken);
        if (expense is null)
        {
            throw new NotFoundException($"Expense '{expenseId}' was not found.");
        }

        EnsureUserHasAccess(expense, currentUserId);

        if (request is null)
        {
            throw new BadRequestException("Upload request is required.");
        }

        var (canonicalContentType, extension) = NormalizeContentType(request.ContentType);

        if (request.FileSizeBytes <= 0)
        {
            throw new BadRequestException("Receipt file cannot be empty.");
        }

        if (request.FileSizeBytes > MaxDirectUploadBytes)
        {
            throw new BadRequestException($"Receipt file size exceeds the {MaxDirectUploadBytes / (1024 * 1024)} MB limit.");
        }

        var objectKey = $"receipts/{expense.Id}/{Guid.NewGuid():N}{extension}";
        var presigned = await _fileStorageService.GetPresignedPutUrlAsync(
            objectKey: objectKey,
            contentType: canonicalContentType,
            lifetime: DirectUploadUrlLifetime,
            cancellationToken: cancellationToken);

        return new ReceiptUploadUrlResponse(
            ExpenseId: expense.Id,
            ObjectKey: objectKey,
            ContentType: canonicalContentType,
            UploadUrl: presigned.Url,
            ExpiresAt: presigned.ExpiresAt);
    }

    public async Task<ReceiptUploadResponse> ConfirmUploadAsync(
        Guid expenseId,
        Guid currentUserId,
        ConfirmReceiptUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        var expense = await LoadExpenseAsync(expenseId, cancellationToken);
        if (expense is null)
        {
            throw new NotFoundException($"Expense '{expenseId}' was not found.");
        }

        EnsureUserHasAccess(expense, currentUserId);

        if (request is null || string.IsNullOrWhiteSpace(request.ObjectKey))
        {
            throw new BadRequestException("Object key is required.");
        }

        var (canonicalContentType, expectedExtension) = NormalizeContentType(request.ContentType);
        var normalizedKey = request.ObjectKey.Trim();
        var expectedPrefix = $"receipts/{expense.Id}/";

        if (!normalizedKey.StartsWith(expectedPrefix, StringComparison.Ordinal) ||
            normalizedKey.Contains("..", StringComparison.Ordinal) ||
            !normalizedKey.EndsWith(expectedExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Invalid receipt object key for this expense.");
        }

        var sanitizedFileName = SanitizeConfirmedFileName(request.FileName, expectedExtension);
        var previousKey = expense.ReceiptKey;

        expense.ReceiptKey = normalizedKey;
        expense.ReceiptContentType = canonicalContentType;
        expense.ReceiptOriginalFileName = sanitizedFileName;

        _expenseRepository.Update(expense);
        await _unitOfWork.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(previousKey) &&
            !string.Equals(previousKey, normalizedKey, StringComparison.Ordinal))
        {
            await _fileStorageService.DeleteObjectAsync(previousKey, cancellationToken);
        }

        var getUrl = await _fileStorageService.GetPresignedGetUrlAsync(
            objectKey: normalizedKey,
            lifetime: DefaultPresignedUrlLifetime,
            cancellationToken: cancellationToken);

        return new ReceiptUploadResponse(
            ExpenseId: expense.Id,
            HasReceipt: expense.HasReceipt,
            ReceiptContentType: expense.ReceiptContentType!,
            ReceiptOriginalFileName: expense.ReceiptOriginalFileName!,
            PresignedUrl: getUrl.Url,
            ExpiresAt: getUrl.ExpiresAt);
    }

    private Task<Expense?> LoadExpenseAsync(Guid expenseId, CancellationToken cancellationToken)
    {
        if (_expenseLoader is not null)
        {
            return _expenseLoader(expenseId, cancellationToken);
        }

        return _expenseRepository.GetByIdAsync(expenseId);
    }

    private static void EnsureUserHasAccess(Expense expense, Guid userId)
    {
        if (expense.CreatedByUserId == userId)
        {
            return;
        }

        if (expense.Splits.Any(s => s.UserId == userId))
        {
            return;
        }

        if (expense.Group?.Members.Any(m => m.UserId == userId) == true)
        {
            return;
        }

        throw new ForbiddenException("You do not have permission to access this expense's receipt.");
    }

    private static (string CanonicalContentType, string Extension) NormalizeContentType(string? rawContentType)
    {
        if (string.IsNullOrWhiteSpace(rawContentType))
        {
            throw new BadRequestException("Content type is required.");
        }

        var trimmed = rawContentType.Trim();
        if (!AllowedContentTypesToExtension.TryGetValue(trimmed, out var extension))
        {
            throw new BadRequestException("Only JPEG, PNG, and WebP images are allowed.");
        }

        return (trimmed.ToLowerInvariant(), extension);
    }

    private static string SanitizeConfirmedFileName(string? rawFileName, string fallbackExtension)
    {
        var baseName = string.IsNullOrWhiteSpace(rawFileName)
            ? $"receipt{fallbackExtension}"
            : Path.GetFileName(rawFileName.Trim());

        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = $"receipt{fallbackExtension}";
        }

        return baseName.Length > 128 ? baseName[..128] : baseName;
    }
}