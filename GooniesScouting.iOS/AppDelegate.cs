using Avalonia;
using Avalonia.iOS;
using Foundation;
using GooniesScouting.Core;

namespace GooniesScouting.iOS;

[Register("AppDelegate")]
public partial class AppDelegate : AvaloniaAppDelegate<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }
}
