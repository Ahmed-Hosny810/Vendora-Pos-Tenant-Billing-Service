using Pos.tenant.Application.Features.SubscriptionPayments.DTOS;
using Pos.tenant.Application.Interfaces.Services;
using System.Collections.Concurrent;

namespace Pos.tenant.IntegrationTests.Fakes
{
    // Never calls Paymob. One per TestFixture, so a test can change its behaviour.
    public class FakePaymobPaymentService : IPaymobPaymentService
    {
        // true = the next CreateIntentionAsync throws (like an error or a timeout).
        public bool FailNextCreate { get; set; }

        // Keeps the call open, so concurrency tests can overlap two requests.
        public TimeSpan CreateDelay { get; set; } = TimeSpan.Zero;

        public ConcurrentBag<PaymobCreateIntentionRequest> CreateRequests { get; } = new();

        public PaymobCheckoutTimings CheckoutTimings { get; set; } = new();

        public string BuildCheckoutUrl(string clientSecret)
        {
            return $"https://fake-paymob-checkout.test/reused/{clientSecret}";
        }

        public async Task<PaymobCreateIntentionResult> CreateIntentionAsync(PaymobCreateIntentionRequest request, CancellationToken cancellationToken)
        {
            CreateRequests.Add(request);

            if (CreateDelay > TimeSpan.Zero)
                await Task.Delay(CreateDelay, cancellationToken);

            if (FailNextCreate)
            {
                FailNextCreate = false;
                throw new TaskCanceledException("Fake Paymob request timed out.");
            }

            return new PaymobCreateIntentionResult
            {
                ClientSecret = $"fake_client_secret_{request.PaymentId}",
                ProviderPaymentReference = $"fake_paymob_reference_{request.PaymentId}",
                ProviderStatus = "intended",
                CheckoutUrl = $"https://fake-paymob-checkout.test/{request.PaymentId}"
            };
        }
    }
}
