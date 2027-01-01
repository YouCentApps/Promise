# Promise Merchant & Payment System — Internal Reference
**Version:** 1.2  
**Date:** 2026-12-28
**Audience:** Developers, Support, Internal Operations

---

## 1. Overview

The Merchant & Payment System extends the Promise platform to allow explicitly approved registered Promise users to become a **merchant**. Merchants can:

- Create **one-time payment requests** (checkout sessions) that a buyer pays once.
- Create **subscription payment requests** that, once accepted by a buyer, can be charged repeatedly on a defined interval.
- **Refund** any charge transaction they have issued.
- Query their own payment requests, subscriptions, and transaction history.

Buyers (regular Promise users) can:

- View payment request details via a link/token (no login required to view).
- Pay a payment request (login required) — either as a one-time payment or by subscribing.
- View and cancel their own active subscriptions.

All money movement happens through the existing **PromiseTransactions** and **Balances** tables. Merchant records layer on top without changing core transfer logic.

---

## 2. Database Schema — New Tables

All new tables are described in `db.sql`. Below is a summary for quick reference.

### Lookup Tables (seed data, do not change at runtime)

| Table | Values |
|---|---|
| `MerchantPaymentRequestTypes` | 1 = OneTime, 2 = Subscription |
| `MerchantPaymentRequestStatuses` | 1 = Pending, 2 = Completed, 3 = Expired, 4 = Cancelled |
| `MerchantSubscriptionStatuses` | 1 = Active, 2 = Cancelled, 3 = Expired |
| `MerchantTransactionTypes` | 1 = Charge, 2 = Refund |

### `Merchants`
One row per merchant. `UserId` is a FK to `Users`. Contains `ApiKey` (plain, unique), `ApiSecretHash` + `Salt` (hashed like a password), `IsActive` flag.

### `MerchantPaymentRequests`
One row per checkout session created by a merchant. Key fields:
- `Token` — 64-char unique URL-safe string, used in payment links (`/pay/{token}`).
- `TypeId` — 1 = one-time, 2 = subscription.
- `StatusId` — starts at 1 (Pending), moves to 2 (Completed) once paid.
- `IntervalDays` — required for subscriptions; how many days between charges.
- `SubscriptionExpiresDate` — optional hard expiry for subscriptions.
- `ExpiresDate` — optional expiry for the payment request itself (before anyone pays).
- `CallbackUrl` — optional URL the merchant's system can poll/use after payment.

### `MerchantSubscriptions`
Created when a buyer accepts a subscription payment request. Key fields:
- `SubscriberId` — the buyer's `UserId`.
- `NextChargeDate` — updated after each successful charge.
- `StatusId` — Active (1) → Cancelled (2) by user, or Expired (3) by system/merchant.

### `MerchantTransactions`
Audit log. Every charge and refund gets one row. Always linked to a `PromiseTransaction` (which is the actual balance movement record).

---

## 3. How Merchant Authentication Works

Merchant API endpoints (create payment request, charge subscription, refund, queries) use **ApiKey + ApiSecret** authentication — separate from user JWT tokens.

- `ApiKey` is stored in plain text in `Merchants.ApiKey` and is used only to look up the record.
- `ApiSecret` is **never stored**. Only its hash (`ApiSecretHash`) is stored, computed as:  
  `SHA256(SHA256(apiSecret) + salt)`  
  (same algorithm as user passwords, via `Security.GetPasswordHash`).
- Both values are 64-character hex strings generated from 32 cryptographically random bytes.
- Authentication helper: `MerchantAuth.Authenticate` returns the merchant only if credentials are valid, the record is active, and its user ID is on the current owner allowlist.

**The ApiSecret is shown exactly once** — in the response to `POST /merchant/register`. It cannot be recovered; a new key pair would need to be generated if lost (not yet implemented — see Section 8).

---

## 4. How to Onboard a New Merchant (Current Manual Process)

There is no admin UI and registration is default-deny. An owner must verify the account out of band and explicitly add its existing database `Users.Id` to the server's `MerchantRegistration:AllowedUserIds` configuration, for example:

```json
{ "MerchantRegistration": { "AllowedUserIds": [ "123456", "234567" ] } }
```

Use trusted deployment configuration (e.g. environment variables `MerchantRegistration__AllowedUserIds__0=123456` and `MerchantRegistration__AllowedUserIds__1=234567`), not client-supplied names or IDs. Missing or empty configuration denies everyone. Protect configuration write access and account credentials. The same allowlist is required for every merchant-authenticated operation and for accepting payment tokens, including records that already exist. `IsActive` must also be true. Existing active rows are not automatically trusted: audit each account before adding its ID.

The approved user signs in and calls `POST /merchant/register` with their own JWT, login, password, merchant name and optional website. Both JWT and account password are verified; the authenticated database user ID is checked against the allowlist. Unapproved users receive `403`. On success, the API secret is returned only once; store it securely. Keep the approved ID on the allowlist for as long as the merchant is authorized.

### Offboarding

Set `Merchants.IsActive = 0` using a controlled database operation, and remove the ID from the allowlist using trusted deployment configuration. An inactive merchant cannot authenticate, create requests, charge, refund, or accept pending payment tokens. In-flight payments and database deactivation serialize: transactions committed before deactivation remain valid, while subsequent attempts fail. Configuration changes alone do not synchronize with in-flight operations and may require deployment/reload; use database deactivation to establish the offboarding boundary. Deactivation does not cancel subscriptions or pending requests; reactivation may make unexpired pending requests and active subscriptions usable again. For permanent offboarding, also cancel pending requests and subscriptions in the database, and reconcile outstanding balances/refunds. Never delete or alter transaction audit records. Key rotation is not implemented.


## 5. API Endpoints Reference

**Base URL (production):** `https://promiseapi.azurewebsites.net`  
**Base URL (dev):** `http://localhost:7800`

All request/response bodies are `application/json`. All amounts are in **YCP cents** (1 USD = 100 YCP = 10000 cents; 1 YCP = 1 cent in the system).

### Auth Types
- **User JWT** — `Authorization: Bearer <token>` header, obtained from `/signin`.
- **Merchant API Auth** — `ApiKey` + `ApiSecret` fields in the request body JSON.

---

### `POST /merchant/register`
Register an existing Promise user as a merchant.

**Auth:** User JWT  
**Request body:**
```json
{
  "user": { "login": "string", "password": "string" },
  "merchantName": "string",
  "website": "string | null"
}
```
**Success response `200`:**
```json
{
  "success": true,
  "userId": 123456,
  "name": "Acme Store",
  "website": "https://acme.example.com",
  "apiKey": "abc...64chars",
  "apiSecret": "xyz...64chars",
  "isActive": true
}
```
**Notes:** Owner approval via configured user ID and the correct account password are required; `403` if not approved, `401` if credentials are invalid, `409` if already a merchant. `apiSecret` is returned **only once**.

---

### `POST /merchant/payment-request`
Create a payment request (checkout session).

**Auth:** Merchant API Auth (in body)  
**Request body:**
```json
{
  "auth": { "apiKey": "...", "apiSecret": "..." },
  "amountCents": 1000,
  "description": "Order #42",
  "typeId": 1,
  "callbackUrl": "https://mysite.com/webhook",
  "expiresDate": "2025-08-01T00:00:00Z",
  "intervalDays": null,
  "subscriptionExpiresDate": null
}
```
`typeId`: 1 = OneTime, 2 = Subscription. For subscriptions, `intervalDays` is required (1–36500). Expiry dates must be in the future; one-time requests cannot include subscription fields. Description is limited to 247 characters.

**Success response `200`:**
```json
{
  "success": true,
  "id": 7,
  "token": "abc...64chars",
  "paymentUrl": "/pay/abc...64chars",
  "amountCents": 1000,
  "description": "Order #42",
  "typeId": 1,
  "statusId": 1,
  "createdDate": "2025-07-14T10:00:00Z",
  "expiresDate": null,
  "intervalDays": null,
  "subscriptionExpiresDate": null
}
```
**Notes:** Build the full payment URL as `<base_url>/pay/<token>`. Share this link with the buyer.

---

### `GET /pay/{token}`
Get public details of a payment request. No authentication required.

Requests that accept `text/html` (a browser) are redirected to the web app's `/pay/{token}` page. The web app address comes from the `WebApp:Url` setting (environment variable `WebApp__Url`).

**Response `200`:**
```json
{
  "success": true,
  "merchantName": "Acme Store",
  "amountCents": 1000,
  "description": "Order #42",
  "typeId": 1,
  "statusId": 1,
  "intervalDays": null
}
```
Returns `success: false` with an error message if the request is not found, not pending, or expired. `statusId` is still returned even on failure so the UI can show an appropriate state.

---

### `POST /pay/{token}`
Execute a payment (one-time) or set up a subscription. The token in the URL and body must match exactly.

**Auth:** User JWT  
**Request body:**
```json
{
  "user": { "login": "string", "password": "string", "id": 123456 },
  "token": "abc...64chars"
}
```
**Success response `200`:**
```json
{
  "success": true,
  "subscriptionId": null,
  "promiseTransactionId": 99
}
```
For subscriptions, `subscriptionId` will be set. The `promiseTransactionId` is the ID in `PromiseTransactions` (the actual balance transfer record).

**Business rules enforced:**
- Buyer JWT and account password must be valid; buyer must have sufficient balance.
- Merchant must be active and owner-allowlisted, including at the time of payment.
- Payment request must be `Pending` and not expired.
- Merchant cannot pay their own payment request.

---

### `POST /merchant/subscription/charge`
Charge the next interval on an active subscription. **The merchant must call this proactively** (cron/scheduler); the system does not auto-charge.

**Auth:** Merchant API Auth (in body)  
**Request body:**
```json
{
  "auth": { "apiKey": "...", "apiSecret": "..." },
  "subscriptionId": 5
}
```
**Success response `200`:**
```json
{
  "success": true,
  "subscriptionId": 5,
  "promiseTransactionId": 102
}
```
**Errors:**
- `400` — subscription not active, `NextChargeDate` has not arrived yet, subscription expired, or insufficient subscriber balance.
- When a subscription is found to be past its `ExpiresDate`, its status is automatically set to `Expired (3)` and the charge is rejected.

---

### `POST /merchant/refund`
Refund a previous charge transaction. Full refund only; partial refunds are not supported in v1.

**Auth:** Merchant API Auth (in body)  
**Request body:**
```json
{
  "auth": { "apiKey": "...", "apiSecret": "..." },
  "merchantTransactionId": 15
}
```
**Success response `200`:**
```json
{
  "success": true,
  "subscriptionId": null,
  "promiseTransactionId": 110
}
```
**Notes:**
- Only `Charge` (TypeId = 1) transactions can be refunded.
- Each charge can be refunded only once. The existing refund transfer memo identifies the original merchant transaction; preserve those audit records and memos.
- Merchant must have sufficient balance to issue the refund.

---

### `POST /merchant/payment-requests`
List the merchant's payment requests (most recent 100).

**Auth:** Merchant API Auth (in body)  
**Request body:** `{ "apiKey": "...", "apiSecret": "..." }`  
**Response:** `{ "success": true, "items": [ ...ApiResponsePaymentRequest... ] }`

---

### `POST /merchant/subscriptions`
List the merchant's subscriptions (most recent 100).

**Auth:** Merchant API Auth (in body)  
**Request body:** `{ "apiKey": "...", "apiSecret": "..." }`  
**Response:** `{ "success": true, "items": [ ...ApiResponseSubscription... ] }`

---

### `POST /merchant/transactions`
List the merchant's transactions (most recent 100).

**Auth:** Merchant API Auth (in body)  
**Request body:** `{ "apiKey": "...", "apiSecret": "..." }`  
**Response:** `{ "success": true, "items": [ ...ApiResponseMerchantTransaction... ] }`

---

### `POST /user/subscriptions`
List the authenticated user's subscriptions (as a subscriber).

**Auth:** User JWT  
**Request body:** `{ "login": "string", "password": "string" }`  
**Response:** `{ "success": true, "items": [ ...ApiResponseSubscription with merchantName... ] }`

---

### `DELETE /user/subscriptions/{subscriptionId}`
Cancel an active subscription (user-initiated).

**Auth:** User JWT  
**Request body:** `{ "login": "string", "password": "string" }`  
**Response:** `{ "success": true }`  
**Notes:** Sets `StatusId = 2 (Cancelled)` and records `CancelledDate`. Only the subscriber can cancel via this endpoint. The merchant can see the cancellation in their subscriptions list.

---

## 6. Client-Side Pages (Blazor + MAUI)

### `/pay/{token}` — Pay.razor (Promise.Comp)
Shared Blazor component used by both the web app and MAUI app.

**Flow:**
1. On load, calls `GET /pay/{token}` to fetch and display payment details (merchant name, amount, description, type).
2. If the user is not signed in, a "Sign In" button redirects to `/signin`; `AppState.ReturnRoute` brings the user back to the payment afterwards.
3. If signed in, user enters their password and clicks "Confirm Payment", which calls `POST /pay/{token}`.
4. On success, a success message is shown along with the `subscriptionId` if a subscription was created.

### `/subscriptions` — Subscriptions.razor (Promise.Comp)
User-facing subscription manager.

**Flow:**
1. Calls `POST /user/subscriptions` to load all subscriptions.
2. Displays a table with merchant name, amount, interval, next charge date, and status.
3. Active subscriptions show a "Cancel" button that calls `DELETE /user/subscriptions/{id}`.

### Deep Links (Promise.Native — MAUI)
Payment links (`https://promiseapi.azurewebsites.net/pay/{token}`) open the native app directly on Android and iOS. Without the app (including Windows and macOS), the browser is redirected to the web app.

- **Android:** Intent filter in `MainActivity.cs` with `AutoVerify = true`, verified by `/.well-known/assetlinks.json` (served by the API). Its SHA256 fingerprint must match the certificate that signs the installed app (with Google Play App Signing, the Play one).
- **iOS:** Associated domains entitlement (`applinks:promiseapi.azurewebsites.net`), verified by `/.well-known/apple-app-site-association` (served by the API). The App ID needs the Associated Domains capability, and the provisioning profile must include it. The `youcent://` URL scheme is declared in `Info.plist` but not handled.
- **Handling:** `AppLinkLifecycle` receives the link and passes it to `PaymentLinks`; `MainLayout` opens the payment page once the startup checks have run.

---

## 7. Key Business Workflows

### Workflow A: One-Time Payment
```
Merchant (backend) → POST /merchant/payment-request (TypeId=1)
                   ← token + paymentUrl

Merchant → shares paymentUrl with buyer (email, website redirect, QR, etc.)

Buyer → opens paymentUrl in browser/app
      → GET /pay/{token} — sees merchant name, amount, description
      → signs in if needed
      → POST /pay/{token} — confirms with password
      ← { success: true, promiseTransactionId: N }

Result:
  - Buyer balance decreases
  - Merchant balance increases
  - MerchantPaymentRequest.StatusId = Completed
  - PromiseTransaction created
  - MerchantTransaction (Charge) created
```

### Workflow B: Subscription Setup + Recurring Charges
```
Merchant (backend) → POST /merchant/payment-request (TypeId=2, intervalDays=30)
                   ← token + paymentUrl

Buyer → opens paymentUrl, signs in, confirms
      → POST /pay/{token}
      ← { success: true, subscriptionId: S, promiseTransactionId: N }

Result (first payment):
  - Balance moved (first interval charged immediately)
  - MerchantSubscription created (StatusId=Active, NextChargeDate = now + intervalDays)
  - MerchantPaymentRequest.StatusId = Completed

Merchant scheduler (every day or on a schedule) → POST /merchant/subscription/charge
  for each active subscription where NextChargeDate <= now:
  ← { success: true, promiseTransactionId: N }

  Result per charge:
    - Balance moved
    - NextChargeDate advanced by intervalDays
    - New MerchantTransaction (Charge) created

Buyer cancels → DELETE /user/subscriptions/{S}
  - MerchantSubscription.StatusId = Cancelled
  - No further charges possible
```

### Workflow C: Refund
```
Merchant (backend) → POST /merchant/refund (merchantTransactionId: T)
                   ← { success: true, promiseTransactionId: N }

Result:
  - Merchant balance decreases
  - Original payer balance increases
  - New PromiseTransaction (reverse) created
  - New MerchantTransaction (Refund) created
```

---

## 8. Known Limitations & Future Work (v1)

| Area | Current State | Future |
|---|---|---|
| Merchant enrollment | Owner-managed user ID allowlist and API registration | Admin tooling |
| API key rotation | Not implemented | Endpoint to regenerate key pair |
| Partial refunds | Not supported | Could be added with `refundAmountCents` field |
| Auto-charging subscriptions | Merchant must call charge endpoint manually | Server-side background scheduler / Azure Function |
| Callback/webhook delivery | `CallbackUrl` is stored but not actively called | Implement HTTP POST to `CallbackUrl` on payment events |
| Pagination | Query endpoints return max 100 records | Add `offset`/`limit` parameters |
| Admin UI for merchants | None | Future admin panel |
| Windows / macOS deep links | Links open the web app | Add when desktop apps need it |

---

### Rollout and concurrency

Payment, subscription charge, and refund use SQL Server serializable transactions for their state checks, both balance updates, and audit records. Other balance-writing paths must use compatible transaction isolation; coordinate the separate `SendPromises` rollout before enabling merchants. SQL Server can abort deadlocks, which return `409` with a retry message; reconcile state before retrying, especially after an ambiguous commit/network failure. These APIs do not provide idempotency keys. Cancellation and offboarding must use database writes, and production rollout requires SQL Server integration/concurrency tests. Existing refund detection relies on the original generated transfer memo; review legacy data before enabling. No merchant API production usage is assumed. Configure rate limits at the gateway for registration, payment tokens, and merchant authentication before exposure; these endpoints do not implement per-merchant abuse throttling.

## 9. Error Response Format

All endpoints return a consistent JSON body on error:
```json
{ "success": false, "error": "Human-readable error message." }
```
HTTP status codes used: `400` Bad Request, `401` Unauthorized, `403` registration not approved, `404` Not Found, `409` Conflict (already a merchant, or a transaction deadlock that can be retried), `500` Server Error.

---

## 10. Useful Queries for Support

```sql
-- Find a merchant by username
SELECT m.*, u.Login
FROM Merchants m
JOIN Users u ON u.Id = m.UserId
WHERE u.Login = 'merchant_username';

-- List all active subscriptions for a merchant
SELECT ms.*, u.Login AS SubscriberLogin
FROM MerchantSubscriptions ms
JOIN Users u ON u.Id = ms.SubscriberId
WHERE ms.MerchantId = <merchant_user_id>
  AND ms.StatusId = 1  -- Active
ORDER BY ms.NextChargeDate;

-- Find all subscriptions due for charge today
SELECT ms.Id, ms.MerchantId, ms.SubscriberId, ms.AmountCents, ms.NextChargeDate
FROM MerchantSubscriptions ms
WHERE ms.StatusId = 1
  AND ms.NextChargeDate <= GETUTCDATE()
ORDER BY ms.NextChargeDate;

-- Transaction history for a merchant (charges and refunds)
SELECT mt.*, u.Login AS PayerLogin
FROM MerchantTransactions mt
JOIN Users u ON u.Id = mt.PayerId
WHERE mt.MerchantId = <merchant_user_id>
ORDER BY mt.Date DESC;

-- Check if a payment request has been paid
SELECT Id, Token, StatusId, CreatedDate, ExpiresDate
FROM MerchantPaymentRequests
WHERE Token = '<token>';
```
