using System.Windows;
namespace DexterRiskGate.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        UiTheme.Initialize(Resources);
        base.OnStartup(e);
    }
}
