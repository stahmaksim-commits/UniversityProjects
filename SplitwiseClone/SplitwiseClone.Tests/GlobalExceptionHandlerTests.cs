using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using SplitwiseClone.Api.Middleware;
using SplitwiseClone.Domain;
using SplitwiseClone.Infrastructure.Exceptions;

namespace SplitwiseClone.Tests;

public sealed class GlobalExceptionHandlerTests
{
    private readonly GlobalExceptionHandler _handler =
        new(NullLogger<GlobalExceptionHandler>.Instance);

    private static (DefaultHttpContext Context, MemoryStream Body) CreateContext(
        string path = "/api/expenses/11111111-1111-1111-1111-111111111111/receipt")
    {
        var body = new MemoryStream();
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.Body = body;
        return (context, body);
    }

    private static async Task<ProblemDetails?> ReadProblemDetailsAsync(MemoryStream body)
    {
        body.Position = 0;
        return await JsonSerializer.DeserializeAsync<ProblemDetails>(
            body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    [Theory]
    [InlineData(typeof(KeyNotFoundException), StatusCodes.Status404NotFound, "Not found")]
    [InlineData(typeof(NotFoundException), StatusCodes.Status404NotFound, "Not found")]
    [InlineData(typeof(ForbiddenException), StatusCodes.Status403Forbidden, "Forbidden")]
    [InlineData(typeof(UnauthorizedAccessException), StatusCodes.Status403Forbidden, "Forbidden")]
    [InlineData(typeof(InvalidDataException), StatusCodes.Status413PayloadTooLarge, "Payload too large")]
    [InlineData(typeof(ArgumentException), StatusCodes.Status400BadRequest, "Bad request")]
    [InlineData(typeof(InvalidOperationException), StatusCodes.Status400BadRequest, "Bad request")]
    [InlineData(typeof(BadRequestException), StatusCodes.Status400BadRequest, "Bad request")]
    public async Task TryHandleAsync_MappedExceptions_ReturnsExpectedStatusAndProblemDetails(
        Type exceptionType,
        int expectedStatus,
        string expectedTitle)
    {
        var (context, body) = CreateContext();
        var ex = (Exception)Activator.CreateInstance(exceptionType, "Test message")!;

        var handled = await _handler.TryHandleAsync(context, ex, CancellationToken.None);
        var problem = await ReadProblemDetailsAsync(body);

        Assert.True(handled);
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal(expectedStatus, problem.Status);
        Assert.Equal(expectedTitle, problem.Title);
        Assert.Equal("Test message", problem.Detail);
        Assert.Equal(context.Request.Path.Value, problem.Instance);
    }

    [Fact]
    public async Task TryHandleAsync_StorageUnavailableException_Returns503()
    {
        var (context, body) = CreateContext();
        var ex = new StorageUnavailableException("S3 storage unavailable.");

        var handled = await _handler.TryHandleAsync(context, ex, CancellationToken.None);
        var problem = await ReadProblemDetailsAsync(body);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal("Service unavailable", problem.Title);
        Assert.Equal("S3 storage unavailable.", problem.Detail);
        Assert.Equal(context.Request.Path.Value, problem.Instance);
    }

    [Fact]
    public async Task TryHandleAsync_BadHttpRequestException413_Returns413()
    {
        var (context, body) = CreateContext();
        var ex = new BadHttpRequestException("Multipart body length limit exceeded.", StatusCodes.Status413PayloadTooLarge);

        var handled = await _handler.TryHandleAsync(context, ex, CancellationToken.None);
        var problem = await ReadProblemDetailsAsync(body);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal("Payload too large", problem.Title);
        Assert.Equal("Multipart body length limit exceeded.", problem.Detail);
    }

    [Fact]
    public async Task TryHandleAsync_UnhandledException_Returns500AndHidesInternalDetail()
    {
        var (context, body) = CreateContext();
        var ex = new Exception("Sensitive internal stack details");

        var handled = await _handler.TryHandleAsync(context, ex, CancellationToken.None);
        var problem = await ReadProblemDetailsAsync(body);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal("Internal server error", problem.Title);
        Assert.Equal("Unexpected error.", problem.Detail);
    }
}