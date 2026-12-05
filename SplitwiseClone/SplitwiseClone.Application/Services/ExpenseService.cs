using SplitwiseClone.Domain;

namespace SplitwiseClone.Application.Services;

public class ExpenseService : IExpenseService
{
    private readonly IRepository<Expense> _expenseRepository;
    private readonly IRepository<Group> _groupRepository;
    private readonly IExchangeRateProvider _exchangeRateProvider;
    private readonly IUnitOfWork _unitOfWork;

    public ExpenseService(
        IRepository<Expense> expenseRepository,
        IRepository<Group> groupRepository,
        IExchangeRateProvider exchangeRateProvider,
        IUnitOfWork unitOfWork)
    {
        _expenseRepository = expenseRepository;
        _groupRepository = groupRepository;
        _exchangeRateProvider = exchangeRateProvider;
        _unitOfWork = unitOfWork;
    }

    public async Task<Expense> CreateEqualSplitExpenseAsync(
        string description,
        decimal totalCost,
        Guid paidByUserId,
        IReadOnlyCollection<Guid> participantUserIds,
        Guid? groupId = null,
        bool isPayment = false,
        CancellationToken cancellationToken = default,
        string currency = "UAH")
    {
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Description is required.", nameof(description));

        if (totalCost <= 0)
            throw new ArgumentException("Total cost must be greater than zero.", nameof(totalCost));

        var participants = participantUserIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (participants.Count == 0)
            throw new ArgumentException("At least one participant is required.", nameof(participantUserIds));

        var normalizedCurrency = string.IsNullOrWhiteSpace(currency)
            ? "UAH"
            : currency.Trim().ToUpperInvariant();

        var groupCurrency = "UAH";
        if (groupId.HasValue && groupId.Value != Guid.Empty)
        {
            var group = await _groupRepository.GetByIdAsync(groupId.Value);
            if (group is not null && !string.IsNullOrWhiteSpace(group.Currency))
            {
                groupCurrency = group.Currency.Trim().ToUpperInvariant();
            }
        }

        var expenseId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var rateDate = DateOnly.FromDateTime(now);
        var rounding = MidpointRounding.AwayFromZero;

        var originalAmountRounded = Math.Round(totalCost, 2, rounding);
        decimal exchangeRate;
        decimal convertedTotalRaw;

        if (normalizedCurrency == groupCurrency)
        {
            exchangeRate = 1m;
            convertedTotalRaw = totalCost;
        }
        else
        {
            var rateFrom = normalizedCurrency == "UAH"
                ? 1m
                : await _exchangeRateProvider.GetRateToUahAsync(normalizedCurrency, rateDate, cancellationToken);

            var rateTo = groupCurrency == "UAH"
                ? 1m
                : await _exchangeRateProvider.GetRateToUahAsync(groupCurrency, rateDate, cancellationToken);

            if (rateFrom <= 0 || rateTo <= 0)
                throw new InvalidOperationException("Exchange rate must be greater than zero.");

            var crossRate = rateFrom / rateTo;
            exchangeRate = Math.Round(crossRate, 6, rounding);
            convertedTotalRaw = totalCost * crossRate;
        }

        var roundedTotal = Math.Round(convertedTotalRaw, 2, rounding);
        var baseShare = Math.Truncate((roundedTotal / participants.Count) * 100m) / 100m;
        var extraCents = (int)Math.Round(
            (roundedTotal - baseShare * participants.Count) * 100m,
            rounding);

        var splits = new List<ExpenseSplit>();
        for (var i = 0; i < participants.Count; i++)
        {
            var owed = baseShare + (i < extraCents ? 0.01m : 0m);
            splits.Add(new ExpenseSplit
            {
                Id = Guid.NewGuid(),
                ExpenseId = expenseId,
                UserId = participants[i],
                PaidShare = participants[i] == paidByUserId ? roundedTotal : 0m,
                OwedShare = Math.Round(owed, 2, rounding)
            });
        }

        var expense = new Expense
        {
            Id = expenseId,
            Description = description.Trim(),
            TotalCost = roundedTotal,
            OriginalAmount = originalAmountRounded,
            OriginalCurrency = normalizedCurrency,
            ExchangeRate = exchangeRate,
            Date = now,
            CreatedAt = now,
            CreatedByUserId = paidByUserId,
            GroupId = groupId,
            IsPayment = isPayment,
            Splits = splits
        };

        await _expenseRepository.AddAsync(expense);
        await _unitOfWork.SaveChangesAsync();

        return expense;
    }
}