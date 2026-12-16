using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SplitwiseClone.Api.Middleware;
using SplitwiseClone.Application;
using SplitwiseClone.Application.Receipts;
using SplitwiseClone.Application.Services;
using SplitwiseClone.Application.Validators;
using SplitwiseClone.Domain;
using SplitwiseClone.Infrastructure;
using SplitwiseClone.Infrastructure.Services;
using SplitwiseClone.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=splitwise.db";

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddIdentityApiEndpoints<ApplicationUser>()
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = HeaderAuthHandler.SchemeName;
        options.DefaultChallengeScheme = HeaderAuthHandler.SchemeName;
    })
    .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(
        HeaderAuthHandler.SchemeName,
        _ => { });

builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<IExpenseService, ExpenseService>();
builder.Services.AddScoped<IBalanceService, BalanceService>();
builder.Services.AddMemoryCache();

builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection(StorageOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ReceiptFileValidator>();
builder.Services.AddSingleton<IFileStorageService, S3FileStorageService>();
builder.Services.AddScoped<IReceiptService>(sp =>
{
    var repo = sp.GetRequiredService<IRepository<Expense>>();
    var uow = sp.GetRequiredService<IUnitOfWork>();
    var storage = sp.GetRequiredService<IFileStorageService>();
    var validator = sp.GetRequiredService<ReceiptFileValidator>();
    var db = sp.GetRequiredService<AppDbContext>();

    return new ReceiptService(
        expenseRepository: repo,
        unitOfWork: uow,
        fileStorageService: storage,
        validator: validator,
        expenseLoader: (expenseId, ct) => db.Expenses
            .Include(e => e.Splits)
            .Include(e => e.Group!)
                .ThenInclude(g => g.Members)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct));
});

builder.Services.AddHttpClient<IExchangeRateProvider, NbuExchangeRateProvider>(client =>
{
    var baseUrl = builder.Configuration["NbuApi:BaseUrl"] ?? "https://bank.gov.ua/";
    client.BaseAddress = new Uri(baseUrl);
})
.AddStandardResilienceHandler();
builder.Services.AddValidatorsFromAssemblyContaining<CreateEqualSplitExpenseRequestValidator>();
builder.Services.AddAuthorization();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddOpenApi();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.IsRelational())
    {
        await db.Database.MigrateAsync();
    }
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapIdentityApi<ApplicationUser>();
app.MapControllers();

app.Run();