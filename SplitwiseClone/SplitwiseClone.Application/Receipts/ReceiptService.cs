using SplitwiseClone.Domain;

namespace SplitwiseClone.Application.Receipts;

public sealed class ReceiptService : IReceiptService
{
    public static readonly TimeSpan DefaultPresignedUrlLifetime = TimeSpan.FromMinutes(15);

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
}