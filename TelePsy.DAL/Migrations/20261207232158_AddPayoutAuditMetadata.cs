using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TelePsy.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddPayoutAuditMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentAccountSnapshot",
                table: "Invoices",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProcessedByName",
                table: "Invoices",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProcessedByUserId",
                table: "Invoices",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CommissionRate",
                table: "InvoiceDetails",
                type: "decimal(5,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ProcessedByUserId",
                table: "Invoices",
                column: "ProcessedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_AspNetUsers_ProcessedByUserId",
                table: "Invoices",
                column: "ProcessedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_AspNetUsers_ProcessedByUserId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_ProcessedByUserId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "PaymentAccountSnapshot",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ProcessedByName",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ProcessedByUserId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CommissionRate",
                table: "InvoiceDetails");
        }
    }
}
