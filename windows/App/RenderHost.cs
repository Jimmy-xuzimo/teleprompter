using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Teleprompter;

internal sealed class RenderHost : Grid, IDisposable
{
    private const string Host = "teleprompter.local";
    private const string Page = "https://teleprompter.local/index.html";
    private readonly Grid blackout = new() { Background = Brushes.Black, IsHitTestVisible = false };
    private readonly DispatcherTimer deadline = new() { Interval = TimeSpan.FromSeconds(15) };
    private WebView2CompositionControl? browser;
    private bool disposed;
    public bool Ready { get; private set; }
    public event Action<RenderHost, JsonElement>? Received;
    public event Action<RenderHost, string>? Failed;

    public RenderHost()
    {
        Background = new SolidColorBrush(Color.FromRgb(18, 19, 21));
        IsHitTestVisible = false;
        InputMethod.SetIsInputMethodEnabled(this, false);
        Children.Add(blackout);
        deadline.Tick += (_, _) => Fail("提词预览初始化超时。");
    }

    public async Task StartAsync(CoreWebView2Environment environment)
    {
        if (disposed) return;
        Ready = false;
        deadline.Stop();
        SetBlack(true);
        StopBrowser();
        var view = new WebView2CompositionControl { Focusable = false, AllowDrop = false, IsTabStop = false };
        browser = view;
        Children.Insert(0, view);
        deadline.Start();
        try
        {
            await view.EnsureCoreWebView2Async(environment);
            if (disposed || browser != view) return;
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "Render"), CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.NavigationCompleted += (_, e) => { if (browser == view && !e.IsSuccess) Fail("无法加载提词排版资源。" ); };
            core.ProcessFailed += (_, e) => { if (browser == view) Fail($"提词渲染组件发生错误（{e.ProcessFailedKind}）。"); };
            core.WebMessageReceived += (_, e) =>
            {
                if (browser != view || e.Source != Page) return;
                try
                {
                    using var json = JsonDocument.Parse(e.WebMessageAsJson);
                    var item = json.RootElement;
                    if (!item.TryGetProperty("type", out var kind)) return;
                    if (kind.GetString() == "ready") { deadline.Stop(); Ready = true; }
                    Received?.Invoke(this, item);
                }
                catch (JsonException) { Fail("提词渲染组件返回了无效数据。"); }
            };
            core.Navigate(Page);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        { if (browser == view) Fail($"无法打开提词渲染组件。{ex.Message}"); }
    }

    public void SetBlack(bool value) => blackout.Visibility = value ? Visibility.Visible : Visibility.Collapsed;

    public void Send<T>(T message)
    {
        if (!Ready || browser?.CoreWebView2 is not { } core) return;
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(message, StateStore.Json)); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        { Fail("与提词渲染组件的连接已关闭。"); }
    }

    private void Fail(string reason)
    {
        Ready = false;
        deadline.Stop();
        SetBlack(true);
        Failed?.Invoke(this, reason);
    }

    private void StopBrowser()
    {
        if (browser is not { } view) return;
        browser = null;
        Children.Remove(view);
        view.Dispose();
    }

    public void Dispose()
    {
        disposed = true;
        deadline.Stop();
        Ready = false;
        StopBrowser();
    }
}
