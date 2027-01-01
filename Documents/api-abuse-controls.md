# API abuse controls

The existing app API routes and JSON request formats remain unchanged. The API applies fixed-window, per-remote-address limits per API process:

| Shared policy | Routes | Limit |
|---|---|---|
| Signup | `/signup` | 5 requests per 10 minutes |
| Sign-in and direct password checks | `/signin`, `/dataupdate`, `/updatecurrencypreference`, `/deleteuser`, `/updatepassword`, `/merchant/register`, `POST /pay/{token}` | 30 requests per 10 minutes |
| Account recovery | `/restoreaccessusesecret`, `/restoreaccessuseemail`, `/restoreaccessusetel` | 10 requests per 10 minutes |
| Transfers | `/sendpromises`, `/marketplace/buy`, `/marketplace/promise-back` | 60 requests per minute |
| Marketplace listings | `/marketplace/listing/save` | 30 requests per 10 minutes |
| Theme preference | `POST /themepreference`, `PUT /themepreference` | 60 requests per minute |

Limits count all requests, including unsuccessful requests. When exceeded, the server returns HTTP 429 with a JSON error and, when available, a `Retry-After` header. Clients may need a later update to present that error clearly. People behind the same address share the limit. Monitor rejected requests and adjust the policy only after considering that impact.

These limits are defense in depth, not identity verification or a substitute for edge bot protection: distributed sources, multiple API instances, and process restarts can weaken them. They use the connection's remote address and do not trust arbitrary forwarded headers. When deploying behind a reverse proxy, verify that the application sees the actual client address through a correctly configured trusted proxy; otherwise users may share a proxy-wide limit. Never trust a client-supplied forwarding header directly. Apply complementary limits at the edge where appropriate.

Sign-in now returns the same HTTP 401 error for an unknown username and a wrong password. This does not eliminate username enumeration: the existing signup and recovery routes still disclose whether an account exists, so changing those contracts requires a compatibility plan.

The signup API enforces the existing app's username and password policy: usernames contain only ASCII letters and digits, with 5 to 50 characters; passwords are 8 to 40 characters and must contain uppercase, lowercase, a digit, and a special character accepted by the app. Existing accounts are not renamed or revalidated at sign-in. Direct API clients that previously sent values outside this policy must adjust; current app forms already enforce it.

New accounts still receive the existing initial Promise limit. Rate limiting does not prevent a determined person from creating accounts over time or from multiple networks, or pooling their limits. Preventing that requires a separately designed eligibility/verification policy and potentially client changes.

Secret-word recovery additionally locks that account's secret-word recovery for ten minutes after three incorrect attempts, regardless of source address. This limit is stored in the database; email or telephone recovery does not reset it. It may temporarily inconvenience a targeted user, who can still use another recovery method.

Legacy recovery endpoints remain available for existing clients. The email and phone recovery endpoints reset passwords when the supplied contact information matches, before confirming possession of that contact method. The email endpoint sends the new password to the saved email; the phone endpoint asks an administrator to deliver it. Someone who knows a user's contact information can therefore trigger unwanted resets and lock the user out, even without receiving the password. Rate limiting does not eliminate that risk. A possession-verified recovery flow and retirement or disabling of these legacy endpoints require a coordinated client migration.
