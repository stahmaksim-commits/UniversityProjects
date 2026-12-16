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
}
