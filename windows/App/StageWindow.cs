using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace Teleprompter;

internal sealed class StageWindow : Window
{
    public RenderHost Render { get; } = new();
    public string Target { get; }

    public StageWindow(Display target, bool activate, CoreWebView2Environment environment)
    {
        Target = target.Id;
        Title = "提词输出";
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = activate;
        InputMethod.SetIsInputMethodEnabled(this, false);
        Background = Brushes.Black;
        Topmost = true;
        Content = Render;
        Width = target.LogicalWidth;
        Height = target.LogicalHeight;
        SourceInitialized += (_, _) => { if (!activate) Displays.NoActivate(this); };
        Loaded += async (_, _) => { Displays.Place(this, target, true); await Render.StartAsync(environment); };
        Closed += (_, _) => Render.Dispose();
    }

    public void Open(Display display)
    {
        Displays.Place(this, display, true);
        Show();
        Displays.Place(this, display, true);
    }
}
