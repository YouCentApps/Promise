using System.Diagnostics.CodeAnalysis;
using Foundation;
using Microsoft.Maui;

namespace Promise.Native;

[SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "The scene delegate is registered with the iOS runtime.")]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "SceneDelegate follows the iOS scene delegate convention.")]
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
}
