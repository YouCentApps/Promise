using System.Collections.ObjectModel;
using System.Data;
using System.Net;

namespace Promise.Api.Endpoints;

internal static class MarketplacePurchases
{
    private const int MaximumPageSize = 50;
    private const int MaximumMemoLength = 256;

    public static Task<IResult> Buy(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceBuyRequest>(context, jwtSecret, "Marketplace buy", async (request, buyer, db) =>
        {
            if (request.User?.Password is null || buyer.Salt is null || buyer.Password is null ||
                !MerchantAuth.HashesEqual(Security.GetPasswordHash(request.User.Password, buyer.Salt), buyer.Password))
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status403Forbidden, "Wrong password, sorry!");
            }

            using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);

            var listing = await db.MarketplaceListings.FirstOrDefaultAsync(l => l.Id == request.ListingId).ConfigureAwait(false);
            if (listing is null || listing.StatusId != MarketplaceListingStatus.Active)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status404NotFound, "This item is not available anymore.");
            }
            if (listing.SellerId == buyer.Id)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest, "You cannot buy your own item.");
            }
            if (listing.PriceCents != request.ExpectedPriceCents)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status409Conflict,
                    "The price of this item has changed. Please open it again.");
            }

            var buyerBalance = await db.Balances.FirstOrDefaultAsync(b => b.UserId == buyer.Id).ConfigureAwait(false);
            var buyerLimit = await db.PromiseLimits.FirstOrDefaultAsync(l => l.UserId == buyer.Id).ConfigureAwait(false);
            if (buyerBalance is null || buyerLimit is null || (decimal)buyerBalance.Cents + buyerLimit.Cents < listing.PriceCents)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status403Forbidden,
                    "Sorry! You don't have enough Promises (balance and limit combined) to buy this.");
            }
            var sellerBalance = await db.Balances.FirstOrDefaultAsync(b => b.UserId == listing.SellerId).ConfigureAwait(false);
            if (sellerBalance is null || sellerBalance.Cents > long.MaxValue - listing.PriceCents ||
                buyerBalance.Cents < long.MinValue + listing.PriceCents)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest, "The seller cannot receive Promises right now.");
            }

            var memo = string.IsNullOrWhiteSpace(request.Memo) ? "Marketplace: " + listing.Title : request.Memo.Trim();
            var transfer = CreateTransfer(buyer.Id, listing.SellerId, listing.PriceCents, memo);
            db.PromiseTransactions.Add(transfer);
            buyerBalance.Cents -= listing.PriceCents;
            sellerBalance.Cents += listing.PriceCents;
            if (listing.IsSingleSale)
            {
                listing.StatusId = MarketplaceListingStatus.Sold;
            }
            await db.SaveChangesAsync().ConfigureAwait(false);

            // Title and delivery info are copied so later edits don't change what was bought
            var purchase = new MarketplacePurchase
            {
                ListingId = listing.Id,
                BuyerId = buyer.Id,
                SellerId = listing.SellerId,
                PriceCents = listing.PriceCents,
                Title = listing.Title,
                DeliveryInfo = listing.DeliveryInfo,
                PromiseTransactionId = transfer.Id,
                PurchaseDate = DateTime.UtcNow,
                StatusId = MarketplacePurchaseStatus.Paid
            };
            db.MarketplacePurchases.Add(purchase);
            await db.SaveChangesAsync().ConfigureAwait(false);
            await dbTransaction.CommitAsync().ConfigureAwait(false);

            return Results.Json(new ApiResponseMarketplaceResult { Success = true, Id = purchase.Id });
        });

    public static Task<IResult> Purchases(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceListRequest>(context, jwtSecret, "Marketplace purchases", (request, user, db) =>
            Page(db.MarketplacePurchases.Where(p => p.BuyerId == user.Id), request, user, db));

    public static Task<IResult> Sales(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceListRequest>(context, jwtSecret, "Marketplace sales", (request, user, db) =>
            Page(db.MarketplacePurchases.Where(p => p.SellerId == user.Id), request, user, db));

    public static Task<IResult> PromiseBack(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplacePromiseBackRequest>(context, jwtSecret, "Marketplace promise back", async (request, buyer, db) =>
        {
            var reason = request.Reason?.Trim() ?? "";
            if (reason.Length > AppPolicy.MarketplaceMaximumReasonLength)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest,
                    $"Reason can be up to {AppPolicy.MarketplaceMaximumReasonLength} characters.");
            }

            using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);

            var purchase = await db.MarketplacePurchases
                .FirstOrDefaultAsync(p => p.Id == request.PurchaseId && p.BuyerId == buyer.Id).ConfigureAwait(false);
            if (purchase is null)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status404NotFound, "Purchase not found.");
            }
            if (purchase.StatusId != MarketplacePurchaseStatus.Paid)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest, "Promises were already returned for this purchase.");
            }
            if (DateTime.UtcNow > Deadline(purchase))
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest,
                    $"The {AppPolicy.MarketplacePromiseBackHours} hours to get your Promises back have passed.");
            }

            var buyerBalance = await db.Balances.FirstOrDefaultAsync(b => b.UserId == buyer.Id).ConfigureAwait(false);
            var sellerBalance = await db.Balances.FirstOrDefaultAsync(b => b.UserId == purchase.SellerId).ConfigureAwait(false);
            if (buyerBalance is null || sellerBalance is null ||
                buyerBalance.Cents > long.MaxValue - purchase.PriceCents || sellerBalance.Cents < long.MinValue + purchase.PriceCents)
            {
                MainLogger.LogError("Marketplace promise back impossible, balance unavailable. Purchase ID: " + purchase.Id);
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest, "Promises cannot be returned automatically. Please contact us.");
            }

            // The seller's balance may go below the promise limit: the buyer's protection comes first
            var transfer = CreateTransfer(purchase.SellerId, buyer.Id, purchase.PriceCents, "Promises back: " + purchase.Title);
            db.PromiseTransactions.Add(transfer);
            sellerBalance.Cents -= purchase.PriceCents;
            buyerBalance.Cents += purchase.PriceCents;
            await db.SaveChangesAsync().ConfigureAwait(false);

            purchase.StatusId = MarketplacePurchaseStatus.PromisesBack;
            purchase.PromiseBackDate = DateTime.UtcNow;
            purchase.PromiseBackTransactionId = transfer.Id;
            purchase.PromiseBackReason = reason;
            await db.SaveChangesAsync().ConfigureAwait(false);
            await dbTransaction.CommitAsync().ConfigureAwait(false);

            await NotifyAdmin(context, db, purchase, buyer).ConfigureAwait(false);

            return Results.Json(new ApiResponseMarketplaceResult { Success = true, Id = purchase.Id });
        });

    private static DateTime Deadline(MarketplacePurchase purchase) =>
        DateTime.SpecifyKind(purchase.PurchaseDate, DateTimeKind.Utc).AddHours(AppPolicy.MarketplacePromiseBackHours);

    private static PromiseTransaction CreateTransfer(long senderId, long receiverId, int cents, string memo) => new()
    {
        SenderId = senderId,
        ReceiverId = receiverId,
        Cents = cents,
        Date = DateTime.UtcNow,
        Hash = Security.GetHash(senderId + "-" + receiverId + "-" + cents + "-marketplace-" + DateTime.UtcNow.Ticks),
        IsBlockchain = false,
        Memo = memo.Length > MaximumMemoLength ? memo[..MaximumMemoLength] : memo
    };

    private static async Task<IResult> Page(IQueryable<MarketplacePurchase> query, MarketplaceListRequest request, User user, PromiseDb db)
    {
        var limit = Math.Clamp(request.Limit, 1, MaximumPageSize);
        var rows = await (from p in query
                          join buyer in db.Users on p.BuyerId equals buyer.Id
                          join seller in db.Users on p.SellerId equals seller.Id
                          orderby p.Id descending
                          select new { Purchase = p, BuyerLogin = buyer.Login, SellerLogin = seller.Login })
            .Skip(Math.Max(request.Offset, 0))
            .Take(limit + 1)
            .ToListAsync().ConfigureAwait(false);

        var items = rows.Take(limit).Select(x =>
        {
            var p = x.Purchase;
            var isPaid = p.StatusId == MarketplacePurchaseStatus.Paid;
            return new MarketplacePurchaseInfo
            {
                Id = p.Id,
                ListingId = p.ListingId,
                Title = p.Title,
                PriceCents = p.PriceCents,
                BuyerLogin = x.BuyerLogin,
                SellerLogin = x.SellerLogin,
                DeliveryInfo = isPaid || p.SellerId == user.Id ? p.DeliveryInfo : null,
                PurchaseDate = DateTime.SpecifyKind(p.PurchaseDate, DateTimeKind.Utc),
                PromiseBackDeadline = Deadline(p),
                CanPromiseBack = isPaid && p.BuyerId == user.Id && DateTime.UtcNow <= Deadline(p),
                StatusId = p.StatusId,
                PromiseBackDate = p.PromiseBackDate is null ? null : DateTime.SpecifyKind(p.PromiseBackDate.Value, DateTimeKind.Utc),
                PromiseBackReason = p.PromiseBackReason
            };
        });

        return Results.Json(new ApiResponseMarketplaceList<MarketplacePurchaseInfo>
        {
            Success = true,
            HasMore = rows.Count > limit,
            Items = new Collection<MarketplacePurchaseInfo>([.. items])
        });
    }

    private static async Task NotifyAdmin(HttpContext context, PromiseDb db, MarketplacePurchase purchase, User buyer)
    {
        try
        {
            var sellerLogin = await db.Users.Where(u => u.Id == purchase.SellerId).Select(u => u.Login).FirstOrDefaultAsync().ConfigureAwait(false);
            var sellerSales = await db.MarketplacePurchases.CountAsync(p => p.SellerId == purchase.SellerId).ConfigureAwait(false);
            var sellerReturns = await db.MarketplacePurchases
                .CountAsync(p => p.SellerId == purchase.SellerId && p.StatusId == MarketplacePurchaseStatus.PromisesBack).ConfigureAwait(false);
            var buyerPurchases = await db.MarketplacePurchases.CountAsync(p => p.BuyerId == buyer.Id).ConfigureAwait(false);
            var buyerReturns = await db.MarketplacePurchases
                .CountAsync(p => p.BuyerId == buyer.Id && p.StatusId == MarketplacePurchaseStatus.PromisesBack).ConfigureAwait(false);

            var body = FormattableString.Invariant($"""
                Purchase ID: {purchase.Id}<br>
                Listing ID: {purchase.ListingId} - {WebUtility.HtmlEncode(purchase.Title)}<br>
                Amount: {purchase.PriceCents} YCP<br>
                Bought: {purchase.PurchaseDate:u}, returned: {purchase.PromiseBackDate:u}<br>
                Reason: {WebUtility.HtmlEncode(purchase.PromiseBackReason)}<br><br>
                Seller: {WebUtility.HtmlEncode(sellerLogin)} (ID {purchase.SellerId}) - {sellerReturns} of {sellerSales} sales returned<br>
                Buyer: {WebUtility.HtmlEncode(buyer.Login)} (ID {buyer.Id}) - {buyerReturns} of {buyerPurchases} purchases returned
                """);

            var mailSender = new MailSender(context.RequestServices.GetRequiredService<IOptions<MailSettings>>());
            await mailSender.SendAsync(new MailData([MailSender.SystemEMail], "Marketplace PROMISES BACK: " + sellerLogin, body)).ConfigureAwait(false);
        }
        // The promises are already returned, so a failed notification must not fail the request
        catch (MailSender.EmailSendException ex)
        {
            MainLogger.LogError("Marketplace promise back email failed for purchase " + purchase.Id + ": " + ex.Message);
        }
        catch (System.Data.Common.DbException ex)
        {
            MainLogger.LogError("Marketplace promise back email data failed for purchase " + purchase.Id + ": " + ex.Message);
        }
    }
}
