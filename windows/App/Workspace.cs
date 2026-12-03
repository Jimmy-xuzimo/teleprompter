using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Teleprompter;

public partial class MainWindow
{
    private static readonly (string Id, string Label, string Default)[] KeyActions =
    [
        ("play", "播放 / 暂停", "None:Space"), ("up", "上一行", "None:Up"), ("down", "下一行", "None:Down"),
        ("slower", "减速", "None:Left"), ("faster", "加速", "None:Right"),
        ("pageUp", "向前翻页", "None:PageUp"), ("pageDown", "向后翻页", "None:PageDown"),
        ("cue-prev", "上一标记或段落", "Control:PageUp"), ("cue-next", "下一标记或段落", "Control:PageDown"),
        ("start", "稿首", "None:Home"), ("end", "稿尾", "None:End"),
        ("black", "黑屏 / 恢复", "None:B"), ("escape", "关闭全屏输出", "None:Escape")
    ];
    private Action<ReadingAnchor>? afterCapture;
    private bool importing;

    private void WireWorkspace()
    {
        ScriptsList.SelectionChanged += (_, _) =>
        {
            if (filling || ScriptsList.SelectedItem is not Script next || next == current) return;
            if (!SwitchScript(next)) FillLists(current?.Id);
            else Workspace.Focus();
        };
        QueueList.SelectionChanged += (_, _) => Buttons();
        QueueList.MouseDoubleClick += (_, _) => { if (QueueList.SelectedItem is Script script) SwitchScript(script); };
        TitleBox.TextChanged += (_, _) =>
        {
            if (filling || current is null) return;
            current.Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "未命名稿件" : TitleBox.Text.Trim();
            RefreshListsOnly();
            Changed();
        };
        DraftBox.TextChanged += (_, _) =>
        {
            if (filling || current is null) return;
            var value = DraftBox.Text.ReplaceLineEndings("\n");
            current.Markers = DraftEdits.MoveMarkers(current.Draft, value, current.Markers);
            current.Draft = value;
            DraftStatus();
            Changed();
        };
        DraftBox.TextChanged += (_, _) => UndoButton.IsEnabled = DraftBox.CanUndo;
        NewButton.Click += (_, _) =>
        {
            var script = new Script();
            state.Scripts.Add(script);
            Changed();
            if (SwitchScript(script)) TitleBox.Focus();
            else FillLists(current?.Id);
        };
        ImportButton.Click += (_, _) => Import();
        DuplicateButton.Click += (_, _) => Duplicate();
        DeleteButton.Click += (_, _) => DeleteScript();
        ExportButton.Click += (_, _) => Export();
        ScriptUp.Click += (_, _) => MoveScript(-1);
        ScriptDown.Click += (_, _) => MoveScript(1);
        EnqueueButton.Click += (_, _) =>
        {
            if (current is null || state.Queue.Contains(current.Id)) return;
            state.Queue.Add(current.Id);
            RefreshListsOnly();
            QueueList.SelectedIndex = state.Queue.Count - 1;
            Changed();
        };
        QueueUp.Click += (_, _) => MoveQueue(-1);
        QueueDown.Click += (_, _) => MoveQueue(1);
        QueueRemove.Click += (_, _) =>
        {
            var index = QueueList.SelectedIndex;
            if (index < 0) return;
            state.Queue.RemoveAt(index);
            RefreshListsOnly();
            QueueList.SelectedIndex = Math.Min(index, state.Queue.Count - 1);
            Changed();
        };
        CueButton.Click += (_, _) => { if (QueueList.SelectedItem is Script script && SwitchScript(script)) Workspace.Focus(); };
        NextButton.Click += (_, _) =>
        {
            var index = state.Queue.IndexOf(current?.Id ?? Guid.Empty) + 1;
            if (index >= state.Queue.Count) return;
            var script = state.Scripts.First(item => item.Id == state.Queue[index]);
            if (SwitchScript(script, confirm: true)) { QueueList.SelectedIndex = index; Workspace.Focus(); }
        };
        ApplyButton.Click += (_, _) => ApplyDraft();
        FindButton.Click += (_, _) => FindReplace();
        UndoButton.Click += (_, _) => { if (DraftBox.CanUndo) DraftBox.Undo(); DraftBox.Focus(); };
        MarkerButton.Click += (_, _) => Markers();
        BackupButton.Click += (_, _) => Backup();
        RestoreButton.Click += (_, _) => Restore();
    }

    private void FillLists(Guid? id)
    {
        current = state.Scripts.FirstOrDefault(item => item.Id == id);
        state.Selected = current?.Id;
        RefreshListsOnly();
        filling = true;
        TitleBox.Text = current?.Title ?? "";
        DraftBox.IsUndoEnabled = false;
        DraftBox.Text = current?.Draft ?? "";
        DraftBox.IsUndoEnabled = true;
        UndoButton.IsEnabled = false;
        TitleBox.IsEnabled = DraftBox.IsEnabled = current is not null;
        filling = false;
        DraftStatus();
        RequestLayout(current?.Position ?? new(0));
    }

    private void RefreshListsOnly()
    {
        var selection = QueueList.SelectedItem as Script;
        var before = filling;
        filling = true;
        ScriptsList.ItemsSource = state.Scripts.ToArray();
        ScriptsList.SelectedItem = current;
        QueueList.ItemsSource = state.Queue.Select(id => state.Scripts.FirstOrDefault(s => s.Id == id)).OfType<Script>().ToArray();
        QueueList.SelectedItem = selection;
        filling = before;
        Buttons();
    }

    private bool SwitchScript(Script? next, bool confirm = false)
    {
        if (next == current) return true;
        if ((stage is not null || confirm) &&
            MessageBox.Show(this, $"切换到「{next?.Title ?? "空稿"}」并保持暂停？", "切换稿件", MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK) return false;
        play.Pause();
        if (play.Ready && !rendering) Capture("save");
        Sync();
        stage?.Render.SetBlack(true);
        play.Reset();
        FillLists(next?.Id);
        Changed();
        return true;
    }

    private void Buttons()
    {
        var i = current is null ? -1 : state.Scripts.IndexOf(current);
        ScriptUp.IsEnabled = i > 0;
        ScriptDown.IsEnabled = i >= 0 && i < state.Scripts.Count - 1;
        DuplicateButton.IsEnabled = DeleteButton.IsEnabled = ExportButton.IsEnabled = MarkerButton.IsEnabled = FindButton.IsEnabled = current is not null;
        EnqueueButton.IsEnabled = current is not null && !state.Queue.Contains(current.Id);
        var q = QueueList.SelectedIndex;
        QueueUp.IsEnabled = q > 0;
        QueueDown.IsEnabled = q >= 0 && q < state.Queue.Count - 1;
        QueueRemove.IsEnabled = CueButton.IsEnabled = q >= 0;
        NextButton.IsEnabled = state.Queue.IndexOf(current?.Id ?? Guid.Empty) + 1 < state.Queue.Count;
    }

    private void DraftStatus()
    {
        var pending = current is not null && (current.Draft != current.Live || !current.Markers.SequenceEqual(current.LiveMarkers));
        DraftStateText.Text = current is null ? "请新建或导入稿件" : pending ? "草稿尚待应用" : $"{current.Draft.Length:N0} 字符";
        ApplyButton.IsEnabled = pending;
    }

    private void ApplyDraft()
    {
        if (current is not { } script) return;
        var original = script.Live;
        var draft = script.Draft;
        var marks = script.Markers.ToList();
        void Commit(ReadingAnchor position)
        {
            if (script != current) return;
            var moved = DraftEdits.MoveMarkers(original, draft, [new Marker("", position.Offset)])[0];
            script.Position = new(Math.Clamp(moved.Offset, 0, draft.Length), position.Fraction);
            script.Live = draft;
            script.LiveMarkers = marks;
            DraftStatus();
            RequestLayout(script.Position);
            Changed();
            Workspace.Focus();
            Status("已应用正文和标记。");
        }
        if (play.Ready && !rendering)
        {
            afterCapture = Commit;
            Capture("apply");
        }
        else Commit(script.Position);
    }

    private void FinishApply(ReadingAnchor position)
    {
        var commit = afterCapture;
        afterCapture = null;
        commit?.Invoke(position);
    }

    private void Duplicate()
    {
        if (current is not { } script) return;
        var copy = new Script { Title = script.Title + "（副本）", Draft = script.Draft, Live = script.Live,
            Markers = script.Markers.ToList(), LiveMarkers = script.LiveMarkers.ToList() };
        state.Scripts.Insert(state.Scripts.IndexOf(script) + 1, copy);
        Changed();
        if (!SwitchScript(copy)) RefreshListsOnly();
    }

    private void DeleteScript()
    {
        if (current is not { } script || MessageBox.Show(this, $"删除「{script.Title}」及其队列条目？",
            "删除稿件", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var index = state.Scripts.IndexOf(script);
        state.Scripts.Remove(script);
        state.Queue.Remove(script.Id);
        play.Pause();
        Sync();
        stage?.Render.SetBlack(true);
        play.Reset();
        FillLists(state.Scripts.ElementAtOrDefault(Math.Min(index, state.Scripts.Count - 1))?.Id);
        Changed();
    }

    private void MoveScript(int delta)
    {
        if (current is null) return;
        var i = state.Scripts.IndexOf(current);
        var j = i + delta;
        if (j < 0 || j >= state.Scripts.Count) return;
        (state.Scripts[i], state.Scripts[j]) = (state.Scripts[j], state.Scripts[i]);
        RefreshListsOnly();
        Changed();
    }

    private void MoveQueue(int delta)
    {
        var i = QueueList.SelectedIndex;
        var j = i + delta;
        if (i < 0 || j < 0 || j >= state.Queue.Count) return;
        (state.Queue[i], state.Queue[j]) = (state.Queue[j], state.Queue[i]);
        RefreshListsOnly();
        QueueList.SelectedIndex = j;
        Changed();
    }

    private void Import()
    {
        if (importing) return;
        var dialog = new OpenFileDialog { Title = "导入稿件", Filter = "文本、Word 和 Markdown|*.txt;*.docx;*.md|TXT（自动识别 Unicode）|*.txt|TXT（使用 GB18030）|*.txt|Word 文档|*.docx|Markdown|*.md" };
        if (dialog.ShowDialog(this) != true) return;
        ImportPath(dialog.FileName, dialog.FilterIndex == 3);
    }

    private async void ImportPath(string path, bool gb18030)
    {
        if (importing) return;
        importing = true;
        ImportButton.IsEnabled = false;
        try
        {
            Status("正在读取稿件…");
            var text = await Task.Run(() => ScriptImport.Read(path, gb18030));
            var body = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 350,
                TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = text.Length <= 16000 ? text : text[..16000] };
            var info = Label(text.Length <= 16000 ? $"{text.Length:N0} 字符" : $"共 {text.Length:N0} 字符。此处预览前 16,000 字符。");
            var (window, panel) = Dialog("导入预览 · " + Path.GetFileName(path), 650);
            panel.Children.Add(info);
            panel.Children.Add(body);
            DialogConfirm(window, panel, "导入稿件");
            if (window.ShowDialog() != true) { Status("已取消导入。"); return; }
            var script = new Script { Title = Path.GetFileNameWithoutExtension(path), Draft = text, Live = text };
            state.Scripts.Add(script);
            Changed();
            if (!SwitchScript(script)) RefreshListsOnly();
            Status($"已导入「{script.Title}」。");
        }
        catch (Exception ex)
        {
            var message = ex is DecoderFallbackException ? "文本编码无法识别。旧版中文 TXT 可在文件筛选中选择「TXT（使用 GB18030）」重试。" : ex.Message;
            MessageBox.Show(this, message, "无法导入稿件", MessageBoxButton.OK, MessageBoxImage.Warning);
            Status("导入失败，稿件库已保留。");
        }
        finally { importing = false; ImportButton.IsEnabled = true; }
    }

    private void Export()
    {
        if (current is not { } script) return;
        var name = string.Concat(script.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).TrimEnd(' ', '.');
        var dialog = new SaveFileDialog { Title = "导出当前草稿", FileName = name.Length == 0 ? "稿件" : name, Filter = "UTF-8 文本|*.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, script.Draft.ReplaceLineEndings("\r\n"), new UTF8Encoding(false));
            Status("已导出当前草稿。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error("导出失败", ex.Message); }
    }

    private void FindReplace()
    {
        if (current is null) return;
        var (window, panel) = Dialog("查找替换", 425);
        var find = Input(panel, "查找", DraftBox.SelectedText.ReplaceLineEndings(" "));
        var replace = Input(panel, "替换为", "");
        var matchCase = new CheckBox { Content = "区分大小写", Margin = new Thickness(0, 12, 0, 6) };
        panel.Children.Add(matchCase);
        var info = Label("");
        panel.Children.Add(info);
        var actions = new WrapPanel();
        panel.Children.Add(actions);
        var comparison = () => matchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var priorPosition = DraftBox.SelectionStart + (DraftBox.SelectedText.Length == 0 ? 0 : DraftBox.SelectionLength);
        var searching = false;
        DraftBox.IsInactiveSelectionHighlightEnabled = true;
        ButtonAt(actions, "查找下一个", () =>
        {
            if (find.Text.Length == 0) { info.Text = "请输入查找内容。"; return; }
            var position = DraftBox.Text.IndexOf(find.Text, Math.Min(priorPosition, DraftBox.Text.Length), comparison());
            if (position < 0) position = DraftBox.Text.IndexOf(find.Text, comparison());
            if (position < 0) { info.Text = "没有匹配项。"; return; }
            searching = true;
            DraftBox.Select(position, find.Text.Length);
            DraftBox.ScrollToLine(DraftBox.GetLineIndexFromCharacterIndex(position));
            priorPosition = position + find.Text.Length;
            info.Text = $"匹配位置 {position + 1:N0}";
        });
        ButtonAt(actions, "全部替换", () =>
        {
            if (find.Text.Length == 0) { info.Text = "请输入查找内容。"; return; }
            var source = DraftBox.Text;
            var result = source.Replace(find.Text, replace.Text, comparison());
            if (source == result) { info.Text = "正文未发生变化。"; return; }
            DraftBox.SelectAll();
            DraftBox.SelectedText = result;
            info.Text = "已替换匹配项，可在编辑器撤销。";
            priorPosition = 0;
        });
        ButtonAt(actions, "替换当前", () =>
        {
            if (find.Text.Length == 0 || !string.Equals(DraftBox.SelectedText, find.Text, comparison()))
            { info.Text = "请先查找并定位要替换的文本。"; return; }
            var start = DraftBox.SelectionStart;
            DraftBox.SelectedText = replace.Text;
            priorPosition = start + replace.Text.Length;
            info.Text = "已替换当前匹配项。";
        });
        ButtonAt(actions, "关闭", window.Close);
        window.Loaded += (_, _) => { find.Focus(); find.SelectAll(); };
        window.ShowDialog();
        if (searching) DraftBox.Focus();
    }

    private void Markers()
    {
        if (current is not { } script) return;
        var offset = DraftBox.Text[..Math.Min(DraftBox.CaretIndex, DraftBox.Text.Length)].ReplaceLineEndings("\n").Length;
        var (window, panel) = Dialog("稿件标记", 440);
        var name = Input(panel, "在当前编辑光标处添加标记", $"标记 {script.Markers.Count + 1}");
        var list = new ListBox { Height = 150, Margin = new Thickness(0, 10, 0, 8),
            DisplayMemberPath = nameof(Marker.Name) };
        panel.Children.Add(list);
        void Refresh() { list.ItemsSource = script.Markers.OrderBy(item => item.Offset).ToArray(); DraftStatus(); }
        Refresh();
        var actions = new WrapPanel();
        panel.Children.Add(actions);
        ButtonAt(actions, "添加", () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) return;
            var item = new Marker(name.Text.Trim(), offset);
            if (!script.Markers.Contains(item)) script.Markers.Add(item);
            Refresh();
            Changed();
        });
        ButtonAt(actions, "在编辑器定位", () =>
        {
            if (list.SelectedItem is not Marker mark) return;
            var index = 0;
            for (var i = 0; i < mark.Offset && index < DraftBox.Text.Length; i++, index++)
                if (DraftBox.Text[index] == '\r' && index + 1 < DraftBox.Text.Length && DraftBox.Text[index + 1] == '\n') index++;
            DraftBox.Select(index, 0);
            DraftBox.ScrollToLine(DraftBox.GetLineIndexFromCharacterIndex(index));
            window.Close();
            DraftBox.Focus();
        });
        ButtonAt(actions, "删除标记", () =>
        {
            if (list.SelectedItem is not Marker mark) return;
            script.Markers.Remove(mark);
            Refresh();
            Changed();
        });
        ButtonAt(actions, "关闭", window.Close);
        window.ShowDialog();
    }

    private sealed record Section(string Label, int Offset);

    private void Sections()
    {
        if (!play.Ready || current is not { } script) return;
        var (window, panel) = Dialog("跳到段落或标记", 490);
        var sections = new List<Section>();
        var offset = 0;
        foreach (var line in script.Live.Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                var label = line.Trim();
                if (label.Length > 30) label = label[..30] + "…";
                sections.Add(new Section(label, offset));
            }
            offset += line.Length + 1;
        }
        sections.AddRange(script.LiveMarkers.Select(item => new Section("◆ " + item.Name, item.Offset)));
        var list = new ListBox { Height = 325, DisplayMemberPath = nameof(Section.Label), ItemsSource = sections.OrderBy(item => item.Offset).ToArray() };
        panel.Children.Add(list);
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        DialogConfirm(window, panel, "跳转");
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is not null) window.DialogResult = true; };
        if (window.ShowDialog() == true && list.SelectedItem is Section selected)
            preview.Send(new { type = "locate", revision, anchor = new ReadingAnchor(selected.Offset) });
        Workspace.Focus();
    }

    private void Backup()
    {
        var dialog = new SaveFileDialog { Title = "备份工作区", FileName = $"提词器备份-{DateTime.Now:yyyyMMdd-HHmm}", Filter = "提词器备份|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try { StateStore.Backup(dialog.FileName, state); Status("工作区备份已保存。"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error("备份失败", ex.Message); }
    }

    private void Restore()
    {
        var dialog = new OpenFileDialog { Title = "恢复工作区备份", Filter = "提词器备份|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var restored = StateStore.Read(dialog.FileName);
            if (MessageBox.Show(this, "恢复会替换当前稿件库、队列和设置。请确认已备份需要保留的内容。",
                "恢复工作区备份", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            store.Save(restored);
            CloseStage();
            capturePurpose = null;
            captureScript = null;
            afterCapture = null;
            ++captureToken;
            state = restored;
            play.Reset();
            play.SetBlack(false);
            ApplySpeed();
            play.SetManual(state.Manual);
            FillSettings();
            FillLists(state.Selected);
            RefreshDisplays();
            dirty = false;
            SavedText.Text = "已保存到本机";
            Status("已恢复工作区，播放保持暂停。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        { Error("恢复失败", ex.Message); }
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.ImeProcessed or Key.DeadCharProcessed) return;
        if (!ReferenceEquals(sender, stage) && e.OriginalSource is DependencyObject source && InputControl(source))
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && DraftBox.IsKeyboardFocusWithin) { e.Handled = true; FindReplace(); }
            return;
        }
        var combo = Encode(key);
        var operation = KeyActions.FirstOrDefault(a => Binding(a.Id, a.Default) == combo).Id;
        if (operation is null) return;
        if (e.IsRepeat && operation is "play" or "black" or "escape" or "cue-prev" or "cue-next") { e.Handled = true; return; }
        e.Handled = true;
        switch (operation)
        {
            case "play": TogglePlay(); break;
            case "up": MoveLine(-1); break;
            case "down": MoveLine(1); break;
            case "slower": NudgeSpeed(-1); break;
            case "faster": NudgeSpeed(1); break;
            case "pageUp": Seek(play.Position - play.Page); break;
            case "pageDown": Seek(play.Position + play.Page); break;
            case "cue-prev": case "cue-next":
                if (play.Ready && capturePurpose is null or "save") Capture(operation);
                break;
            case "start": Seek(0); break;
            case "end": Seek(play.Max); break;
            case "black": Blackout(); break;
            case "escape": CloseStage(); break;
        }
    }

    private void MoveCue(ReadingAnchor focus, bool forward)
    {
        if (current is not { } script || !play.Ready) return;
        var offsets = script.LiveMarkers.Select(mark => mark.Offset).ToList();
        if (offsets.Count == 0)
        {
            var position = 0;
            foreach (var line in script.Live.Split('\n'))
            {
                if (!string.IsNullOrWhiteSpace(line)) offsets.Add(position);
                position += line.Length + 1;
            }
        }
        var target = forward ? offsets.Where(value => value > focus.Offset).DefaultIfEmpty(-1).Min() :
            offsets.Where(value => value < focus.Offset || value == focus.Offset && focus.Fraction > .1).DefaultIfEmpty(-1).Max();
        if (target >= 0) preview.Send(new { type = "locate", revision, anchor = new ReadingAnchor(target) });
        else Status(forward ? "已无后续标记或段落。" : "已到最前的标记或段落。");
    }

    private static bool InputControl(DependencyObject source)
    {
        for (var node = source; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D
             ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is TextBox or ComboBox or System.Windows.Controls.Primitives.Selector or Slider or CheckBox) return true;
        }
        return false;
    }

    private static string Encode(Key key) => $"{Keyboard.Modifiers}:{key switch { Key.PageUp => "PageUp", Key.PageDown => "PageDown", _ => key.ToString() }}";
    private string Binding(string id, string defaultKey) => state.Keys.GetValueOrDefault(id) ?? defaultKey;

    private void EditKeys()
    {
        var (window, panel) = Dialog("快捷键", 460);
        panel.Children.Add(Label("单击一个键位后按下新按键。演出控制键在主控播放区或同屏全屏时生效。"));
        var edits = new Dictionary<string, (string Value, Button Button)>();
        var info = Label("");
        foreach (var action in KeyActions)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var button = new Button { Content = KeyLabel(Binding(action.Id, action.Default)), MinWidth = 135, MinHeight = 26, Padding = new Thickness(7, 3, 7, 3) };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            row.Children.Add(new TextBlock { Text = action.Label, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(row);
            edits.Add(action.Id, (Binding(action.Id, action.Default), button));
            button.Click += (_, _) => { button.Focus(); info.Text = "为「" + action.Label + "」输入新按键。"; };
            button.PreviewKeyDown += (_, e) =>
            {
                var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
                if (pressed is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                if (pressed is Key.Tab or Key.ImeProcessed or Key.DeadCharProcessed or Key.None) return;
                e.Handled = true;
                var value = Encode(pressed);
                if (edits.Any(pair => pair.Key != action.Id && pair.Value.Value == value))
                { info.Text = "此键位已被其他操作使用。"; return; }
                if (value is "Alt:F4" or "Control:F" || Keyboard.Modifiers.HasFlag(ModifierKeys.Windows))
                { info.Text = "此键位保留给 Windows 或编辑器。"; return; }
                edits[action.Id] = (value, button);
                button.Content = KeyLabel(value);
                info.Text = "";
            };
        }
        panel.Children.Add(info);
        var controls = new WrapPanel();
        panel.Children.Add(controls);
        ButtonAt(controls, "恢复默认", () =>
        {
            foreach (var a in KeyActions)
            {
                var button = edits[a.Id].Button;
                var value = a.Default;
                edits[a.Id] = (value, button);
                button.Content = KeyLabel(value);
            }
            info.Text = "";
        });
        ButtonAt(controls, "保存", () => window.DialogResult = true);
        ButtonAt(controls, "取消", () => window.DialogResult = false);
        if (window.ShowDialog() == true)
        {
            state.Keys = edits.ToDictionary(item => item.Key, item => item.Value.Value);
            Changed();
            Status("快捷键已保存。");
        }
        Workspace.Focus();
    }

    private static string KeyLabel(string value) => value.Replace("None:", "").Replace("Control", "Ctrl").Replace(", ", " + ").Replace(":", " + ")
        .Replace("PageUp", "Page Up").Replace("PageDown", "Page Down").Replace("Escape", "Esc").Replace("Space", "空格");

    private (Window Window, StackPanel Panel) Dialog(string caption, double width)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var window = new Window { Title = caption, Owner = this, Width = width, SizeToContent = SizeToContent.Height,
            MaxHeight = Math.Max(480, SystemParameters.WorkArea.Height - 50), ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground,
            FontFamily = FontFamily, FontSize = FontSize,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        InputMethod.SetIsInputMethodEnabled(window, false);
        window.Resources.MergedDictionaries.Add(Resources);
        return (window, panel);
    }

    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };

    private static TextBox Input(Panel panel, string name, string value)
    {
        panel.Children.Add(Label(name));
        var box = new TextBox { Text = value, Margin = new Thickness(0, 0, 0, 7) };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        panel.Children.Add(box);
        return box;
    }

    private static Button ButtonAt(Panel panel, string label, Action click)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 4, 6, 0) };
        button.Click += (_, _) => click();
        panel.Children.Add(button);
        return button;
    }

    private static void DialogConfirm(Window window, Panel panel, string label)
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(row);
        ButtonAt(row, "取消", () => window.DialogResult = false).IsCancel = true;
        ButtonAt(row, label, () => window.DialogResult = true).IsDefault = true;
    }

    private void Error(string title, string message)
    {
        MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        Status(title + " · " + message);
    }
}
