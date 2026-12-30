using Microsoft.Maui.LifecycleEvents;

namespace Promise.Native.Services;

// MAUI does not forward Android App Links or iOS Universal Links by itself
internal static class AppLinkLifecycle
{
    public static void Register(ILifecycleBuilder events, PaymentLinks paymentLinks)
    {
#if ANDROID
        events.AddAndroid(android => android
            .OnCreate((activity, savedInstanceState) =>
            {
                // A restored or "recent apps" activity keeps the old intent, which must not reopen the payment
                if (savedInstanceState is null
                    && activity.Intent is { } intent
                    && !intent.Flags.HasFlag(Android.Content.ActivityFlags.LaunchedFromHistory))
                {
                    Open(paymentLinks, intent);
                }
            })
            .OnNewIntent((_, intent) => Open(paymentLinks, intent)));
#elif IOS
        events.AddiOS(ios => ios
            .SceneWillConnect((_, _, options) =>
            {
                foreach (var activity in options.UserActivities.ToArray<Foundation.NSUserActivity>())
                {
                    Open(paymentLinks, activity);
                }
            })
            .SceneContinueUserActivity((_, activity) => Open(paymentLinks, activity))
            .ContinueUserActivity((_, activity, _) => Open(paymentLinks, activity)));
#endif
    }

#if ANDROID
    private static void Open(PaymentLinks paymentLinks, Android.Content.Intent? intent)
    {
        if (intent?.Action == Android.Content.Intent.ActionView
            && Uri.TryCreate(intent.DataString, UriKind.Absolute, out var link))
        {
            paymentLinks.TryOpen(link);
        }
    }
#elif IOS
    private static bool Open(PaymentLinks paymentLinks, Foundation.NSUserActivity? activity)
    {
        return activity?.ActivityType == Foundation.NSUserActivityType.BrowsingWeb
            && Uri.TryCreate(activity.WebPageUrl?.AbsoluteString, UriKind.Absolute, out var link)
            && paymentLinks.TryOpen(link);
    }
#endif
}
