using Foundation;
using UIKit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.iOS;
using Avalonia.Media;
using ReactiveUI.Avalonia;

namespace Pressio.iOS;

// The UIApplicationDelegate for the application. This class is responsible for launching the 
// User Interface of the application, as well as listening (and optionally responding) to 
// application events from iOS.
[Register("AppDelegate")]
#pragma warning disable CA1711 // Identifiers should not have incorrect suffix
public partial class AppDelegate : AvaloniaAppDelegate<App>
#pragma warning restore CA1711 // Identifiers should not have incorrect suffix
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Sincroniza na nuvem antes de o app ir para segundo plano (tempo limitado — melhor esforço).
        NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.DidEnterBackgroundNotification,
            n => { _ = App.Main?.SyncNowFromHost(); });
        NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.DidBecomeActiveNotification,
            n => { App.Main?.RetryHealthExport(); _ = App.Main?.RunDailyBackup(); });
        return base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .UseReactiveUI(_ => { });
    }
}
