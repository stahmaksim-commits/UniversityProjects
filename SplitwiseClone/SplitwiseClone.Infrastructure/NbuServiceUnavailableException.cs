namespace SplitwiseClone.Infrastructure.Exceptions;

public class NbuServiceUnavailableException : Exception
{
    public NbuServiceUnavailableException(string message, Exception? innerException = null) 
        : base(message, innerException) { }
}