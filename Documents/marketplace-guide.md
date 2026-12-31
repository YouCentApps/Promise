# Promise Marketplace — Feature Description
**Version:** 1.0 (prototype)  
**Date:** 2026-12-31  
**Audience:** Developers, Support, Internal Operations

---

## 1. Overview

The Marketplace lets Promise users offer products and services to other users **inside the app** and get paid in YouCent Promises (YCP).

It is **not** part of the Merchant system:

| | Marketplace | Merchant system |
|---|---|---|
| For | Every signed-in user, inside the app | Approved merchants, third-party websites |
| Routes | `/marketplace/*` | `/merchant/*`, `/pay/*` |
| Payments | One-time only | One-time and subscriptions |
| Records | `MarketplaceListings`, `MarketplacePurchases` | `Merchant*` tables |
| Refund | Buyer presses **PROMISES BACK** (48 hours) | Merchant refunds |

A user who is also a merchant uses the Marketplace like everyone else. No merchant transactions are created.

---

## 2. User flow

### Selling
1. **Marketplace → Sell Something**.
2. Fill in:
   - Title (required, up to 100 characters).
   - Description (up to 2000 characters).
   - Link to a photo, video or website (optional, `http`/`https`, up to 512 characters). Photo upload is not supported.
   - Price in YCP, or in the seller's currency. It is always stored in whole YCP.
   - **Private information for the buyer** (required, up to 2000 characters): a code, credentials, or contact details to arrange pickup or shipping.
   - **Sell only once** (optional): for a unique thing or a single-use code. The item becomes *Sold* after the first purchase.
3. **My Items**: edit, hide, show again or remove.

### Buying
1. **Browse** (with search) and open an item.
2. Press **Buy using Promises**. The normal **Send Promises** page opens with the amount and seller locked.
3. Confirm with the password (**Send Promises & Buy**).
4. In one database transaction the Promises are sent and the purchase is recorded. If either fails, neither happens.
5. The seller's private information appears in **My Purchases**. The seller sees the sale in **My Sales**.

There are no in-app messages. All further arrangements happen outside the app.

The usual balance plus promise limit rule applies. Sending Promises to a seller manually does **not** create a purchase.

### Promises Back
- The buyer can press **PROMISES BACK** in **My Purchases** within **48 hours** of the purchase, optionally giving a reason (up to 500 characters, visible to the seller).
- The full amount returns to the buyer immediately. No approval is needed.
- The return is done even if it takes the seller below their promise limit.
- The private information is no longer shown to the buyer (the buyer may already have copied it).
- The seller has no button. A seller who disagrees uses the contact form.
- Every Promises Back sends an email to the system address with the purchase, the reason, and how many sales were returned for that seller and purchases for that buyer.
- A *Sold* item is not put back on sale automatically. The seller can show it again from **My Items**.

---

## 3. Data

Tables are in the Marketplace section at the bottom of `db.sql`.

| Table | Content |
|---|---|
| `MarketplaceListings` | Items offered for sale |
| `MarketplacePurchases` | Purchases, linked to the `PromiseTransactions` rows of the payment and the return |
| `MarketplaceListingStatuses` | Lookup |
| `MarketplacePurchaseStatuses` | Lookup |

Listing statuses: `1` Active, `2` Hidden, `3` Removed, `4` Blocked (moderation), `5` Sold.  
Purchase statuses: `1` Paid, `2` Promises back.

A purchase keeps its own copy of the title, price and private information, so later edits do not change what was bought.

---

## 4. API

All routes are `POST`, need `Authorization: Bearer <token>`, and take JSON containing `user.login`.

| Route | Body (besides `user`) | Purpose |
|---|---|---|
| `/marketplace/browse` | `search`, `offset`, `limit` | Active items |
| `/marketplace/listing` | `listingId` | One item |
| `/marketplace/my-listings` | `offset`, `limit` | Own items |
| `/marketplace/listing/save` | `listingId` (0 = new), `title`, `description`, `linkUrl`, `priceCents`, `deliveryInfo`, `isSingleSale` | Create or edit |
| `/marketplace/listing/status` | `listingId`, `statusId` (1, 2 or 3) | Show, hide, remove |
| `/marketplace/buy` | `listingId`, `expectedPriceCents`, `memo`; also `user.password` | Pay and record the purchase |
| `/marketplace/purchases` | `offset`, `limit` | Own purchases |
| `/marketplace/sales` | `offset`, `limit` | Own sales |
| `/marketplace/promise-back` | `purchaseId`, `reason` | Return the Promises to the buyer |

`limit` is at most 50. `buy` returns HTTP 409 if the price changed since the buyer opened the item.

Private information is returned only to the seller and to buyers with a *Paid* purchase.

Rate limits are listed in [api-abuse-controls.md](api-abuse-controls.md).

---

## 5. Moderation (directly in the database)

There is no admin panel yet. A future one will be a separate app.

```sql
-- Newest items
SELECT TOP 100 l.Id, u.Login, l.Title, l.Description, l.LinkUrl, l.PriceCents, l.StatusId, l.CreatedDate
FROM MarketplaceListings l JOIN Users u ON u.Id = l.SellerId
ORDER BY l.Id DESC;

-- Block an item (the seller cannot edit or show it)
UPDATE MarketplaceListings SET StatusId = 4 WHERE Id = @ListingId;

-- Unblock as hidden, so the seller decides when to show it
UPDATE MarketplaceListings SET StatusId = 2 WHERE Id = @ListingId;

-- Sellers with the most returns
SELECT u.Login, COUNT(*) AS Sales,
	   SUM(CASE WHEN p.StatusId = 2 THEN 1 ELSE 0 END) AS Returned
FROM MarketplacePurchases p JOIN Users u ON u.Id = p.SellerId
GROUP BY u.Login
ORDER BY Returned DESC;
```

Do not delete listings that have purchases, and do not change `MarketplacePurchases.StatusId` by hand: it does not move any Promises.

---

## 6. Account deletion

- A seller cannot delete the account while any sale can still be returned (48 hours).
- After that, items with purchases are kept as *Removed* with their private information cleared. Other items are deleted.
- Purchase records keep their copy of the information, so buyers do not lose it.

---

## 7. Deployment

Run the Marketplace section of `db.sql` on the database **before** deploying the API. The section can be run on its own and more than once. Account deletion also needs these tables.

For existing databases, also run the separate UTC defaults section at the end of `db.sql`. New timestamps are stored and displayed as UTC. Historical user creation dates and ordinary transfers may have been written in the API host's local time; SQL `datetime` does not record their timezone, so they are not automatically converted. Investigate the original host timezone and daylight-saving history before correcting any historical data. Exchange-rate update dates are date-only values, not timestamps.

---

## 8. Prototype limitations

- No automatic content moderation, reporting button, or ability to block a user from selling.
- Buyers can abuse Promises Back after receiving a digital code; the admin email is the only check for now.
- Private information is stored as plain text in the database.
- No photo upload, categories, ratings, quantities or notifications to sellers.
