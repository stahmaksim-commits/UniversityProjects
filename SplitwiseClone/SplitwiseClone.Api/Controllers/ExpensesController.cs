using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SplitwiseClone.Application;
using SplitwiseClone.Application.Receipts;
using SplitwiseClone.Application.Services;
using SplitwiseClone.Application.Validators;
using SplitwiseClone.Domain;

namespace SplitwiseClone.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class ExpensesController : ControllerBase
{
    private readonly IExpenseService _expenseService;
    private readonly IValidator<CreateEqualSplitExpenseRequest> _validator;
    private readonly IRepository<Expense> _expenseRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IReceiptService _receiptService;

    public ExpensesController(
        IExpenseService expenseService,
        IValidator<CreateEqualSplitExpenseRequest> validator,
        IRepository<Expense> expenseRepository,
        IUnitOfWork unitOfWork,
        IReceiptService receiptService)
    {
        _expenseService = expenseService;
        _validator = validator;
        _expenseRepository = expenseRepository;
        _unitOfWork = unitOfWork;
        _receiptService = receiptService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var items = await _expenseRepository.GetAllAsync();
        return Ok(items);
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateEqualSplitExpenseRequest request,
        CancellationToken cancellationToken)
    {
        var validationResult = await _validator.ValidateAsync(request, cancellationToken);
        if (!validationResult.IsValid)
        {
            return BadRequest(validationResult.Errors.Select(e => new
            {
                e.PropertyName,
                e.ErrorMessage
            }));
        }

        var expense = await _expenseService.CreateEqualSplitExpenseAsync(
            request.Description,
            request.TotalCost,
            request.PaidByUserId,
            request.ParticipantUserIds,
            request.GroupId,
            request.IsPayment,
            cancellationToken,
            request.Currency);

        await _unitOfWork.SaveChangesAsync();

        return CreatedAtAction(nameof(GetAll), new { id = expense.Id }, expense);
    }

    [HttpPut("{id:guid}/receipt")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UploadOrReplaceReceipt(
        Guid id,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        if (file is null)
        {
            throw new BadRequestException("Receipt file is required.");
        }

        await using var stream = file.OpenReadStream();
        var result = await _receiptService.UploadOrReplaceReceiptAsync(
            expenseId: id,
            currentUserId: userId,
            content: stream,
            declaredLength: file.Length,
            rawFileName: file.FileName,
            cancellationToken: cancellationToken);

        return Ok(result);
    }

    [HttpGet("{id:guid}/receipt")]
    public async Task<IActionResult> GetReceiptUrl(
        Guid id,
        CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        var result = await _receiptService.GetReceiptUrlAsync(
            expenseId: id,
            currentUserId: userId,
            cancellationToken: cancellationToken);

        return Ok(result);
    }

    [HttpDelete("{id:guid}/receipt")]
    public async Task<IActionResult> DeleteReceipt(
        Guid id,
        CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        await _receiptService.DeleteReceiptAsync(
            expenseId: id,
            currentUserId: userId,
            cancellationToken: cancellationToken);

        return NoContent();
    }

    [HttpPost("{id:guid}/receipt/upload-url")]
    public async Task<IActionResult> CreateReceiptUploadUrl(
        Guid id,
        [FromBody] CreateReceiptUploadUrlRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        var result = await _receiptService.CreateUploadUrlAsync(
            expenseId: id,
            currentUserId: userId,
            request: request,
            cancellationToken: cancellationToken);

        return Ok(result);
    }

    [HttpPost("{id:guid}/receipt/confirm")]
    public async Task<IActionResult> ConfirmReceiptUpload(
        Guid id,
        [FromBody] ConfirmReceiptUploadRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        var result = await _receiptService.ConfirmUploadAsync(
            expenseId: id,
            currentUserId: userId,
            request: request,
            cancellationToken: cancellationToken);

        return Ok(result);
    }

    private Guid GetCurrentUserId()
    {
        var rawClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(rawClaim) && Guid.TryParse(rawClaim, out var claimUserId) && claimUserId != Guid.Empty)
        {
            return claimUserId;
        }

        var rawHeader = Request.Headers["X-User-Id"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(rawHeader) && Guid.TryParse(rawHeader, out var headerUserId) && headerUserId != Guid.Empty)
        {
            return headerUserId;
        }

        throw new UnauthorizedAccessException("Authenticated user identifier is missing or invalid.");
    }
}