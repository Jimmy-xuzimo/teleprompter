using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Teleprompter;

public partial class App : Application
{
    private StateStore? store;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var path = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"))
                ? Path.Combine(AppContext.BaseDirectory, "Data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Teleprompter");
            if (e.Args.Length == 2 && e.Args[0] == "--data-dir")
                path = Path.GetFullPath(e.Args[1]);
            store = new StateStore(path);
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException)
            {
                var installer = Path.Combine(AppContext.BaseDirectory, "MicrosoftEdgeWebView2RuntimeInstallerX64.exe");
                var hasOfflineInstaller = File.Exists(installer);
                const string downloadPage = "https://developer.microsoft.com/microsoft-edge/webview2/#download";
                var nextStep = hasOfflineInstaller ? "打开同目录的离线安装程序" : "访问 Microsoft 下载页";
                if (MessageBox.Show($"提词器需要 Microsoft Edge WebView2 x64。是否{nextStep}？安装后请重新启动提词器。",
                    "安装运行组件", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo(hasOfflineInstaller ? installer : downloadPage) { UseShellExecute = true });
                Shutdown(2);
                return;
            }
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(path, "WebView"));
            var loaded = store.Load();
            MainWindow = new MainWindow(store, loaded.State, environment, loaded.Message);
            MainWindow.Closed += async (_, _) =>
            {
                // Let native input and renderer callbacks drain after closing the last window.
                await Task.Delay(180);
                Shutdown();
            };
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法启动提词器。请确认数据目录可写，且同一数据目录只打开一个实例。\n\n{ex.Message}", "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        store?.Dispose();
        base.OnExit(e);
    }
}
