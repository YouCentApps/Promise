using System.Collections.ObjectModel;

namespace Promise.Api.Endpoints;

internal static class MarketplaceListings
{
    private const int MaximumPageSize = 50;

    public static Task<IResult> Browse(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceListRequest>(context, jwtSecret, "Marketplace browse", async (request, user, db) =>
        {
            var query = db.MarketplaceListings.Where(l => l.StatusId == MarketplaceListingStatus.Active);
            var search = request.Search?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(l => l.Title!.Contains(search) || l.Description!.Contains(search));
            }
            return await Page(query, request, user, db, includeDeliveryInfo: false).ConfigureAwait(false);
        });

    public static Task<IResult> Mine(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceListRequest>(context, jwtSecret, "Marketplace my listings", async (request, user, db) =>
        {
            var query = db.MarketplaceListings.Where(l => l.SellerId == user.Id && l.StatusId != MarketplaceListingStatus.Removed);
            return await Page(query, request, user, db, includeDeliveryInfo: true).ConfigureAwait(false);
        });

    public static Task<IResult> Get(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceListingRequest>(context, jwtSecret, "Marketplace get listing", async (request, user, db) =>
        {
            var listing = await db.MarketplaceListings.FirstOrDefaultAsync(l => l.Id == request.ListingId).ConfigureAwait(false);
            var isOwn = listing?.SellerId == user.Id;
            if (listing is null || listing.StatusId == MarketplaceListingStatus.Removed ||
                (!isOwn && listing.StatusId != MarketplaceListingStatus.Active))
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status404NotFound, "This item is not available.");
            }
            var sellerLogin = await db.Users.Where(u => u.Id == listing.SellerId).Select(u => u.Login).FirstOrDefaultAsync().ConfigureAwait(false);
            return Results.Json(new ApiResponseMarketplaceListing
            {
                Success = true,
                Listing = ToInfo(listing, sellerLogin, user, includeDeliveryInfo: isOwn)
            });
        });

    public static Task<IResult> Save(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceSaveListingRequest>(context, jwtSecret, "Marketplace save listing", async (request, user, db) =>
        {
            var validationError = Validate(request);
            if (validationError is not null)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest, validationError);
            }

            MarketplaceListing? listing;
            if (request.ListingId == 0)
            {
                var count = await db.MarketplaceListings
                    .CountAsync(l => l.SellerId == user.Id && l.StatusId != MarketplaceListingStatus.Removed).ConfigureAwait(false);
                if (count >= AppPolicy.MarketplaceMaximumListingsPerUser)
                {
                    return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest,
                        "You have reached the maximum number of items. Please remove some first.");
                }
                listing = new MarketplaceListing
                {
                    SellerId = user.Id,
                    StatusId = MarketplaceListingStatus.Active,
                    CreatedDate = DateTime.UtcNow
                };
                db.MarketplaceListings.Add(listing);
            }
            else
            {
                listing = await db.MarketplaceListings
                    .FirstOrDefaultAsync(l => l.Id == request.ListingId && l.SellerId == user.Id).ConfigureAwait(false);
                if (listing is null || listing.StatusId == MarketplaceListingStatus.Removed)
                {
                    return MarketplaceRequestRunner.Error(context, StatusCodes.Status404NotFound, "Item not found.");
                }
                if (listing.StatusId == MarketplaceListingStatus.Blocked)
                {
                    return MarketplaceRequestRunner.Error(context, StatusCodes.Status403Forbidden,
                        "This item was blocked by moderation. Please contact us.");
                }
                listing.UpdatedDate = DateTime.UtcNow;
            }

            listing.Title = request.Title!.Trim();
            listing.Description = request.Description?.Trim() ?? "";
            listing.LinkUrl = request.LinkUrl;
            listing.PriceCents = request.PriceCents;
            listing.DeliveryInfo = request.DeliveryInfo!.Trim();
            listing.IsSingleSale = request.IsSingleSale;
            await db.SaveChangesAsync().ConfigureAwait(false);

            return Results.Json(new ApiResponseMarketplaceResult { Success = true, Id = listing.Id });
        });

    public static Task<IResult> SetStatus(HttpContext context, string? jwtSecret) =>
        MarketplaceRequestRunner.Run<MarketplaceListingStatusRequest>(context, jwtSecret, "Marketplace listing status", async (request, user, db) =>
        {
            if (request.StatusId is not (MarketplaceListingStatus.Active or MarketplaceListingStatus.Hidden or MarketplaceListingStatus.Removed))
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status400BadRequest, "Wrong status.");
            }
            var listing = await db.MarketplaceListings
                .FirstOrDefaultAsync(l => l.Id == request.ListingId && l.SellerId == user.Id).ConfigureAwait(false);
            if (listing is null || listing.StatusId == MarketplaceListingStatus.Removed)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status404NotFound, "Item not found.");
            }
            if (listing.StatusId == MarketplaceListingStatus.Blocked)
            {
                return MarketplaceRequestRunner.Error(context, StatusCodes.Status403Forbidden,
                    "This item was blocked by moderation. Please contact us.");
            }
            listing.StatusId = request.StatusId;
            listing.UpdatedDate = DateTime.UtcNow;
            await db.SaveChangesAsync().ConfigureAwait(false);
            return Results.Json(new ApiResponseMarketplaceResult { Success = true, Id = listing.Id });
        });

    private static string? Validate(MarketplaceSaveListingRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > AppPolicy.MarketplaceMaximumTitleLength)
        {
            return $"Title is required, up to {AppPolicy.MarketplaceMaximumTitleLength} characters.";
        }
        if (request.Description?.Trim().Length > AppPolicy.MarketplaceMaximumDescriptionLength)
        {
            return $"Description can be up to {AppPolicy.MarketplaceMaximumDescriptionLength} characters.";
        }
        if (request.LinkUrl is not null &&
            (!request.LinkUrl.IsAbsoluteUri ||
             (request.LinkUrl.Scheme != Uri.UriSchemeHttps && request.LinkUrl.Scheme != Uri.UriSchemeHttp) ||
             request.LinkUrl.AbsoluteUri.Length > AppPolicy.MarketplaceMaximumLinkLength))
        {
            return $"Link must start with http:// or https:// and be up to {AppPolicy.MarketplaceMaximumLinkLength} characters.";
        }
        if (request.PriceCents < 1 || request.PriceCents > AppPolicy.MarketplaceMaximumPriceCents)
        {
            return $"Price must be from 1 to {AppPolicy.MarketplaceMaximumPriceCents} YCP.";
        }
        if (string.IsNullOrWhiteSpace(request.DeliveryInfo) ||
            request.DeliveryInfo.Trim().Length > AppPolicy.MarketplaceMaximumDeliveryInfoLength)
        {
            return $"Information for the buyer is required, up to {AppPolicy.MarketplaceMaximumDeliveryInfoLength} characters.";
        }
        return null;
    }

    private static async Task<IResult> Page(IQueryable<MarketplaceListing> query, MarketplaceListRequest request,
        User user, PromiseDb db, bool includeDeliveryInfo)
    {
        var limit = Math.Clamp(request.Limit, 1, MaximumPageSize);
        var rows = await query
            .Join(db.Users, l => l.SellerId, u => u.Id, (l, u) => new { Listing = l, u.Login })
            .OrderByDescending(x => x.Listing.Id)
            .Skip(Math.Max(request.Offset, 0))
            .Take(limit + 1)
            .ToListAsync().ConfigureAwait(false);

        return Results.Json(new ApiResponseMarketplaceList<MarketplaceListingInfo>
        {
            Success = true,
            HasMore = rows.Count > limit,
            Items = new Collection<MarketplaceListingInfo>(
                [.. rows.Take(limit).Select(x => ToInfo(x.Listing, x.Login, user, includeDeliveryInfo))])
        });
    }

    private static MarketplaceListingInfo ToInfo(MarketplaceListing listing, string? sellerLogin, User user, bool includeDeliveryInfo) => new()
    {
        Id = listing.Id,
        SellerLogin = sellerLogin,
        Title = listing.Title,
        Description = listing.Description,
        LinkUrl = listing.LinkUrl,
        PriceCents = listing.PriceCents,
        DeliveryInfo = includeDeliveryInfo && listing.SellerId == user.Id ? listing.DeliveryInfo : null,
        IsSingleSale = listing.IsSingleSale,
        StatusId = listing.StatusId,
        IsOwn = listing.SellerId == user.Id,
        CreatedDate = DateTime.SpecifyKind(listing.CreatedDate, DateTimeKind.Utc)
    };
}
