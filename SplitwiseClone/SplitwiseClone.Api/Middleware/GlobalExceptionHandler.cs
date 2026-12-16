using System.IO;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SplitwiseClone.Domain;
using SplitwiseClone.Infrastructure.Exceptions;

namespace SplitwiseClone.Api.Middleware;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Unhandled exception on {Path}", httpContext.Request.Path);

        int statusCode = StatusCodes.Status500InternalServerError;
        string title = "Internal server error";

        if (exception is KeyNotFoundException or NotFoundException)
        {
            statusCode = StatusCodes.Status404NotFound;
            title = "Not found";
        }
        else if (exception is ForbiddenException or UnauthorizedAccessException)
        {
            statusCode = StatusCodes.Status403Forbidden;
            title = "Forbidden";
        }
        else if (exception is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            statusCode = StatusCodes.Status413PayloadTooLarge;
            title = "Payload too large";
        }
        else if (exception is ArgumentException or InvalidOperationException or BadRequestException)
        {
            statusCode = StatusCodes.Status400BadRequest;
            title = "Bad request";
        }
        else if (exception is NbuServiceUnavailableException or StorageUnavailableException)
        {
            statusCode = StatusCodes.Status503ServiceUnavailable;
            title = "Service unavailable";
        }

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = statusCode == StatusCodes.Status500InternalServerError ? "Unexpected error." : exception.Message,
            Instance = httpContext.Request.Path
        };

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }
}