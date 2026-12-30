using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Promise.Comp;

public partial class PaymentLinks
{
    private string? pendingRoute;

    public event EventHandler? PendingRouteChanged;

    public static bool TryGetRoute(string path, [NotNullWhen(true)] out string? route)
    {
        ArgumentNullException.ThrowIfNull(path);
        route = PayPath().IsMatch(path) ? path : null;
        return route is not null;
    }

    public bool TryOpen(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!link.IsAbsoluteUri
            || link.Scheme != Uri.UriSchemeHttps
            || !string.Equals(link.Host, new Uri(Api.UrlProd).Host, StringComparison.OrdinalIgnoreCase)
            || !TryGetRoute(link.AbsolutePath, out var route))
        {
            return false;
        }

        Interlocked.Exchange(ref pendingRoute, route);
        PendingRouteChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public string? TakePendingRoute() => Interlocked.Exchange(ref pendingRoute, null);

    [GeneratedRegex(@"^/pay/[A-Za-z0-9_-]{1,128}/?\z")]
    private static partial Regex PayPath();
}
