using System.Diagnostics.CodeAnalysis;
using Foundation;

namespace Promise.Native;

[SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "The app delegate is registered with the iOS runtime.")]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "AppDelegate follows the iOS application delegate convention.")]
[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
