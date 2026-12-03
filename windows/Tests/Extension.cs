using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Teleprompter;

internal static partial class Program
{
    private static int VerifyExtension(string dir, bool longRun)
    {
        // This output-only test thread has no text editor or input method client.
        ImmDisableIME(0);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(dir);
                var target = Displays.List().FirstOrDefault(display => !display.Primary)
                    ?? throw new InvalidOperationException("An extended display is required.");
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(dir, "WebView"));
                var stage = new StageWindow(target, false, environment);
                app.MainWindow = stage;
                var play = new Playback();
                const string line = "扩展屏验证。Stage timing → Media 01234。用于核对中英文排版、镜像和滚动。\n";
                var count = (100_000 + line.Length - 1) / line.Length;
                var text = longRun ? string.Concat(Enumerable.Repeat(line, count))[..100_000] : string.Concat(Enumerable.Repeat(line, 8));
                var style = new Appearance { MirrorX = true, MirrorY = true };
                string? error = null;

                void Sync()
                {
                    stage.Render.Send(new { type = "playback", revision = 1, position = play.Position, speed = play.Speed,
                        running = play.Mode == PlayMode.Playing, black = play.Black, countdown = play.Countdown,
                        time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
                    stage.Render.SetBlack(play.Black);
                }

                stage.Render.Failed += (_, message) => error = message;
                stage.Render.Received += (_, message) =>
                {
                    switch (message.GetProperty("type").GetString())
                    {
                        case "ready":
                            stage.Render.Send(new
                            {
                                type = "layout", revision = 1, text,
                                width = target.LogicalWidth, height = target.LogicalHeight,
                                style, anchor = new ReadingAnchor(0), straight = false, black = false
                            });
                            break;
                        case "layout":
                            play.SetLayout(message.GetProperty("max").GetDouble(), message.GetProperty("line").GetDouble(),
                                message.GetProperty("page").GetDouble(), message.GetProperty("target").GetDouble());
                            Sync();
                            break;
                    }
                };
                stage.Open(target);
                await WaitUntil(() => play.Ready || error is not null, "extended output initializes");
                Check(error is null && play.Max > 0, error ?? "extended output lays out the script");
                var handle = new WindowInteropHelper(stage).Handle;
                Check(GetWindowRect(handle, out var rect) && rect.Left == target.X && rect.Top == target.Y &&
                      rect.Right - rect.Left == target.Width && rect.Bottom - rect.Top == target.Height, "fullscreen fits only the selected extension");
                Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x08000000) != 0, "extended output is a non-activating window");
                Console.WriteLine($"EXTENSION #{target.Number} {target.Name} ({target.X},{target.Y}) {target.Width}x{target.Height} at {target.Scale:P0}, {text.Length} characters");
                var browser = stage.Render.Children.OfType<WebView2CompositionControl>().Single();
                var mirror = await browser.CoreWebView2.ExecuteScriptAsync("getComputedStyle(document.querySelector('#surface')).transform");
                Check(mirror.Contains("matrix(-1, 0, 0, -1"), "both mirrored axes on the extension");
                play.SetBlack(true);
                Sync();
                var black = await browser.CoreWebView2.ExecuteScriptAsync("!document.querySelector('#black').hidden");
                Check(black == "true", "extended output blanks");
                play.SetBlack(false);
                Sync();
                Check(play.Mode == PlayMode.Paused, "extended output remains paused after black");
                var speed = longRun ? 32 : Pacing.UnitsPerMinuteToPixels(play.Max, Pacing.CountUnits(text), 180);
                play.SetSpeed(speed);
                play.Toggle(0);
                Sync();

                var clock = Stopwatch.StartNew();
                var samples = longRun ? EnduranceMinutes : 1;
                for (var i = 1; i <= samples; i++)
                {
                    await Task.Delay(longRun ? TimeSpan.FromSeconds(60) : TimeSpan.FromSeconds(2));
                    play.Tick();
                    Check(error is null && play.Mode == PlayMode.Playing, error ?? "extended output scrolls continuously");
                    var position = await PixelOffset(browser);
                    Check(position > 0 && Math.Abs(position - clock.Elapsed.TotalSeconds * speed) < Math.Max(20, 2 * speed),
                        $"extended output position {position:F2} agrees with the clock");
                    if (longRun) Console.WriteLine($"LONG {i:D2} {clock.Elapsed.TotalSeconds:F1}s output={position:F2}");
                }

                play.Pause();
                Sync();
                stage.Close();
                await Task.Delay(250);
                Console.WriteLine(longRun ? $"PASS: 100,000 characters scrolled continuously on one extension for {EnduranceMinutes} minutes." :
                    "PASS: selected extension fullscreen, foreground focus, both mirror axes, blackout, WPM playback and clean close.");
                result = 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
            }
            finally { app.Shutdown(result); }
        };
        app.Run();
        return result;
    }

    [DllImport("imm32.dll")] private static extern bool ImmDisableIME(uint threadId);
}
