namespace SplitwiseClone.Application.Receipts;

public interface IReceiptService
{
    Task<ReceiptUploadResponse> UploadOrReplaceReceiptAsync(
        Guid expenseId,
        Guid currentUserId,
        Stream content,
        long? declaredLength,
        string? rawFileName,
        CancellationToken cancellationToken = default);

    Task<ReceiptUrlResponse> GetReceiptUrlAsync(
        Guid expenseId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task DeleteReceiptAsync(
        Guid expenseId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<ReceiptUploadUrlResponse> CreateUploadUrlAsync(
        Guid expenseId,
        Guid currentUserId,
        CreateReceiptUploadUrlRequest request,
        CancellationToken cancellationToken = default);

    Task<ReceiptUploadResponse> ConfirmUploadAsync(
        Guid expenseId,
        Guid currentUserId,
        ConfirmReceiptUploadRequest request,
        CancellationToken cancellationToken = default);
}