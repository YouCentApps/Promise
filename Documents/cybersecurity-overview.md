# Promise cybersecurity overview

**Audience:** Project owners, developers, and operators  
**Purpose:** Starting inventory of security controls in the repository and their limitations. Update this document when controls or deployment settings change.

This describes the current code, not a guarantee of production configuration or a complete security audit. A control is effective in production only after the relevant version is deployed and any required configuration is verified. Promise is a closed-loop exchange, but accounts, personal information, and Promise balances still need protection.

## 1. Request throttling

The API uses fixed-window limits for each apparent remote IP address, policy, and API process. All requests count, including invalid requests and requests with incorrect credentials. Routes sharing a policy also share its allowance for that address.

| Policy | Endpoints | Allowance |
|---|---|---|
| Signup | `POST /signup` | 5 requests per 10 minutes |
| Sign-in and password checks | `POST /signin`, `PUT /dataupdate`, `PUT /updatecurrencypreference`, `DELETE /deleteuser`, `PUT /updatepassword`, `POST /merchant/register`, `POST /pay/{token}` | 30 requests per 10 minutes, shared |
| Recovery | `PUT /restoreaccessusesecret`, `PUT /restoreaccessuseemail`, `POST /restoreaccessusetel` | 10 requests per 10 minutes, shared |
| Transfers | `POST /sendpromises`, `POST /marketplace/buy`, `POST /marketplace/promise-back` | 60 requests per minute, shared |
| Marketplace listings | `POST /marketplace/listing/save` | 30 requests per 10 minutes |

When a limit is exceeded, middleware returns HTTP **429** and a JSON error before the endpoint or its database checks run. A `Retry-After` header is supplied when available. Valid credentials do not bypass the limit. HTTP **400** instead means the request reached the endpoint and was rejected as invalid.

**Limits:** These policies are not a global rate limit for every route. Counters are in memory per instance and reset when the process restarts; multiple instances, distributed IP addresses, and fixed-window boundaries reduce their effectiveness. Users sharing an address share an allowance. A Blazor Server app may send API requests from the server's address, so many users can share that limit. The limiter uses the connection's remote address and does not itself trust client-provided forwarding headers; confirm the address actually seen behind each production proxy. Do not trust arbitrary forwarded headers. Production WAF, bot controls, and proxy settings must be verified separately.

**Code:** [ApiRateLimits.cs](../Promise.Api/Helpers/ApiRateLimits.cs), [Program.cs](../Promise.Api/Program.cs), [MarketplaceRoutes.cs](../Promise.Api/Endpoints/MarketplaceRoutes.cs). More detail: [api-abuse-controls.md](api-abuse-controls.md).

### Safe manual check

After deployment, from PowerShell, send invalid requests directly to the API instead of through the UI:

```powershell
1..6 | ForEach-Object { curl.exe -s -o NUL -w "Request $_`: HTTP %{http_code}`n" -H "Content-Type: application/json" -d "{}" "https://promiseapi.azurewebsites.net/signup" }
```

With a clear allowance and one API instance, expect five `400` responses followed by `429`. No accounts are created, but the requests consume the signup allowance for that apparent address. Avoid testing during busy periods. Repeat carefully from a second network to investigate whether unrelated clients share an apparent address; different instances can make the result inconclusive. Verify the effective remote address through restricted diagnostics and never publish raw IPs. The production URL, proxy chain, deployment version, and instance count should be confirmed first.

## 2. Signup and sign-in

- **Signup validation:** `/signup` requires an ASCII alphanumeric username of 5-50 characters and an 8-40 character password matching the app's complexity rules. This is enforced by the API, not only the form. Existing usernames are not changed by this rule. The signup endpoint also checks for an existing username.
- **Credentials:** Signup stores a salted password hash rather than the plaintext password. The current hash is a fast SHA-256-based construction, not a purpose-built slow password hash; migrating to a standard password-hashing scheme is future work. Protect password hashes and salts as sensitive data.
- **Sign-in:** `/signin` returns the same HTTP 401 message for an unknown username and a wrong password. Successful sign-in issues a bearer JWT. Signup and recovery responses can still disclose whether an account exists.
- **Token validation:** Endpoints that call `ValidateBearerAccessToken` validate the token signature, issuer, audience, expiry, login, and authentication claim. The configured access-token lifetime is 24 hours. Do not assume every endpoint has the same authentication requirements; inspect its handler.

**Code:** [SignUp.cs](../Promise.Api/Endpoints/SignUp.cs), [SignIn.cs](../Promise.Api/Endpoints/SignIn.cs), [Policy.cs](../Promise.Common/Policy.cs), [Security.cs](../Promise.Api/Helpers/Security.cs).

## 3. Account recovery

`/restoreaccessusesecret` uses a database-backed limit in addition to the per-IP recovery limit: after three incorrect secret-word attempts, secret-word recovery for that account is blocked for ten minutes. The counter is updated in a serializable transaction; email and phone recovery do not clear it. A targeted account can be temporarily locked out of secret-word recovery.

**Important limitation:** The legacy email and telephone recovery endpoints reset the password when the supplied contact information matches, before confirming possession of that contact method. Someone who knows the contact information can trigger an unwanted reset. IP throttling does not solve this. A possession-verified flow and retirement of the legacy routes require a planned client migration.

**Code:** [RestoreAccessUseSecret.cs](../Promise.Api/Endpoints/RestoreAccessUseSecret.cs), [RestoreAccessUseEmail.cs](../Promise.Api/Endpoints/RestoreAccessUseEmail.cs), [RestoreAccessUseTel.cs](../Promise.Api/Endpoints/RestoreAccessUseTel.cs).

## 4. Transfers and balance integrity

`POST /sendpromises` checks the sender's JWT and password, requires a positive amount and a different recipient, and checks the sender's balance plus Promise limit. Balance updates and the transaction record are committed together using a serializable database transaction; overflow checks guard the balance calculations. Concurrent operations can result in an HTTP 409 conflict that the caller may retry rather than an unsafe partial transfer.

**Important limitation:** New users still receive the initial Promise limit. Rate limiting does not prevent a determined person from creating accounts over time or across networks and pooling their limits. Eligibility or verification rules would require a separate product and client compatibility decision.

**Code:** [SendPromises.cs](../Promise.Api/Endpoints/SendPromises.cs), [Promo.cs](../Promise.Api/Helpers/Promo.cs).

## 5. Merchant API

The Merchant API is for approved third-party integrations, not the in-app Marketplace. It does not have a separate v2 route in this code.

- **Owner approval:** `/merchant/register` requires the user's JWT and password, and the authenticated database user ID must be in `MerchantRegistration:AllowedUserIds`. An absent or empty allowlist denies registration.
- **Ongoing merchant authentication:** Merchant operations check the API key and secret, `IsActive`, and the owner allowlist. Existing merchant records are not automatically approved. Secrets are generated using cryptographic randomness, stored as salted hashes, and returned only at registration; protect the response and configuration.
- **Payment acceptance:** `POST /pay/{token}` checks the user's JWT and password, matches the URL token to the request token, checks the payment request, and requires the merchant to be active and approved. `GET /pay/{token}` can expose payment-request details to a holder of the token, so payment links should be treated as sensitive.
- **Transactions:** Merchant payments, subscription charges, and refunds use serializable database transactions. A refund checks for a prior refund of the charge. Merchant subscription charges check the merchant's ownership and whether the subscription is active and due.
- **Offboarding:** Removing approval and deactivating the database merchant record blocks future use, but does not itself cancel pending requests or subscriptions. Follow the internal procedure before reactivation or permanent offboarding.

**Code:** [MerchantRegister.cs](../Promise.Api/Endpoints/MerchantRegister.cs), [MerchantAuth.cs](../Promise.Api/Helpers/MerchantAuth.cs), [PayByToken.cs](../Promise.Api/Endpoints/PayByToken.cs), [MerchantChargeSubscription.cs](../Promise.Api/Endpoints/MerchantChargeSubscription.cs), [MerchantRefund.cs](../Promise.Api/Endpoints/MerchantRefund.cs). Procedures and configuration: [merchant-system-internal.md](merchant-system-internal.md); integration details: [merchant-api-guide.md](merchant-api-guide.md).

## 6. Marketplace

The in-app Marketplace is separate from the Merchant API. Its request helper validates the user's JWT, and its listing and transfer routes use the rate limits listed above. A purchase requires the buyer's password and is recorded with its balance movement in a database transaction. The Marketplace guide describes access to private delivery information, returns, and moderation.

**Code:** [MarketplaceRequestRunner.cs](../Promise.Api/Helpers/MarketplaceRequestRunner.cs), [MarketplacePurchases.cs](../Promise.Api/Endpoints/MarketplacePurchases.cs), [MarketplaceRoutes.cs](../Promise.Api/Endpoints/MarketplaceRoutes.cs). See [marketplace-guide.md](marketplace-guide.md).

## 7. Transport and operations

- Outside the Development environment, the API configures HTTPS redirection. Confirm HTTPS enforcement, TLS termination, and proxy behavior in the actual deployment; application redirection is not proof of edge configuration. See [Program.cs](../Promise.Api/Program.cs).
- Keep JWT signing secrets, database credentials, merchant secrets, password hashes, recovery details, and payment tokens out of source control, public logs, tickets, and diagnostic exports. Restrict access to production configuration and records.
- Monitor unusual signup, sign-in, transfer, merchant, and recovery activity; preserve relevant evidence before changing suspicious records. Verify that logging and alerting are enabled in the deployed environment rather than assuming they are.
- Before changing security behavior used by existing apps, assess compatibility and whether versioning or a migration is required. Test the actual web and mobile builds and confirm deployment configuration.

## 8. Outstanding improvements

1. Add stronger signup/identity and initial-credit abuse controls; a CAPTCHA or verified-contact flow would require server verification and may require client changes.
2. Replace legacy contact-based password resets with a possession-verified recovery flow and plan retirement of old clients/routes.
3. Migrate password storage to a standard slow password-hashing scheme and plan safe upgrades of existing hashes.
4. Review username enumeration beyond sign-in and the operational impact of per-IP limits, including proxy and multi-instance behavior.
5. Verify production edge protections, monitoring, and incident-response procedures. This document does not establish that they are configured.
