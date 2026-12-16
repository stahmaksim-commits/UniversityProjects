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

public sealed record CreateReceiptUploadUrlRequest(
    string ContentType,
    long FileSizeBytes,
    string FileName);

public sealed record ReceiptUploadUrlResponse(
    Guid ExpenseId,
    string ObjectKey,
    string ContentType,
    string UploadUrl,
    DateTimeOffset ExpiresAt);

public sealed record ConfirmReceiptUploadRequest(
    string ObjectKey,
    string ContentType,
    string FileName);