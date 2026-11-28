using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pos.tenant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceSubscriptionApplication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ActivationAttempts",
                table: "SubscriptionInvoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubscriptionAppliedAt",
                table: "SubscriptionInvoices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionInvoices_Status_SubscriptionAppliedAt",
                table: "SubscriptionInvoices",
                columns: new[] { "Status", "SubscriptionAppliedAt" },
                filter: "[SubscriptionAppliedAt] IS NULL");

            /*
                Existing data.
                1. A paid invoice whose period the subscription already covers was
                   applied before (activation always writes the invoice's PeriodEnd
                   and the subscription's CurrentPeriodEnd together). Mark it applied.
            */
            migrationBuilder.Sql(@"
UPDATE i
SET i.SubscriptionAppliedAt = i.PaidAt
FROM SubscriptionInvoices AS i
INNER JOIN TenantSubscriptions AS s ON s.Id = i.TenantSubscriptionId
WHERE i.Status = 'Paid'
  AND i.PaidAt IS NOT NULL
  AND s.CurrentPeriodEnd IS NOT NULL
  AND s.CurrentPeriodEnd >= i.PeriodEnd;");

            /*
                2. Any other paid invoice is ambiguous. Don't let the recovery worker
                   replay it: park it at the attempt limit (5) for manual review.
                   To release one later: UPDATE SubscriptionInvoices SET ActivationAttempts = 0 WHERE Id = '...'
            */
            migrationBuilder.Sql(@"
UPDATE SubscriptionInvoices
SET ActivationAttempts = 5
WHERE Status = 'Paid'
  AND SubscriptionAppliedAt IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SubscriptionInvoices_Status_SubscriptionAppliedAt",
                table: "SubscriptionInvoices");

            migrationBuilder.DropColumn(
                name: "ActivationAttempts",
                table: "SubscriptionInvoices");

            migrationBuilder.DropColumn(
                name: "SubscriptionAppliedAt",
                table: "SubscriptionInvoices");
        }
    }
}
