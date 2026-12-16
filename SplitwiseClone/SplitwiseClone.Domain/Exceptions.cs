namespace SplitwiseClone.Domain;

public sealed class NotFoundException(string message) : Exception(message);

public sealed class ForbiddenException(string message) : Exception(message);

public sealed class BadRequestException(string message) : Exception(message);

public sealed class StorageUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
