namespace SplitwiseClone.Application.Receipts;

public sealed record ValidatedReceiptFile(
    string CanonicalContentType,
    string Extension,
    string SanitizedFileName,
    long SizeBytes);

public sealed record ReceiptUploadResponse(
    Guid ExpenseId,
    bool HasReceipt,
    string ReceiptContentType,
    string ReceiptOriginalFileName,
    string PresignedUrl,
    DateTimeOffset ExpiresAt);

public sealed record ReceiptUrlResponse(
    Guid ExpenseId,
    string PresignedUrl,
    DateTimeOffset ExpiresAt);
