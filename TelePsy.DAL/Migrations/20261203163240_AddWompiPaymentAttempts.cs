using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TelePsy.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddWompiPaymentAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PaymentAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PaymentId = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ProviderReference = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    GatewayTransactionId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentAttempts_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAttempts_PaymentId",
                table: "PaymentAttempts",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAttempts_Provider_ProviderReference",
                table: "PaymentAttempts",
                columns: new[] { "Provider", "ProviderReference" },
                unique: true,
                filter: "[Provider] = N'Wompi'");

            migrationBuilder.Sql(
                """
                INSERT INTO [PaymentAttempts]
                    ([PaymentId], [Provider], [ProviderReference], [GatewayTransactionId],
                     [Amount], [Currency], [Status], [CreatedAt], [UpdatedAt])
                SELECT
                    [Id],
                    N'PayU',
                    CASE
                        WHEN NULLIF([TransactionId], N'') IS NULL
                            THEN CONCAT(N'PAYU-LEGACY-', CONVERT(nvarchar(20), [Id]))
                        ELSE LEFT([TransactionId], 255)
                    END,
                    NULL,
                    [Amount],
                    N'COP',
                    CASE [Status]
                        WHEN N'Completed' THEN N'APPROVED'
                        WHEN N'Failed' THEN N'DECLINED'
                        WHEN N'Expired' THEN N'EXPIRED'
                        ELSE N'PENDING'
                    END,
                    [Date],
                    [Date]
                FROM [Payments];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentAttempts");
        }
    }
}
