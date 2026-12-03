using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Teleprompter;
using Word = DocumentFormat.OpenXml.Wordprocessing;

internal static partial class Program
{
    private const int EnduranceMinutes = 10;

    [STAThread]
    public static int Main(string[] args)
    {
        var path = Path.Combine(Path.GetTempPath(), "teleprompter-tests-" + Guid.NewGuid().ToString("N"));
        if (args.Length >= 2 && args[0] == "--extension") return VerifyExtension(Path.GetFullPath(args[1]), args.Contains("--long"));
        if (args.Length >= 2 && args[0] == "--ui") return VerifyUi(Path.GetFullPath(args[1]), args.Contains("--long"), args.Contains("--dual"), args.Contains("--hotplug"));
        Directory.CreateDirectory(path);
        try
        {
            VerifyClock();
            VerifyPacing();
            VerifyStorage(path);
            VerifyImports(path);
            VerifyMarkerEdits();
            Console.WriteLine("PASS: playback clock, 60-minute simulated drift, words-per-minute pacing, blackout, countdown, UTF-8/UTF-16/GB18030, DOCX, Markdown, invalid imports, markers, atomic storage and recovery.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(path, recursive: true); }
    }

    private static void VerifyPacing()
    {
        Check(Pacing.CountUnits("你好，Windows 11! 第二行 → 𠀀") == 8, "count ideographs and groups of Latin letters or digits");
        Near(60, Pacing.UnitsPerMinuteToPixels(12_000, 600, 180));
        Near(120, Pacing.UnitsPerMinuteToPixels(24_000, 600, 180));
        Near(0, Pacing.UnitsPerMinuteToPixels(500, 0, 180));
    }

    private static void VerifyClock()
    {
        var now = 0d;
        var play = new Playback(() => now);
        play.SetLayout(1_100_000, 75, 580, 0);
        play.SetSpeed(64);
        play.Toggle(3);
        now = 2.1;
        Check(play.Countdown == 1 && play.Position == 0, "countdown stays still");
        now = 3.05;
        play.Tick();
        Near(3.2, play.Position);
        now = 240;
        var before = play.Position;
        play.SetSpeed(112);
        Near(before, play.Position);
        now = 3603;
        play.Tick();
        Near(112 * 3363 + 237 * 64, play.Position);
        Near(3600, play.Elapsed);
        play.PrepareLayout();
        before = play.Position;
        now += .2;
        Near(before, play.Position);
        play.SetLayout(1_300_000, 92, 720, 250);
        Near(250, play.Position);
        now += 1;
        Near(362, play.Position);
        play.SetBlack(true);
        now += 10;
        Near(362, play.Position);
        play.SetBlack(false);
        Check(play.Mode == PlayMode.Paused, "blackout restore is paused");
        play.SetManual(true);
        play.Toggle(0);
        now += 60;
        Near(362, play.Position);
        play.Seek(2500);
        Near(2500, play.Position);
        play.SetManual(false);
        play.Seek(play.Max - 112);
        play.Toggle(0);
        now += 10;
        play.Tick();
        Check(play.Mode == PlayMode.Ended && play.Position == play.Max, "ending is clamped");
    }

    private static void VerifyStorage(string path)
    {
        var dir = Path.Combine(path, "storage");
        var backup = Path.Combine(path, "manual.json");
        using (var store = new StateStore(dir))
        {
            var state = store.Load().State;
            var current = state.Scripts[0];
            current.Position = new ReadingAnchor(16, .1);
            current.Draft = "这份草稿没有应用到输出。";
            store.Save(state);
            current.Title = "第二次保存";
            store.Save(state);
            StateStore.Backup(backup, state);
            Throws<IOException>(() => { using var other = new StateStore(dir); });
        }
        Check(StateStore.Read(backup).Scripts[0].Title == "第二次保存", "manual backup uses the latest state");
        var primary = Path.Combine(dir, "workspace.json");
        File.WriteAllText(primary, "{invalid");
        using (var store = new StateStore(dir))
        {
            var recovered = store.Load();
            var script = recovered.State.Scripts[0];
            Check(recovered.Message != null && script.Title == "扩展屏排练示例" && script.Position.Offset == 16 && script.Draft != script.Live, "automatic recovery preserves the draft and on-air version");
            store.Save(recovered.State);
        }
        Check(StateStore.Read(primary).Scripts[0].Position.Offset == 16, "primary replaced after recovery");
        Throws<DirectoryNotFoundException>(() => StateStore.Backup(Path.Combine(path, "missing", "backup.json"), WorkspaceState.Create()));
    }

    private static void VerifyImports(string path)
    {
        const string contents = "你好，Windows。 🚀\n第二行 →";
        var txt = Path.Combine(path, "text.txt");
        File.WriteAllText(txt, contents.Replace("\n", "\r\n"), new UTF8Encoding(false));
        Check(ScriptImport.Read(txt) == contents, "UTF-8 and line endings");
        File.WriteAllText(txt, contents, Encoding.BigEndianUnicode);
        Check(ScriptImport.Read(txt) == contents, "UTF-16 BE");
        File.WriteAllText(txt, contents, Encoding.Unicode);
        Check(ScriptImport.Read(txt) == contents, "UTF-16 LE");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllText(txt, contents, Encoding.GetEncoding("GB18030"));
        Throws<DecoderFallbackException>(() => ScriptImport.Read(txt));
        Check(ScriptImport.Read(txt, true) == contents, "explicit GB18030");
        File.WriteAllText(txt, "   ");
        Throws<InvalidDataException>(() => ScriptImport.Read(txt));

        var md = Path.Combine(path, "script.md");
        File.WriteAllText(md, "# 标题\n\n一段 **正文** &amp; English\n\n1. item one\n2. item [two](https://example.invalid/)\n\n```text\nready\n```");
        var rendered = ScriptImport.Read(md);
        Check(rendered.Contains("标题\n\n一段 正文 & English") && rendered.Contains("2. item two") && rendered.Contains("ready"), "Markdown heading, paragraph, link label and list");

        var docx = Path.Combine(path, "script.docx");
        using (var doc = WordprocessingDocument.Create(docx, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Word.Document(new Word.Body(
                new Word.Paragraph(new Word.Run(new Word.Text("稿件标题"))),
                new Word.Paragraph(new Word.Run(new Word.Text("hello"), new Word.Break(), new Word.Text("下一行"))),
                new Word.Paragraph(new Word.ParagraphProperties(new Word.NumberingProperties(new Word.NumberingLevelReference { Val = 0 })),
                    new Word.Run(new Word.Text("列表项")))));
        }
        Check(ScriptImport.Read(docx) == "稿件标题\nhello\n下一行\n• 列表项", "Word paragraphs, break and list");
        File.WriteAllText(docx, "corrupt");
        try { _ = ScriptImport.Read(docx); throw new ApplicationException("Corrupt DOCX unexpectedly opened."); }
        catch (Exception ex) when (ex is IOException or FileFormatException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException) { }
    }

    private static void VerifyMarkerEdits()
    {
        var marks = new List<Marker> { new("B", 3), new("C", 6) };
        var moved = DraftEdits.MoveMarkers("AA\nBB\nCC", "AA\n中文\nBB\nCC", marks);
        Check(moved[0].Offset == 6 && moved[1].Offset == 9, "markers follow inserted paragraphs");
        moved = DraftEdits.MoveMarkers("AA\nBB\nCC", "AA\nCC", marks);
        Check(moved[1].Offset == 3, "markers follow removed paragraphs");
    }

    private static int VerifyUi(string dir, bool longRun, bool dual, bool hotplug)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(dir);
                using var store = new StateStore(dir);
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(dir, "WebView"));
                var initial = WorkspaceState.Create();
                if (hotplug)
                {
                    var script = initial.Scripts[0];
                    script.Draft = script.Live = string.Concat(Enumerable.Repeat(script.Live + "\n\n", 14));
                }
                if (longRun)
                {
                    const string line = "双屏同步验证。Stage timing → Media 12345。用于覆盖中英文和不同标点换行。\n";
                    var longText = string.Concat(Enumerable.Repeat(line, (100000 + line.Length - 1) / line.Length));
                    Console.WriteLine($"LONG script length {longText.Length} UTF-16 units");
                    initial.Scripts[0].Draft = initial.Scripts[0].Live = longText[..100000];
                    initial.Countdown = 0;
                    initial.Speed = 32;
                    initial.UseWordsPerMinute = false;
                }
                var window = new MainWindow(store, initial, environment, null);
                app.MainWindow = window;
                window.Show();
                T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
                void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                static void KeyIn(Window recipient, Key key)
                {
                    recipient.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(recipient), Environment.TickCount, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                }
                void KeyPress(Key key) => KeyIn(window, key);
                async Task<(Window Stage, WebView2CompositionControl Browser, Display Target)> OpenStage()
                {
                    var box = Find<ComboBox>("DisplayBox");
                    var screens = box.Items.Cast<Display>().ToArray();
                    if (dual) Check(screens.Length >= 2 && box.SelectedItem is Display { Primary: false }, "extended monitor selected");
                    var target = (Display)box.SelectedItem;
                    var thread = GetCurrentThreadId();
                    var prompt = Task.Run(() => ApproveSingleScreenPrompt(thread));
                    Click("StageButton");
                    var stage = app.Windows.OfType<Window>().FirstOrDefault(item => item.Title == "提词输出");
                    Check(stage is not null, "native fullscreen stage opens");
                    var view = ((Grid)stage!.Content).Children.OfType<WebView2CompositionControl>().Single();
                    await WaitUntil(() => view.CoreWebView2 is not null, "stage WebView2 ready");
                    if (!dual) await prompt;
                    await Task.Delay(500);
                    var handle = new WindowInteropHelper(stage).Handle;
                    Check(GetWindowRect(handle, out var rect) && rect.Left == target.X && rect.Top == target.Y &&
                        rect.Right - rect.Left == target.Width && rect.Bottom - rect.Top == target.Height, "stage covers the selected monitor in physical pixels");
                    if (dual)
                    {
                        Check(!stage.IsActive && (GetWindowLongPtr(handle, -20).ToInt64() & 0x08000000) != 0, "secondary output preserves operator focus");
                        Console.WriteLine("DUAL " + string.Join(" | ", screens.Select(d => $"#{d.Number} {d.Name} ({d.X},{d.Y}) {d.Width}x{d.Height} at {d.Scale:P0}")));
                    }
                    return (stage, view, target);
                }
                await WaitUntil(() => Find<Border>("RenderErrorPanel").Visibility == Visibility.Collapsed && Find<Button>("PlayButton").IsEnabled,
                    "preview ready: " + Find<TextBlock>("RenderMessage").Text);
                Check(Find<Slider>("Timeline").IsEnabled, "preview loaded enough text to scroll");
                var browser = ((Grid)Find<Grid>("PreviewContainer").Children[0]).Children.OfType<WebView2CompositionControl>().Single();
                var textOnScreen = await browser.CoreWebView2.ExecuteScriptAsync("document.querySelector('#text').textContent");
                Check(textOnScreen.Length > 100, "rendered text is visible in the actual WebView2 DOM");
                Check(InputMethod.GetIsInputMethodEnabled(Find<TextBox>("DraftBox")) && !InputMethod.GetIsInputMethodEnabled(window),
                    "Chinese input remains enabled in the editor and disabled on operator surfaces");
                if (longRun)
                {
                    var output = dual ? (await OpenStage()).Browser : null;
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    KeyPress(Key.Space);
                    for (var i = 1; i <= EnduranceMinutes; i++)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(60));
                        var progress = Find<Slider>("Timeline").Value;
                        Check(Find<TextBlock>("PlayStateText").Text == "正在滚动" && progress > i * .05, "continuous scrolling");
                        var previewPixels = await PixelOffset(browser);
                        Check(Math.Abs(previewPixels - timer.Elapsed.TotalSeconds * 32) < 120, "render position and elapsed time agree");
                        var outPixels = output is null ? previewPixels : await PixelOffset(output);
                        Check(Math.Abs(outPixels - previewPixels) < 30, "preview and output stay synchronized");
                        Console.WriteLine($"LONG {i:D2} {timer.Elapsed.TotalSeconds:F1}s timeline={progress:F4} preview={previewPixels:F2} output={outPixels:F2}");
                    }
                    KeyPress(Key.Space);
                }
                else
                {
                    KeyPress(Key.Space);
                    await WaitUntil(() => Find<TextBlock>("PlayStateText").Text == "正在滚动", "countdown and key start");
                    await Task.Delay(420);
                    KeyPress(Key.Space);
                    var position = Find<Slider>("Timeline").Value;
                    Check(position > 0 && Find<TextBlock>("PlayStateText").Text == "暂停", "space pauses after motion");
                    KeyPress(Key.Down);
                    await WaitUntil(() => Find<Slider>("Timeline").Value > position, "down key advances");
                    KeyPress(Key.B);
                    await WaitUntil(() => Find<TextBlock>("PlayStateText").Text == "已黑屏", "B blanks preview");
                    KeyPress(Key.B);
                    Check(Find<TextBlock>("PlayStateText").Text == "暂停", "unblank remains paused");
                    KeyPress(Key.Right);
                    Check(initial.WordsPerMinute == 190, "right arrow adjusts WPM in 10-unit increments");
                    var draft = Find<TextBox>("DraftBox");
                    var previous = initial.Scripts[0].Live;
                    draft.AppendText("\n舞台测试新段落。");
                    Check(initial.Scripts[0].Live == previous, "on-air copy does not follow editor");
                    Click("ApplyButton");
                    await WaitUntil(() => initial.Scripts[0].Live.EndsWith("舞台测试新段落。"), "apply updates the on-air copy");
                    var horizontal = Find<StackPanel>("GuideSettings").Children.OfType<CheckBox>().Single(x => (string)x.Content == "水平镜像");
                    horizontal.IsChecked = true;
                    horizontal.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await WaitUntil(() => initial.Style.MirrorX && Find<Button>("PlayButton").IsEnabled, "mirror updates the appearance");
                    await Task.Delay(220);
                    var mirror = await browser.CoreWebView2.ExecuteScriptAsync("getComputedStyle(document.querySelector('#surface')).transform");
                    Check(mirror.Contains("matrix(-1, 0, 0, 1"), "horizontal mirror changes the actual output transform");
                    var vertical = Find<StackPanel>("GuideSettings").Children.OfType<CheckBox>().Single(x => (string)x.Content == "垂直镜像");
                    vertical.IsChecked = true;
                    vertical.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Task.Delay(240);
                    mirror = await browser.CoreWebView2.ExecuteScriptAsync("getComputedStyle(document.querySelector('#surface')).transform");
                    Check(mirror.Contains("matrix(-1, 0, 0, -1"), "horizontal and vertical mirrors are independent");
                    var (stage, stageBrowser, target) = await OpenStage();
                    var stageText = await stageBrowser.CoreWebView2.ExecuteScriptAsync("document.querySelector('#text')?.textContent ?? ''");
                    Check(stageText.Length > 100 && stageBrowser.IsVisible, "stage shows the same on-air content");
                    var stageMirror = await stageBrowser.CoreWebView2.ExecuteScriptAsync("getComputedStyle(document.querySelector('#surface')).transform");
                    Check(stageMirror == mirror, "preview and stage share actual mirroring");
                    var keys = dual ? window : stage;
                    KeyIn(keys, Key.B);
                    await WaitUntil(() => Find<TextBlock>("PlayStateText").Text == "已黑屏", "keyboard blacks out both displays");
                    var isBlack = await stageBrowser.CoreWebView2.ExecuteScriptAsync("!document.querySelector('#black').hidden");
                    Check(isBlack == "true", "stage has a black output");
                    KeyIn(keys, Key.B);
                    if (hotplug)
                    {
                        initial.Countdown = 0;
                        initial.UseWordsPerMinute = false;
                        KeyPress(Key.Space);
                        await WaitUntil(() => Find<Slider>("Timeline").Value > 0 && Find<TextBlock>("PlayStateText").Text == "正在滚动", "rolling before disconnect");
                        Console.WriteLine("WAIT_DISCONNECT " + target.Name);
                        await WaitUntil(() => !app.Windows.Cast<Window>().Contains(stage) &&
                            Find<TextBlock>("PlayStateText").Text == "暂停", "hot unplug closes and pauses", 2400);
                        var saved = Find<Slider>("Timeline").Value;
                        Check(saved > 0, "reading position survives disconnect");
                        Console.WriteLine("WAIT_RECONNECT " + target.Name);
                        await WaitUntil(() => Find<ComboBox>("DisplayBox").Items.Cast<Display>().Any(item => item.Id == target.Id), "monitor reconnects", 2400);
                        Check(!app.Windows.OfType<Window>().Any(item => item.Title == "提词输出"), "reconnecting keeps the stage closed");
                        var reopened = await OpenStage();
                        Check(reopened.Target.Id == target.Id && Find<TextBlock>("PlayStateText").Text == "暂停", "manual reopen selects the same monitor and stays paused");
                        stage = reopened.Stage;
                        Console.WriteLine("PASS: physical hot unplug, pause, position retention, reconnect and manual reopen.");
                    }
                    KeyIn(keys, Key.Escape);
                    Check(!app.Windows.Cast<Window>().Contains(stage) && Find<TextBlock>("PlayStateText").Text == "暂停", "Escape closes native fullscreen and pauses");
                    Click("EnqueueButton");
                    Check(initial.Queue.Count == 1, "queue editing");
                    await Task.Delay(600);
                    Check(StateStore.Read(Path.Combine(dir, "workspace.json")).Style.MirrorX, "workspace persisted after UI edits");
                }
                Console.WriteLine(longRun ? $"PASS: {EnduranceMinutes}-minute WPF and WebView2 continuous scrolling." :
                    $"PASS: actual WebView2 preview and {(dual ? "dual-display" : "single-screen")} fullscreen, countdown, shortcuts, blackout, WPM, draft apply, both mirror axes, queue and workspace save.");
                exitCode = 0;
                window.Close();
                await Task.Delay(1200);
                app.Shutdown(exitCode);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(exitCode); }
        };
        app.Run();
        return exitCode;
    }

    private static async Task<double> PixelOffset(WebView2CompositionControl browser)
    {
        var data = await browser.CoreWebView2.ExecuteScriptAsync("-new DOMMatrix(getComputedStyle(document.querySelector('#text')).transform).m42");
        return double.Parse(data, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task WaitUntil(Func<bool> state, string label, int retries = 120)
    {
        for (var i = 0; i < retries; i++)
        {
            if (state()) return;
            await Task.Delay(100);
        }
        throw new TimeoutException(label);
    }

    private static async Task ApproveSingleScreenPrompt(uint thread)
    {
        for (var i = 0; i < 40; i++)
        {
            var clicked = false;
            EnumThreadWindows(thread, (handle, _) =>
            {
                var title = new StringBuilder(160);
                GetWindowText(handle, title, title.Capacity);
                if (title.ToString() != "同屏全屏输出") return true;
                clicked = PostMessage(handle, 0x0111, 1, 0);
                return false;
            }, 0);
            if (clicked) return;
            await Task.Delay(50);
        }
    }

    private delegate bool EnumWindowsCallback(nint window, nint data);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, EnumWindowsCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);

    private static void Near(double expected, double actual) => Check(Math.Abs(expected - actual) < .01, $"expected {expected}, got {actual}");
    private static void Check(bool condition, string message) { if (!condition) throw new ApplicationException(message); }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new ApplicationException($"Expected {typeof(T).Name}.");
    }
}
