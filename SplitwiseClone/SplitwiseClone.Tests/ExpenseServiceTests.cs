using Moq;
using SplitwiseClone.Application;
using SplitwiseClone.Application.Services;
using SplitwiseClone.Domain;
using Xunit;

namespace SplitwiseClone.Tests;

public class ExpenseServiceTests
{
    private static (
        ExpenseService Service,
        Mock<IRepository<Expense>> ExpenseRepo,
        Mock<IRepository<Group>> GroupRepo,
        Mock<IExchangeRateProvider> RateProvider,
        Mock<IUnitOfWork> UnitOfWork) CreateService()
    {
        var expenseRepo = new Mock<IRepository<Expense>>();
        var groupRepo = new Mock<IRepository<Group>>();
        var rateProvider = new Mock<IExchangeRateProvider>();
        var uow = new Mock<IUnitOfWork>();

        var service = new ExpenseService(
            expenseRepo.Object,
            groupRepo.Object,
            rateProvider.Object,
            uow.Object);

        return (service, expenseRepo, groupRepo, rateProvider, uow);
    }

    [Fact]
    public async Task CreateEqualSplitExpenseAsync_100SplitThreeWays_SplitsCentsSoSumEqualsTotal()
    {
        var (service, _, _, _, _) = CreateService();
        var payer = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();

        var expense = await service.CreateEqualSplitExpenseAsync(
            "Dinner",
            100m,
            payer,
            new[] { payer, u2, u3 });

        Assert.NotNull(expense);
        Assert.Equal(100m, expense.TotalCost);
        Assert.Equal(3, expense.Splits.Count);
        Assert.Equal(100m, expense.Splits.Sum(s => s.PaidShare));
        Assert.Equal(100m, expense.Splits.Sum(s => s.OwedShare));
        Assert.Equal(33.34m, expense.Splits.First(s => s.UserId == payer).OwedShare);
        Assert.Equal(33.33m, expense.Splits.First(s => s.UserId == u2).OwedShare);
        Assert.Equal(33.33m, expense.Splits.First(s => s.UserId == u3).OwedShare);
    }

    [Fact]
    public async Task CreateEqualSplitExpenseAsync_EmptyDescription_ThrowsArgumentException()
    {
        var (service, _, _, _, _) = CreateService();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateEqualSplitExpenseAsync(" ", 50m, Guid.NewGuid(), new[] { Guid.NewGuid() }));
    }

    [Fact]
    public async Task CreateEqualSplitExpenseAsync_GroupHasEmptyCurrency_DefaultsToUah()
    {
        var (service, _, groupRepo, rateProvider, _) = CreateService();
        var groupId = Guid.NewGuid();
        var payer = Guid.NewGuid();
        var u2 = Guid.NewGuid();

        groupRepo
            .Setup(r => r.GetByIdAsync(groupId))
            .ReturnsAsync(new Group { Id = groupId, Currency = "  " });

        rateProvider
            .Setup(p => p.GetRateToUahAsync("USD", It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(40m);

        var expense = await service.CreateEqualSplitExpenseAsync(
            "Hotel",
            10m,
            payer,
            new[] { payer, u2 },
            groupId: groupId,
            currency: "USD");

        Assert.Equal(10m, expense.OriginalAmount);
        Assert.Equal("USD", expense.OriginalCurrency);
        Assert.Equal(40m, expense.ExchangeRate);
        Assert.Equal(400m, expense.TotalCost);
        Assert.Equal(200m, expense.Splits.First(s => s.UserId == payer).OwedShare);
        Assert.Equal(200m, expense.Splits.First(s => s.UserId == u2).OwedShare);
    }

    [Fact]
    public async Task CreateEqualSplitExpenseAsync_CrossCurrency_ConvertsAndSplitsCentsAccurately()
    {
        var (service, _, groupRepo, rateProvider, _) = CreateService();
        var groupId = Guid.NewGuid();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();

        groupRepo
            .Setup(r => r.GetByIdAsync(groupId))
            .ReturnsAsync(new Group { Id = groupId, Currency = "EUR" });

        rateProvider
            .Setup(p => p.GetRateToUahAsync("USD", It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(41.25m);
        rateProvider
            .Setup(p => p.GetRateToUahAsync("EUR", It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(44.50m);

        var expense = await service.CreateEqualSplitExpenseAsync(
            "Taxi",
            10.80m,
            u1,
            new[] { u1, u2, u3 },
            groupId: groupId,
            currency: "USD");

        Assert.Equal(10.80m, expense.OriginalAmount);
        Assert.Equal("USD", expense.OriginalCurrency);
        Assert.Equal(10.01m, expense.TotalCost);
        Assert.Equal(10.01m, expense.Splits.Sum(s => s.OwedShare));
        Assert.Equal(10.01m, expense.Splits.First(s => s.UserId == u1).PaidShare);
        Assert.Equal(0m, expense.Splits.First(s => s.UserId == u2).PaidShare);
        Assert.Equal(3.34m, expense.Splits.First(s => s.UserId == u1).OwedShare);
        Assert.Equal(3.34m, expense.Splits.First(s => s.UserId == u2).OwedShare);
        Assert.Equal(3.33m, expense.Splits.First(s => s.UserId == u3).OwedShare);
    }
}