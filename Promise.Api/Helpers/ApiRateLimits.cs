using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Promise.Api.Helpers;

internal static class ApiRateLimits
{
    public const string Signup = "signup";
    public const string Signin = "signin";
    public const string Recovery = "recovery";
    public const string Transfer = "transfer";
    public const string Listing = "listing";
    public const string Theme = "theme";

    public static void Configure(RateLimiterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddPolicy(Signup, context => PerAddress(context, Signup, 5, TimeSpan.FromMinutes(10)));
        options.AddPolicy(Signin, context => PerAddress(context, Signin, 30, TimeSpan.FromMinutes(10)));
        options.AddPolicy(Recovery, context => PerAddress(context, Recovery, 10, TimeSpan.FromMinutes(10)));
        options.AddPolicy(Transfer, context => PerAddress(context, Transfer, 60, TimeSpan.FromMinutes(1)));
        options.AddPolicy(Listing, context => PerAddress(context, Listing, 30, TimeSpan.FromMinutes(10)));
        options.AddPolicy(Theme, context => PerAddress(context, Theme, 60, TimeSpan.FromMinutes(1)));
        options.OnRejected = async (rejection, cancellationToken) =>
        {
            var response = rejection.HttpContext.Response;
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            }
            await response.WriteAsJsonAsync(new { success = false, error = "Too many requests. Please try again later." }, cancellationToken).ConfigureAwait(false);
        };
    }

    private static RateLimitPartition<string> PerAddress(HttpContext context, string policy, int limit, TimeSpan window)
    {
        var address = context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(policy + ":" + address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }
}
