namespace Promise.Api.Endpoints;

internal static class MarketplaceRoutes
{
    public static void MapMarketplace(this WebApplication app, string? jwtSecret)
    {
        var group = app.MapGroup("/marketplace");

        group.MapPost("/browse", async (HttpContext context) => { return await MarketplaceListings.Browse(context, jwtSecret).ConfigureAwait(false); })
            .WithName("MarketplaceBrowse")
            .WithSummary("Browse active listings");

        group.MapPost("/listing", async (HttpContext context) => { return await MarketplaceListings.Get(context, jwtSecret).ConfigureAwait(false); })
            .WithName("MarketplaceGetListing")
            .WithSummary("Get a listing");

        group.MapPost("/my-listings", async (HttpContext context) => { return await MarketplaceListings.Mine(context, jwtSecret).ConfigureAwait(false); })
            .WithName("MarketplaceMyListings")
            .WithSummary("List own listings");

        group.MapPost("/listing/save", async (HttpContext context) => { return await MarketplaceListings.Save(context, jwtSecret).ConfigureAwait(false); })
            .RequireRateLimiting(ApiRateLimits.Listing)
            .WithName("MarketplaceSaveListing")
            .WithSummary("Create or update a listing");

        group.MapPost("/listing/status", async (HttpContext context) => { return await MarketplaceListings.SetStatus(context, jwtSecret).ConfigureAwait(false); })
            .WithName("MarketplaceSetListingStatus")
            .WithSummary("Show, hide or remove own listing");

        group.MapPost("/buy", async (HttpContext context) => { return await MarketplacePurchases.Buy(context, jwtSecret).ConfigureAwait(false); })
            .RequireRateLimiting(ApiRateLimits.Transfer)
            .WithName("MarketplaceBuy")
            .WithSummary("Buy a listing with promises");

        group.MapPost("/purchases", async (HttpContext context) => { return await MarketplacePurchases.Purchases(context, jwtSecret).ConfigureAwait(false); })
            .WithName("MarketplaceMyPurchases")
            .WithSummary("List own purchases");

        group.MapPost("/sales", async (HttpContext context) => { return await MarketplacePurchases.Sales(context, jwtSecret).ConfigureAwait(false); })
            .WithName("MarketplaceMySales")
            .WithSummary("List own sales");

        group.MapPost("/promise-back", async (HttpContext context) => { return await MarketplacePurchases.PromiseBack(context, jwtSecret).ConfigureAwait(false); })
            .RequireRateLimiting(ApiRateLimits.Transfer)
            .WithName("MarketplacePromiseBack")
            .WithSummary("Take promises back within the allowed period");
    }
}
