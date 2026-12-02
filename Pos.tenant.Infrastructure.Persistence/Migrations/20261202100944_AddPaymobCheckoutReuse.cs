using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pos.tenant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymobCheckoutReuse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CheckoutClosedAt",
                table: "SubscriptionPayments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CheckoutExpiresAt",
                table: "SubscriptionPayments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE SubscriptionPayments
SET CheckoutClosedAt = SYSUTCDATETIME()
WHERE Provider = 'Paymob';");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPayments_OpenPaymobCheckout",
                table: "SubscriptionPayments",
                column: "InvoiceId",
                unique: true,
                filter: "[Provider] = 'Paymob' AND [Status] = 'Pending' AND [CheckoutClosedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SubscriptionPayments_OpenPaymobCheckout",
                table: "SubscriptionPayments");

            migrationBuilder.DropColumn(
                name: "CheckoutClosedAt",
                table: "SubscriptionPayments");

            migrationBuilder.DropColumn(
                name: "CheckoutExpiresAt",
                table: "SubscriptionPayments");
        }
    }
}
