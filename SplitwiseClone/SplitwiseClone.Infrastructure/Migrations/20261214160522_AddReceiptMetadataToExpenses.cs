using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SplitwiseClone.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptMetadataToExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReceiptContentType",
                table: "Expenses",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptKey",
                table: "Expenses",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptOriginalFileName",
                table: "Expenses",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReceiptContentType",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ReceiptKey",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ReceiptOriginalFileName",
                table: "Expenses");
        }
    }
}
