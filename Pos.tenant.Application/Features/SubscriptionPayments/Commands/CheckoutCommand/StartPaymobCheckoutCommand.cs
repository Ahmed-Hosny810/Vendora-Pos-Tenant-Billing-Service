using MediatR;
using Microsoft.Extensions.Logging;
using Pos.tenant.Application.Features.SubscriptionPayments.DTOS;
using Pos.tenant.Application.Interfaces.Repositories;
using Pos.tenant.Application.Interfaces.Services;
using Pos.tenant.Application.Wrappers;
using Pos.tenant.Domain.Constants;
using Pos.tenant.Domain.Models;

namespace Pos.tenant.Application.Features.SubscriptionPayments.Commands.CheckoutCommand
{
    public class StartPaymobCheckoutCommand : IRequest<Result<PaymobCheckoutDto>>
    {
        public Guid InvoiceId { get; set; }

        public string IdempotencyKey { get; set; } = null!;
    }

    /*
        One Paymob page per invoice at a time.
        1. The invoice must be payable (not Paid, not Cancelled).
        2. The Idempotency-Key: a retry of an earlier request gets the same answer.
        3. The invoice already has an open page?
             still valid             -> return the same link
             being created           -> "Processing", ask again soon
             just expired            -> "PaymentPending", wait a bit (it may still be paid)
             expired long enough ago -> close it and make a new one
        4. No open page -> make one.
    */
    public class StartPaymobCheckoutCommandHandler: IRequestHandler<StartPaymobCheckoutCommand, Result<PaymobCheckoutDto>>
    {
        private const string OpenCheckoutIndex = "IX_SubscriptionPayments_OpenPaymobCheckout";

        private readonly ISubscriptionInvoiceRepositoryAsync _subscriptionInvoiceRepository;
        private readonly ISubscriptionPaymentRepositoryAsync _subscriptionPaymentRepository;
        private readonly IPaymobPaymentService _paymobPaymentService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<StartPaymobCheckoutCommandHandler> _logger;

        public StartPaymobCheckoutCommandHandler(
            ISubscriptionInvoiceRepositoryAsync subscriptionInvoiceRepository,
            ISubscriptionPaymentRepositoryAsync subscriptionPaymentRepository,
            IPaymobPaymentService paymobPaymentService,
            IUnitOfWork unitOfWork,
            ILogger<StartPaymobCheckoutCommandHandler> logger,
            ICurrentUserService currentUser)
        {
            _subscriptionInvoiceRepository = subscriptionInvoiceRepository;
            _subscriptionPaymentRepository = subscriptionPaymentRepository;
            _paymobPaymentService = paymobPaymentService;
            _unitOfWork = unitOfWork;
            _logger = logger;
            _currentUser = currentUser;
        }

        public async Task<Result<PaymobCheckoutDto>> Handle(StartPaymobCheckoutCommand request, CancellationToken cancellationToken)
        {
            var idempotencyKey = request.IdempotencyKey.Trim();

            var tenantId = _currentUser.TenantId;
            if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
                throw new UnauthorizedAccessException("A valid tenant is required.");

            // 1. The invoice must belong to this tenant and still be payable.
            //    Checked FIRST, so a paid invoice never gets an old link back.
            var invoice = await _subscriptionInvoiceRepository.GetByTenantAndIdAsync(
                tenantId.Value, request.InvoiceId, cancellationToken);

            if (invoice == null)
                return Result<PaymobCheckoutDto>.Failure("Subscription invoice not found.");

            if (invoice.Status == InvoiceStatuses.Cancelled)
                return Result<PaymobCheckoutDto>.Failure("Cannot start checkout for a cancelled invoice.");

            if (invoice.Status == InvoiceStatuses.Paid)
                return Result<PaymobCheckoutDto>.Failure("Invoice is already paid.");

            // 2. Idempotency-Key: did this exact request already create a payment?
            var paymentOfThisKey = await _subscriptionPaymentRepository.GetByIdempotencyKeyAsync(
                tenantId.Value, idempotencyKey, cancellationToken);

            if (paymentOfThisKey != null)
            {
                if (paymentOfThisKey.InvoiceId != invoice.Id)
                    return Result<PaymobCheckoutDto>.Failure("This idempotency key was already used for a different invoice.");

                var finished = FinishedMessage(paymentOfThisKey);
                if (finished != null)
                    return Result<PaymobCheckoutDto>.Failure(finished);

                // Still open: step 3 returns it.
            }

            // 3. Does the invoice already have an open page?
            var open = await _subscriptionPaymentRepository.GetOpenPaymobCheckoutAsync(
                tenantId.Value, invoice.Id, cancellationToken);

            if (open != null)
            {
                var answer = AnswerForOpenPage(open);
                if (answer != null)
                    return Result<PaymobCheckoutDto>.Success(answer);

                // Safe to replace: close the old page. Its status stays Pending,
                // so if it was paid after all, its webhook is still processed.
                if (string.IsNullOrWhiteSpace(open.ProviderClientSecret))
                    open.MarkFailed("Checkout creation was interrupted.");
                else
                    open.CloseCheckout(DateTime.UtcNow);

                _subscriptionPaymentRepository.Update(open);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            // 4. Make a new page. The key is stored only on the payment it created.
            return await CreateCheckoutAsync(invoice, paymentOfThisKey == null ? idempotencyKey : null, cancellationToken);
        }

        // A retry of a request whose payment already ended gets the same answer as before.
        private static string? FinishedMessage(SubscriptionPayment payment) => payment.Status switch
        {
            PaymentStatuses.Completed => "This payment has already been completed.",
            PaymentStatuses.Failed => "This checkout attempt has already failed. Please start a new checkout with a new idempotency key.",
            PaymentStatuses.Refunded => "This payment has already been refunded. Please start a new checkout with a new idempotency key if needed.",
            _ when payment.CheckoutClosedAt.HasValue => "This checkout has expired. Please start a new checkout with a new idempotency key.",
            _ => null
        };

        // Returns the answer for an open page, or null when it may be replaced.
        private PaymobCheckoutDto? AnswerForOpenPage(SubscriptionPayment open)
        {
            var timings = _paymobPaymentService.CheckoutTimings;
            var now = DateTime.UtcNow;

            // No link saved yet: another click is creating it right now...
            if (string.IsNullOrWhiteSpace(open.ProviderClientSecret))
            {
                if (now - open.CreatedAt < TimeSpan.FromSeconds(timings.StaleCreationSeconds))
                    return Wait(open, PaymobCheckoutStatuses.Processing, 3);

                // ...or it crashed half-way. Its link was never shown to anyone,
                // so nobody can pay it: safe to replace.
                return null;
            }

            var expiresAt = open.CheckoutExpiresAt ?? open.CreatedAt;
            var paymentInProgress = string.Equals(open.ProviderStatus, "pending", StringComparison.OrdinalIgnoreCase);

            // Still valid with enough time left: give the SAME link (expiry not extended).
            if (!paymentInProgress && now <= expiresAt.AddSeconds(-timings.MinRemainingSeconds))
                return Ready(open);

            // Expired (or about to, or a payment is in progress): the customer may have
            // paid just before the end. Wait so its webhook can arrive first.
            var replaceAt = expiresAt.AddSeconds(timings.ReplaceAfterExpirySeconds);
            if (now < replaceAt)
                return Wait(open, PaymobCheckoutStatuses.PaymentPending, (int)Math.Ceiling((replaceAt - now).TotalSeconds));

            return null;
        }

        private async Task<Result<PaymobCheckoutDto>> CreateCheckoutAsync(
            SubscriptionInvoice invoice,
            string? idempotencyKey,
            CancellationToken cancellationToken)
        {
            var timings = _paymobPaymentService.CheckoutTimings;

            var payment = new SubscriptionPayment
            {
                Id = Guid.NewGuid(),
                TenantId = invoice.TenantId,
                InvoiceId = invoice.Id,
                Amount = invoice.Total,
                Method = PaymentMethods.OnlineCard,
                Provider = PaymentProviders.Paymob,
                Status = PaymentStatuses.Pending,
                PaidAt = null,
                IdempotencyKey = idempotencyKey
            };

            // Save 1: reserve the invoice's "one open page" slot.
            // If another click saved first, the unique index rejects this one.
            await _subscriptionPaymentRepository.AddAsync(payment);

            if (!await _unitOfWork.TrySaveUniqueAsync(OpenCheckoutIndex, cancellationToken))
            {
                return Result<PaymobCheckoutDto>.Success(new PaymobCheckoutDto
                {
                    InvoiceId = invoice.Id,
                    Provider = PaymentProviders.Paymob,
                    Status = PaymentStatuses.Pending,
                    CheckoutStatus = PaymobCheckoutStatuses.Processing,
                    RetryAfterSeconds = 2
                });
            }

            // Call Paymob (no database transaction is open while we wait).
            var requestStartedAt = DateTime.UtcNow;
            PaymobCreateIntentionResult created;

            try
            {
                created = await _paymobPaymentService.CreateIntentionAsync(
                    new PaymobCreateIntentionRequest
                    {
                        PaymentId = payment.Id,
                        ExpirationSeconds = timings.LifetimeSeconds,
                        InvoiceId = invoice.Id.ToString(),
                        InvoiceNumber = invoice.InvoiceNumber,
                        Method = PaymentMethods.OnlineCard,
                        Amount = invoice.Total,
                        Currency = "EGP"
                    },
                    cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Error or timeout. Even if Paymob made a page, we never got its link,
                // so nobody can pay it: mark this attempt failed and free the slot.
                payment.MarkFailed("Paymob checkout creation failed.");
                _subscriptionPaymentRepository.Update(payment);
                await _unitOfWork.SaveChangesAsync(cancellationToken);

                _logger.LogError(exception, "Paymob checkout creation failed for payment {PaymentId}.", payment.Id);

                return Result<PaymobCheckoutDto>.Failure("Paymob checkout creation failed. Please try again.");
            }

            // Save 2: the link and its expiry. Counted from BEFORE the request,
            // so our deadline is never later than Paymob's.
            payment.AttachCheckout(
                created.ClientSecret,
                created.ProviderPaymentReference,
                created.ProviderStatus ?? "intended",
                requestStartedAt.AddSeconds(timings.LifetimeSeconds));

            _subscriptionPaymentRepository.Update(payment);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Paymob checkout {PaymentId} created for invoice {InvoiceId}.", payment.Id, invoice.Id);

            return Result<PaymobCheckoutDto>.Success(Ready(payment));
        }

        private PaymobCheckoutDto Ready(SubscriptionPayment payment) => new()
        {
            PaymentId = payment.Id,
            InvoiceId = payment.InvoiceId,
            Provider = payment.Provider ?? PaymentProviders.Paymob,
            Status = payment.Status,
            CheckoutStatus = PaymobCheckoutStatuses.Ready,
            CheckoutUrl = _paymobPaymentService.BuildCheckoutUrl(payment.ProviderClientSecret!),
            CheckoutExpiresAt = payment.CheckoutExpiresAt
        };

        private static PaymobCheckoutDto Wait(SubscriptionPayment payment, string checkoutStatus, int retryAfterSeconds) => new()
        {
            PaymentId = payment.Id,
            InvoiceId = payment.InvoiceId,
            Provider = payment.Provider ?? PaymentProviders.Paymob,
            Status = payment.Status,
            CheckoutStatus = checkoutStatus,
            RetryAfterSeconds = retryAfterSeconds
        };
    }
}
