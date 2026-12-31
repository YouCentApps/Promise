namespace Promise.Common.Models;

// Marketplace: user-to-user one-time sales inside the app. Not related to the Merchant API.

public static class MarketplaceListingStatus
{
    public const byte Active = 1;
    public const byte Hidden = 2;
    public const byte Removed = 3;
    public const byte Blocked = 4;
    public const byte Sold = 5;
}

public static class MarketplacePurchaseStatus
{
    public const byte Paid = 1;
    public const byte PromisesBack = 2;
}

// Entities

public class MarketplaceListing
{
    public long Id { get; set; }
    public long SellerId { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public Uri? LinkUrl { get; set; }
    public int PriceCents { get; set; }
    public string? DeliveryInfo { get; set; }
    public bool IsSingleSale { get; set; }
    public byte StatusId { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime? UpdatedDate { get; set; }
}

public class MarketplacePurchase
{
    public long Id { get; set; }
    public long ListingId { get; set; }
    public long BuyerId { get; set; }
    public long SellerId { get; set; }
    public int PriceCents { get; set; }
    public string? Title { get; set; }
    public string? DeliveryInfo { get; set; }
    public long PromiseTransactionId { get; set; }
    public DateTime PurchaseDate { get; set; }
    public byte StatusId { get; set; }
    public DateTime? PromiseBackDate { get; set; }
    public long? PromiseBackTransactionId { get; set; }
    public string? PromiseBackReason { get; set; }
}

// Requests

public class MarketplaceRequest
{
    public User? User { get; set; }
}

public class MarketplaceListRequest : MarketplaceRequest
{
    public string? Search { get; set; }
    public int Offset { get; set; }
    public int Limit { get; set; }
}

public class MarketplaceListingRequest : MarketplaceRequest
{
    public long ListingId { get; set; }
}

public class MarketplaceSaveListingRequest : MarketplaceRequest
{
    // 0 creates a new listing
    public long ListingId { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public Uri? LinkUrl { get; set; }
    public int PriceCents { get; set; }
    public string? DeliveryInfo { get; set; }
    public bool IsSingleSale { get; set; }
}

public class MarketplaceListingStatusRequest : MarketplaceRequest
{
    public long ListingId { get; set; }
    public byte StatusId { get; set; }
}

public class MarketplaceBuyRequest : MarketplaceRequest
{
    public long ListingId { get; set; }
    public int ExpectedPriceCents { get; set; }
    public string? Memo { get; set; }
}

public class MarketplacePromiseBackRequest : MarketplaceRequest
{
    public long PurchaseId { get; set; }
    public string? Reason { get; set; }
}

// Responses

public class MarketplaceListingInfo
{
    public long Id { get; set; }
    public string? SellerLogin { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public Uri? LinkUrl { get; set; }
    public int PriceCents { get; set; }
    // Filled only for the seller
    public string? DeliveryInfo { get; set; }
    public bool IsSingleSale { get; set; }
    public byte StatusId { get; set; }
    public bool IsOwn { get; set; }
    public DateTime CreatedDate { get; set; }
}

public class MarketplacePurchaseInfo
{
    public long Id { get; set; }
    public long ListingId { get; set; }
    public string? Title { get; set; }
    public int PriceCents { get; set; }
    public string? BuyerLogin { get; set; }
    public string? SellerLogin { get; set; }
    // Not returned to the buyer after Promises Back
    public string? DeliveryInfo { get; set; }
    public DateTime PurchaseDate { get; set; }
    public DateTime PromiseBackDeadline { get; set; }
    public bool CanPromiseBack { get; set; }
    public byte StatusId { get; set; }
    public DateTime? PromiseBackDate { get; set; }
    public string? PromiseBackReason { get; set; }
}

public class ApiResponseMarketplaceListing : ApiResponse
{
    public MarketplaceListingInfo? Listing { get; set; }
}

public class ApiResponseMarketplaceList<T> : ApiResponse
{
    public System.Collections.ObjectModel.Collection<T>? Items { get; init; }
    public bool HasMore { get; set; }
}

public class ApiResponseMarketplaceResult : ApiResponse
{
    public long Id { get; set; }
}
