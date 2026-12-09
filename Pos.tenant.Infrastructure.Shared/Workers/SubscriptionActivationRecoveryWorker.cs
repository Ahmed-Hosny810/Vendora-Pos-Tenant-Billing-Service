using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Infrastructure.Shared.Constants;

namespace Pos.tenant.Infrastructure.Shared.Workers
{
    /// <summary>
    /// Finishes activation for invoices that were paid but never applied to
    /// their subscription (for example, the process stopped between the payment
    /// save and the activation save).
    /// </summary>
    public class SubscriptionActivationRecoveryWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<SubscriptionActivationRecoveryWorker> _logger;
        private readonly SubscriptionActivationRecoveryOptions _options;

        public SubscriptionActivationRecoveryWorker(
            IServiceScopeFactory scopeFactory,
            ILogger<SubscriptionActivationRecoveryWorker> logger,
            IOptions<SubscriptionActivationRecoveryOptions> options)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value;
        }

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            var interval = TimeSpan.FromSeconds(
                _options.PollingIntervalSeconds);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessPendingInvoicesAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Failed to scan paid invoices for activation recovery.");
                }

                try
                {
                    await Task.Delay(interval, stoppingToken);
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        public async Task ProcessPendingInvoicesAsync(
            CancellationToken cancellationToken)
        {
            IReadOnlyList<Guid> invoiceIds;

            // 1. Find a bounded batch and dispose the query scope.
            await using (var queryScope = _scopeFactory.CreateAsyncScope())
            {
                var repository = queryScope.ServiceProvider
                    .GetRequiredService<ISubscriptionInvoiceRepositoryAsync>();

                invoiceIds = await repository.GetInvoiceIdsPendingActivationAsync(
                    _options.MaxAttempts,
                    _options.BatchSize,
                    cancellationToken);
            }

            // 2. Process each invoice in its own scope, so one failure
            //    never leaves stale tracked state for the next invoice.
            foreach (var invoiceId in invoiceIds)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string? failure;

                try
                {
                    failure = await TryActivateAsync(invoiceId, cancellationToken);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Activation recovery threw for invoice {InvoiceId}.",
                        invoiceId);

                    failure = exception.Message;
                }

                if (failure != null)
                    await RecordFailedAttemptAsync(invoiceId, failure, cancellationToken);
            }
        }

        // Returns null on success (or when another request won a race), otherwise the reason it failed.
        private async Task<string?> TryActivateAsync(
            Guid invoiceId,
            CancellationToken cancellationToken)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();

            var activationService = scope.ServiceProvider
                .GetRequiredService<ITenantSubscriptionActivationService>();
            var unitOfWork = scope.ServiceProvider
                .GetRequiredService<IUnitOfWork>();

            var result = await activationService.ActivateAfterInvoicePaidAsync(
                invoiceId,
                cancellationToken);

            if (result.IsFailure)
                return string.Join(" | ", result.Errors);

            var saved = await unitOfWork.TrySaveWithoutConcurrencyConflictAsync(cancellationToken);

            if (!saved)
            {
                // Someone else (usually a webhook retry) changed these rows first.
                // Not counted as a failure: the next scan reloads and re-checks.
                _logger.LogInformation(
                    "Activation recovery for invoice {InvoiceId} hit a concurrency conflict and will be re-checked.",
                    invoiceId);

                return null;
            }

            _logger.LogInformation(
                "Activation recovered for invoice {InvoiceId}. SubscriptionId: {SubscriptionId}",
                invoiceId,
                result.Value);

            await NotifyOwnerAsync(scope.ServiceProvider, invoiceId, cancellationToken);

            return null;
        }

        // Tells the owner's open page that the payment it waits for is now applied. The activation
        // is already saved, so a problem here must never count as a failed attempt.
        private async Task NotifyOwnerAsync(
            IServiceProvider services,
            Guid invoiceId,
            CancellationToken cancellationToken)
        {
            try
            {
                var notifier = services.GetService<IPaymentUpdateNotifier>();
                if (notifier == null)
                    return;

                var invoice = await services
                    .GetRequiredService<ISubscriptionInvoiceRepositoryAsync>()
                    .GetByIdAsync(invoiceId);

                if (invoice != null)
                    await notifier.NotifyAsync(
                        invoice.TenantId,
                        invoiceId,
                        PaymentStatuses.Completed,
                        cancellationToken);
            }
            catch (Exception exception)
                when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(
                    exception,
                    "Could not notify the owner after activation recovery for invoice {InvoiceId}.",
                    invoiceId);
            }
        }

        private async Task RecordFailedAttemptAsync(
            Guid invoiceId,
            string reason,
            CancellationToken cancellationToken)
        {
            try
            {
                // A fresh scope: the failed attempt's staged changes are never saved.
                await using var scope = _scopeFactory.CreateAsyncScope();

                var repository = scope.ServiceProvider
                    .GetRequiredService<ISubscriptionInvoiceRepositoryAsync>();
                var unitOfWork = scope.ServiceProvider
                    .GetRequiredService<IUnitOfWork>();

                var invoice = await repository.GetByIdAsync(invoiceId);

                if (invoice == null)
                    return;

                invoice.RecordFailedActivationAttempt(DateTime.UtcNow);

                await unitOfWork.TrySaveWithoutConcurrencyConflictAsync(cancellationToken);

                if (invoice.ActivationAttempts >= _options.MaxAttempts)
                {
                    _logger.LogError(
                        "Invoice {InvoiceId} could not be activated after {Attempts} attempts and needs manual review. Last reason: {Reason}",
                        invoiceId,
                        invoice.ActivationAttempts,
                        reason);
                }
                else
                {
                    _logger.LogWarning(
                        "Activation recovery failed for invoice {InvoiceId} (attempt {Attempts} of {MaxAttempts}). Reason: {Reason}",
                        invoiceId,
                        invoice.ActivationAttempts,
                        _options.MaxAttempts,
                        reason);
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Could not record a failed activation attempt for invoice {InvoiceId}.",
                    invoiceId);
            }
        }
    }
}
