using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Teleprompter;

public partial class MainWindow : Window
{
    private sealed record LayoutPacket(string Type, int Revision, string Text, double Width, double Height,
        Appearance Style, ReadingAnchor Anchor, bool Straight, bool Black);

    private readonly StateStore store;
    private WorkspaceState state;
    private readonly CoreWebView2Environment environment;
    private readonly Playback play = new();
    private readonly RenderHost preview = new();
    private readonly DispatcherTimer layoutTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private readonly DispatcherTimer tickTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer displayTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private List<Display> displays = [];
    private Display? target;
    private StageWindow? stage;
    private Script? current;
    private LayoutPacket? packet;
    private bool filling;
    private bool layoutDirty;
    private bool rendering;
    private ReadingAnchor? directAnchor;
    private int revision;
    private int stageRevision = -1;
    private int captureToken;
    private string? capturePurpose;
    private Guid? captureScript;
    private double lastPersist;
    private double lastSync;
    private bool updatingTimeline;
    private bool seeking;
    private bool dirty;
    private bool waitingToClose;
    private bool finalClose;
    private double captureTime;
    private NumericField? speedField;
    private string? countedText;
    private int readingUnits;
    private HwndSource? hwnd;

    public MainWindow(StateStore store, WorkspaceState state, CoreWebView2Environment environment, string? recovery)
    {
        this.store = store;
        this.state = state;
        this.environment = environment;
        InitializeComponent();
        PreviewContainer.Children.Insert(0, preview);
        preview.Received += RenderReceived;
        preview.Failed += RenderFailed;
        RetryRender.Click += async (_, _) =>
        {
            RenderMessage.Text = "正在重新加载提词预览…";
            RetryRender.Visibility = Visibility.Collapsed;
            await preview.StartAsync(environment);
        };

        WireWorkspace();
        BindButtons();
        WirePresets();
        ApplySpeed();
        play.SetManual(state.Manual);
        FillSettings();
        FillLists(state.Selected);
        RefreshDisplays();
        UpdatePlaybackUi();
        if (recovery is not null) Status(recovery);
        else if (current?.Position is { Offset: > 0 }) Status("已恢复上次阅读位置。");
        else Status("空格播放或暂停 · 方向键逐行和调速");
        layoutTimer.Tick += (_, _) => { layoutTimer.Stop(); BeginLayout(); };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); SaveState(); };
        displayTimer.Tick += (_, _) => { displayTimer.Stop(); RefreshDisplays(); };
        tickTimer.Tick += (_, _) => Tick();
        tickTimer.Start();
        SourceInitialized += (_, _) =>
        {
            hwnd = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            hwnd?.AddHook(DisplayMessage);
        };
        SystemEvents.DisplaySettingsChanged += DisplaysChanged;
        Loaded += async (_, _) => { Workspace.Focus(); await preview.StartAsync(environment); };
        PreviewKeyDown += HandleKey;
    }

    private void BindButtons()
    {
        StageButton.Click += (_, _) => { ToggleStage(); if (stage is null || !stage.IsActive) Workspace.Focus(); };
        IdentifyButton.Click += (_, _) => Identify();
        PlayButton.Click += (_, _) => { TogglePlay(); Workspace.Focus(); };
        StartButton.Click += (_, _) => { Seek(0); Workspace.Focus(); };
        LineUpButton.Click += (_, _) => { MoveLine(-1); Workspace.Focus(); };
        LineDownButton.Click += (_, _) => { MoveLine(1); Workspace.Focus(); };
        PreviewContainer.PreviewMouseDown += (_, _) => Workspace.Focus();
        Workspace.AllowDrop = true;
        Workspace.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        Workspace.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
            e.Handled = true;
            if (files.Length == 1) ImportPath(files[0], false);
            else Status("请每次拖入一份稿件，以便确认导入预览。");
        };
        BlackButton.Click += (_, _) => { Blackout(); Workspace.Focus(); };
        SectionsButton.Click += (_, _) => Sections();
        HelpButton.Click += (_, _) => EditKeys();
        StraightCheck.Click += (_, _) =>
        {
            state.StraightPreview = StraightCheck.IsChecked == true;
            RequestLayout();
            Changed();
            Workspace.Focus();
        };
        Timeline.ValueChanged += (_, _) =>
        {
            if (!updatingTimeline && play.Ready) Seek(Timeline.Value / Timeline.Maximum * play.Max);
        };
        Timeline.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => seeking = true));
        Timeline.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => { seeking = false; Workspace.Focus(); }));
        Timeline.PreviewMouseLeftButtonUp += (_, _) => Workspace.Focus();
        DisplayBox.SelectionChanged += (_, _) =>
        {
            if (filling || DisplayBox.SelectedItem is not Display next) return;
            var wasOpen = stage is not null;
            if (wasOpen) CloseStage();
            target = next;
            state.Display = next.Id;
            RequestLayout();
            Changed();
            if (wasOpen) OpenStage();
            if (stage is null || !stage.IsActive) Workspace.Focus();
        };
    }

    private void Tick()
    {
        var last = play.Mode;
        play.Tick();
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (capturePurpose is not null && now - captureTime >= .7)
        {
            var fallback = current?.Position ?? new(0);
            var purpose = capturePurpose;
            capturePurpose = null;
            ++captureToken;
            if (purpose == "layout") SendLayout(directAnchor ?? fallback);
            else if (purpose == "apply") FinishApply(fallback);
            else if (purpose == "exit") CompleteClose();
            else if (purpose is "cue-prev" or "cue-next") MoveCue(fallback, purpose == "cue-next");
        }
        if (last != play.Mode || now - lastSync > .24 && play.Mode is PlayMode.Playing or PlayMode.Countdown)
            Sync();
        if (last != play.Mode && play.Mode == PlayMode.Ended)
        {
            Status("已到稿尾。可返回稿首或从队列切换下一稿。");
            Capture("save");
        }
        if (play.Mode == PlayMode.Playing && now - lastPersist >= 2 && capturePurpose is null)
        {
            lastPersist = now;
            Capture("save");
        }
        UpdatePlaybackUi();
    }

    private void UpdatePlaybackUi()
    {
        var mode = play.Mode;
        PlayStateText.Text = play.Black ? "已黑屏" : mode switch
        {
            PlayMode.Playing when state.Manual => "手动播放",
            PlayMode.Playing => "正在滚动",
            PlayMode.Countdown => $"倒计时 {play.Countdown}",
            PlayMode.Ended => "已到稿尾",
            _ => "暂停"
        };
        PlayButton.Content = mode is PlayMode.Playing or PlayMode.Countdown ? "暂停" : "播放";
        PlayButton.IsEnabled = play.Ready && !play.Black && !string.IsNullOrWhiteSpace(current?.Live);
        BlackButton.Content = play.Black ? "恢复显示" : "黑屏";
        StartButton.IsEnabled = LineUpButton.IsEnabled = LineDownButton.IsEnabled = Timeline.IsEnabled = play.Ready && play.Max > 0;
        SectionsButton.IsEnabled = current is not null && !string.IsNullOrWhiteSpace(current.Live) && play.Ready;
        var time = FormatTime(play.Elapsed);
        var left = play.Ready && !state.Manual ? FormatTime(Math.Max(0, play.Max - play.Position) / play.Speed) : "—";
        ClockText.Text = $"已播 {time}   ·   剩余 {left}";
        if (!seeking)
        {
            updatingTimeline = true;
            Timeline.Value = play.Max > 0 ? play.Position / play.Max * Timeline.Maximum : 0;
            updatingTimeline = false;
        }
    }

    private static string FormatTime(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 359999));
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes:00}:{span.Seconds:00}";
    }

    private void RequestLayout(ReadingAnchor? anchor = null)
    {
        if (anchor is not null) directAnchor = anchor;
        layoutDirty = true;
        layoutTimer.Stop();
        layoutTimer.Start();
    }

    private void BeginLayout()
    {
        if (rendering || !preview.Ready || !layoutDirty) return;
        if (capturePurpose is "apply" or "exit") { layoutTimer.Start(); return; }
        layoutDirty = false;
        rendering = true;
        var focus = directAnchor;
        directAnchor = null;
        if (focus is null && play.Ready)
        {
            play.PrepareLayout();
            Sync();
            Capture("layout");
        }
        else
        {
            play.PrepareLayout();
            SendLayout(focus ?? current?.Position ?? new(0));
        }
    }

    private void SendLayout(ReadingAnchor anchor)
    {
        packet = new LayoutPacket("layout", ++revision, current?.Live ?? "", target?.LogicalWidth ?? 1920,
            target?.LogicalHeight ?? 1080, state.Style.Copy(), anchor, state.StraightPreview, play.Black);
        preview.Send(packet);
        SendStageLayout();
    }

    private void SendStageLayout()
    {
        if (stage?.Render.Ready != true || packet is null) return;
        stageRevision = -1;
        stage.Render.Send(packet with { Straight = false, Black = play.Black });
    }

    private void RenderReceived(RenderHost sender, JsonElement message)
    {
        var kind = message.GetProperty("type").GetString();
        var isPreview = ReferenceEquals(sender, preview);
        if (kind == "ready")
        {
            if (isPreview)
            {
                rendering = false;
                RequestLayout(current?.Position ?? new(0));
            }
            else if (ReferenceEquals(sender, stage?.Render)) SendStageLayout();
            return;
        }
        if (!message.TryGetProperty("revision", out var number) || number.GetInt32() != revision) return;
        if (kind == "layout")
        {
            if (isPreview)
            {
                play.SetLayout(message.GetProperty("max").GetDouble(), message.GetProperty("line").GetDouble(),
                    message.GetProperty("page").GetDouble(), message.GetProperty("target").GetDouble());
                ApplySpeed();
                rendering = false;
                RenderErrorPanel.Visibility = Visibility.Collapsed;
                if (layoutDirty) RequestLayout();
            }
            else if (ReferenceEquals(sender, stage?.Render)) stageRevision = revision;
            Sync();
        }
        else if (isPreview && kind == "anchor" && message.GetProperty("token").GetInt32() == captureToken)
        {
            var value = message.GetProperty("anchor").Deserialize<ReadingAnchor>(StateStore.Json) ?? new(0);
            var purpose = capturePurpose;
            capturePurpose = null;
            if (captureScript is { } id && state.Scripts.FirstOrDefault(item => item.Id == id) is { } script)
            {
                script.Position = value;
                Changed();
            }
            if (purpose == "layout")
            {
                SendLayout(directAnchor ?? value);
                directAnchor = null;
            }
            else if (purpose == "apply") FinishApply(value);
            else if (purpose == "exit") CompleteClose();
            else if (purpose is "cue-prev" or "cue-next") MoveCue(value, purpose == "cue-next");
        }
        else if (isPreview && kind == "locate" && play.Ready) Seek(message.GetProperty("position").GetDouble());
    }

    private void RenderFailed(RenderHost sender, string error)
    {
        play.Pause();
        Status(error);
        if (ReferenceEquals(sender, preview))
        {
            play.PrepareLayout();
            capturePurpose = null;
            if (waitingToClose) { CompleteClose(); return; }
            afterCapture = null;
            rendering = false;
            if (stage is not null) CloseStage();
            RenderMessage.Text = error;
            RenderErrorPanel.Visibility = Visibility.Visible;
            RetryRender.Visibility = Visibility.Visible;
        }
        else if (ReferenceEquals(sender, stage?.Render))
        {
            CloseStage();
            Status(error + " 已关闭输出，可重新打开。");
        }
    }

    private void Capture(string purpose)
    {
        if (purpose == "save" && capturePurpose is "layout" or "apply" or "exit" or "cue-prev" or "cue-next") return;
        if (!preview.Ready || current is null)
        {
            if (purpose == "layout") SendLayout(current?.Position ?? new(0));
            return;
        }
        capturePurpose = purpose;
        captureTime = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        captureScript = current.Id;
        preview.Send(new { type = "anchor", revision, position = play.Position, token = ++captureToken });
    }

    private void Sync()
    {
        lastSync = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var payload = new { type = "playback", revision, position = play.Position, speed = play.Speed,
            running = play.Mode == PlayMode.Playing && play.Ready && !state.Manual, black = play.Black,
            countdown = play.Countdown, time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        preview.Send(payload);
        if (play.Ready) preview.SetBlack(play.Black);
        if (stage?.Render is { } view && stageRevision == revision)
        {
            view.Send(payload);
            if (play.Ready) view.SetBlack(play.Black);
        }
        UpdatePlaybackUi();
    }

    private void TogglePlay()
    {
        if (play.Mode is PlayMode.Playing or PlayMode.Countdown)
        {
            play.Pause();
            if (!rendering) Capture("save");
        }
        else if (!string.IsNullOrWhiteSpace(current?.Live)) play.Toggle(state.Countdown);
        Sync();
    }

    private void Seek(double position)
    {
        if (!play.Ready) return;
        play.Seek(position);
        Sync();
        if (!rendering) Capture("save");
    }

    private void MoveLine(int direction)
    {
        if (!play.Ready) return;
        preview.Send(new { type = "step", revision, direction, position = play.Position });
    }

    private void Speed(double value)
    {
        if (state.UseWordsPerMinute)
        {
            value = Math.Clamp(Math.Round(value), 30, 900);
            if (state.WordsPerMinute == (int)value) return;
            state.WordsPerMinute = (int)value;
        }
        else
        {
            value = Math.Clamp(value, 10, 480);
            if (Math.Abs(state.Speed - value) < .001) return;
            state.Speed = value;
        }
        ApplySpeed();
        speedField?.Show(value);
        Sync();
        Changed();
    }

    private void ApplySpeed()
    {
        var speed = state.Speed;
        if (state.UseWordsPerMinute && play.Max > 0)
        {
            var copy = current?.Live ?? "";
            if (countedText != copy)
            {
                countedText = copy;
                readingUnits = Pacing.CountUnits(copy);
            }
            var computed = Pacing.UnitsPerMinuteToPixels(play.Max, readingUnits, state.WordsPerMinute);
            if (computed > 0) speed = computed;
        }
        play.SetSpeed(speed);
    }

    private void NudgeSpeed(int direction) => Speed(state.UseWordsPerMinute
        ? state.WordsPerMinute + direction * 10 : state.Speed + direction * 8);

    private void Blackout()
    {
        play.SetBlack(!play.Black);
        if (play.Black)
        {
            preview.SetBlack(true);
            stage?.Render.SetBlack(true);
        }
        if (!rendering && play.Ready) Capture("save");
        Sync();
    }

    private void DisplaysChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(ScheduleDisplayRefresh);

    private nint DisplayMessage(nint h, int message, nint w, nint l, ref bool handled)
    {
        if (message is 0x007E or 0x02E0 or 0x0219) ScheduleDisplayRefresh();
        return 0;
    }

    private void ScheduleDisplayRefresh()
    {
        displayTimer.Stop();
        displayTimer.Start();
    }

    private void RefreshDisplays()
    {
        var found = Displays.List();
        if (found.Count == 0) return;
        var old = target;
        var previousFilling = filling;
        filling = true;
        displays = found;
        target = found.FirstOrDefault(item => item.Id == state.Display)
            ?? found.FirstOrDefault(item => !item.Primary) ?? found[0];
        DisplayBox.ItemsSource = found;
        DisplayBox.DisplayMemberPath = nameof(Display.Description);
        DisplayBox.SelectedItem = target;
        filling = previousFilling;
        if (stage is { } open)
        {
            var active = found.FirstOrDefault(item => item.Id == open.Target);
            if (active is null || active.Id != target.Id)
            {
                CloseStage();
                Status("输出屏已断开，播放已暂停。重新连接后可手动打开输出。");
            }
            else if (old != active) Displays.Place(open, active, true);
        }
        var clone = found.Count == 1 && Displays.IsClone();
        DisplayStatus.Text = clone ? "屏幕复制模式 · 使用 Win + P 切换到扩展"
            : found.Count == 1 ? "单屏 · 可预览排练" : $"已连接 {found.Count} 块屏幕";
        if (target != old) RequestLayout();
    }

    private void ToggleStage()
    {
        if (stage is null) OpenStage();
        else CloseStage();
    }

    private void OpenStage()
    {
        if (target is not { } display) return;
        if (!preview.Ready)
        {
            Status("预览就绪后即可打开输出。");
            return;
        }
        var sameScreen = Displays.IsOn(this, display);
        if (sameScreen && MessageBox.Show(this, "输出将覆盖主控所在屏幕。按 Esc 或你设置的退出键返回主控。继续吗？",
                "同屏全屏输出", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        play.Pause();
        play.SetBlack(false);
        Sync();
        var window = new StageWindow(display, sameScreen, environment);
        stage = window;
        stageRevision = -1;
        window.Render.Received += RenderReceived;
        window.Render.Failed += RenderFailed;
        window.PreviewKeyDown += HandleKey;
        window.Closed += (_, _) =>
        {
            if (!ReferenceEquals(stage, window)) return;
            stage = null;
            stageRevision = -1;
            StageButton.Content = "打开全屏输出";
            play.Pause();
            if (play.Ready && !rendering) Capture("save");
            Sync();
        };
        window.Open(display);
        StageButton.Content = "关闭全屏输出";
        Status($"输出已打开 · {display.Name}");
    }

    private void CloseStage()
    {
        if (stage is null) return;
        var wasActive = stage.IsActive;
        stage.Close();
        if (wasActive)
        {
            Activate();
            Workspace.Focus();
        }
    }

    private async void Identify()
    {
        var windows = new List<Window>();
        try
        {
            for (var i = 0; i < displays.Count; i++)
            {
                var d = displays[i];
                var badge = new Window { ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
                    Background = Brushes.Black, Content = new TextBlock
                    {
                        Text = $"屏幕 {i + 1} · {d.Name}", FontSize = 32, Foreground = Brushes.White,
                        Padding = new Thickness(22), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    } };
                var width = Math.Min(d.Width, (int)(440 * d.Scale));
                var height = Math.Min(d.Height, (int)(110 * d.Scale));
                var area = d with { X = d.X + (d.Width - width) / 2, Y = d.Y + (d.Height - height) / 2, Width = width, Height = height };
                Displays.NoActivate(badge);
                Displays.Place(badge, area, true);
                badge.Show();
                Displays.Place(badge, area, true);
                windows.Add(badge);
            }
            await Task.Delay(2000);
        }
        finally { foreach (var window in windows) window.Close(); }
    }

    private void Changed()
    {
        dirty = true;
        SavedText.Text = "正在保存…";
        saveTimer.Stop();
        saveTimer.Start();
    }

    private bool SaveState()
    {
        if (!dirty) return true;
        try
        {
            store.Save(state);
            dirty = false;
            SavedText.Text = "已保存到本机";
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            SavedText.Text = "保存失败";
            Status("无法保存工作区。请检查数据目录，或用「备份」保存到其他位置。" + ex.Message);
            return false;
        }
    }

    private void Status(string text) { StatusText.Text = text; StatusText.ToolTip = text; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!finalClose && (waitingToClose || play.Ready && preview.Ready && current is not null))
        {
            e.Cancel = true;
            if (!waitingToClose)
            {
                waitingToClose = true;
                play.Pause();
                Sync();
                Capture("exit");
            }
            base.OnClosing(e);
            return;
        }
        if (!SaveState() && MessageBox.Show(this, "最近的修改保存失败。仍要关闭吗？", "退出扩展屏提词器",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            waitingToClose = finalClose = false;
            e.Cancel = true;
            base.OnClosing(e);
            return;
        }
        CloseStage();
        Keyboard.ClearFocus();
        tickTimer.Stop(); saveTimer.Stop(); layoutTimer.Stop(); displayTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        hwnd?.RemoveHook(DisplayMessage);
        preview.Dispose();
        base.OnClosing(e);
    }

    private void CompleteClose()
    {
        finalClose = true;
        Dispatcher.InvokeAsync(Close);
    }
}
