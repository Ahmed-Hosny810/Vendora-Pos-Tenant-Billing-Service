using System;
using System.Collections.Generic;
using System.Text;

namespace Pos.tenant.Infrastructure.Shared.Payment.Paymob
{
    public class PaymobSettings
    {
        public string BaseUrl { get; set; } = null!;

        public string SecretKey { get; set; } = null!;

        public string PublicKey { get; set; } = null!;

        public string HmacSecret { get; set; } = null!;

        public int IntegrationId { get; set; }

        // Where Paymob sends the browser after the payment page (the frontend's return route).
        // Not sent when empty, so the Paymob dashboard setting applies (Postman testing).
        public string? RedirectionUrl { get; set; }

        // Limits every Paymob HTTP call.
        public int HttpTimeoutSeconds { get; set; } = 30;

        // Checkout timings (see PaymobCheckoutTimings).
        // Paymob's docs don't say the unit of "expiration"; seconds is assumed: check in the sandbox.
        public bool SendIntentionExpiration { get; set; } = true;
        public int CheckoutLifetimeSeconds { get; set; } = 1800;
        public int CheckoutMinRemainingSeconds { get; set; } = 300;
        public int CheckoutReplaceAfterExpirySeconds { get; set; } = 600;
        public int CheckoutStaleCreationSeconds { get; set; } = 120;
    }
}
