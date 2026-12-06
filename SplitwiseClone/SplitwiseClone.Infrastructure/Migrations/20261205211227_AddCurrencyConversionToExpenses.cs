using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SplitwiseClone.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCurrencyConversionToExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "Groups",
                type: "TEXT",
                nullable: false,
                defaultValue: "UAH");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                table: "Expenses",
                type: "TEXT",
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmount",
                table: "Expenses",
                type: "TEXT",
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<string>(
                name: "OriginalCurrency",
                table: "Expenses",
                type: "TEXT",
                nullable: false,
                defaultValue: "UAH");
            migrationBuilder.Sql("""
                UPDATE "Groups" SET "Currency" = 'UAH' WHERE "Currency" IS NULL OR "Currency" = '';
                UPDATE "Expenses" SET "OriginalAmount" = "TotalCost", "ExchangeRate" = 1, "OriginalCurrency" = 'UAH';
            """);
            migrationBuilder.Sql("""
                UPDATE "Groups" SET "Currency" = 'UAH' WHERE "Currency" IS NULL OR "Currency" = '';
                UPDATE "Expenses" SET "OriginalAmount" = "TotalCost", "ExchangeRate" = 1, "OriginalCurrency" = 'UAH';
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Currency",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "OriginalAmount",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "OriginalCurrency",
                table: "Expenses");
        }
    }
}
