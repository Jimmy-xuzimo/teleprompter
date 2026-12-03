using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Teleprompter;

public partial class MainWindow
{
    private bool settingUi;

    private void FillSettings()
    {
        settingUi = true;
        PlaybackSettings.Children.Clear();
        TypeSettings.Children.Clear();
        MarginSettings.Children.Clear();
        GuideSettings.Children.Clear();
        StraightCheck.IsChecked = state.StraightPreview;

        var units = new[] { "字/分钟", "像素/秒" };
        Choice(PlaybackSettings, "速度单位", units, units[state.UseWordsPerMinute ? 0 : 1], selected =>
        {
            state.UseWordsPerMinute = selected == units[0];
            ApplySpeed();
            Dispatcher.InvokeAsync(() => { FillSettings(); Workspace.Focus(); });
            Sync();
            Changed();
        });
        speedField = state.UseWordsPerMinute
            ? Number(PlaybackSettings, "滚动速度 · 字/分钟", state.WordsPerMinute, 30, 900, 1, Speed)
            : Number(PlaybackSettings, "滚动速度 · 像素/秒", state.Speed, 10, 480, 1, Speed);
        speedField.ToolTip = state.UseWordsPerMinute ? "按整稿平均换算。中文逐字计，连续字母或数字按一个词计。" : "按固定的每秒像素数滚动。";
        Number(PlaybackSettings, "开始倒计时 · 秒", state.Countdown, 0, 15, 1, n => { state.Countdown = (int)n; Changed(); });
        Check(PlaybackSettings, "仅手动滚动", state.Manual, value =>
        {
            state.Manual = value;
            play.SetManual(value);
            Sync();
            Changed();
        });
        var a = state.Style;
        var fonts = Fonts.SystemFontFamilies.SelectMany(f => f.FamilyNames.Values.Append(f.Source))
            .Append(a.Font).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(s => s).ToArray();
        Choice(TypeSettings, "系统字体", fonts, a.Font, value => ChangeStyle(() => a.Font = value));
        SettingNumber(TypeSettings, "字号 · px", a.Size, 18, 180, 1, value => a.Size = value);
        var weights = new[] { "常规", "中等", "半粗", "粗体" };
        var weightValues = new[] { "400", "500", "600", "700" };
        Choice(TypeSettings, "字重", weights, weights[Math.Max(0, Array.IndexOf(weightValues, a.Weight))],
            value => ChangeStyle(() => a.Weight = weightValues[Array.IndexOf(weights, value)]));
        SettingNumber(TypeSettings, "行距 · 倍", a.Line, 1, 2.8, .01, value => a.Line = value);
        SettingNumber(TypeSettings, "字距 · px", a.Letter, -3, 18, .25, value => a.Letter = value);
        SettingNumber(TypeSettings, "段距 · px", a.Paragraph, 0, 120, 1, value => a.Paragraph = value);
        var alignments = new[] { "左对齐", "居中", "右对齐", "两端对齐" };
        var alignmentValues = new[] { "left", "center", "right", "justify" };
        Choice(TypeSettings, "文字对齐", alignments, alignments[Math.Max(0, Array.IndexOf(alignmentValues, a.Align))],
            value => ChangeStyle(() => a.Align = alignmentValues[Array.IndexOf(alignments, value)]));
        ColorField(TypeSettings, "文字颜色", a.Foreground, value => a.Foreground = value);
        ColorField(TypeSettings, "背景颜色", a.Background, value => a.Background = value);

        SettingNumber(MarginSettings, "阅读区宽度 · %", a.Width, 35, 100, 1, value => a.Width = value);
        SettingNumber(MarginSettings, "左留白 · %", a.Left, 0, 25, 1, value => a.Left = value);
        SettingNumber(MarginSettings, "右留白 · %", a.Right, 0, 25, 1, value => a.Right = value);
        SettingNumber(MarginSettings, "上留白 · %", a.Top, 0, 25, 1, value => a.Top = value);
        SettingNumber(MarginSettings, "下留白 · %", a.Bottom, 0, 25, 1, value => a.Bottom = value);

        Check(GuideSettings, "水平镜像", a.MirrorX, value => ChangeStyle(() => a.MirrorX = value));
        Check(GuideSettings, "垂直镜像", a.MirrorY, value => ChangeStyle(() => a.MirrorY = value));
        Check(GuideSettings, "阅读位置标线", a.Guide, value => ChangeStyle(() => a.Guide = value));
        Check(GuideSettings, "当前区域高亮", a.Highlight, value => ChangeStyle(() => a.Highlight = value));
        Check(GuideSettings, "弱化上下区域", a.Dim, value => ChangeStyle(() => a.Dim = value));
        SettingNumber(GuideSettings, "阅读位置 · %", a.GuidePosition, 10, 85, 1, value => a.GuidePosition = value);
        SettingNumber(GuideSettings, "阅读区域高度 · %", a.FocusHeight, 5, 40, 1, value => a.FocusHeight = value);
        SettingNumber(GuideSettings, "标线强度 · %", a.GuideOpacity, 0, 100, 1, value => a.GuideOpacity = value);
        SettingNumber(GuideSettings, "高亮强度 · %", a.HighlightOpacity, 0, 60, 1, value => a.HighlightOpacity = value);
        SettingNumber(GuideSettings, "弱化强度 · %", a.DimOpacity, 0, 90, 1, value => a.DimOpacity = value);
        ColorField(GuideSettings, "标线与高亮色", a.GuideColor, value => a.GuideColor = value);
        RefreshPresets();
        settingUi = false;
    }

    private void WirePresets()
    {
        PresetBox.SelectionChanged += (_, _) => UpdatePresetButtons();
        SavePresetButton.Click += (_, _) =>
        {
            var (window, panel) = Dialog("保存排版预设", 420);
            var field = Input(panel, "预设名称", (PresetBox.SelectedItem as Preset)?.Name ?? "");
            field.MaxLength = 60;
            DialogConfirm(window, panel, "保存");
            window.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
            if (window.ShowDialog() != true || string.IsNullOrWhiteSpace(field.Text)) return;
            var name = field.Text.Trim();
            var old = state.Presets.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (old is not null && MessageBox.Show(this, $"覆盖「{old.Name}」？", "保存预设", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            var preset = new Preset(name, state.Style.Copy());
            if (old is null) state.Presets.Add(preset);
            else state.Presets[state.Presets.IndexOf(old)] = preset;
            RefreshPresets(preset);
            Changed();
            Status("排版预设已保存。");
        };
        LoadPresetButton.Click += (_, _) =>
        {
            if (PresetBox.SelectedItem is not Preset preset) return;
            state.Style = preset.Style.Copy();
            FillSettings();
            PresetBox.SelectedItem = preset;
            ChangeStyle(() => { });
            Status($"已应用「{preset.Name}」。");
        };
        DeletePresetButton.Click += (_, _) =>
        {
            if (PresetBox.SelectedItem is not Preset preset || MessageBox.Show(this, $"删除预设「{preset.Name}」？",
                "删除预设", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            state.Presets.Remove(preset);
            RefreshPresets();
            Changed();
        };
        ResetStyleButton.Click += (_, _) =>
        {
            state.Style = new();
            FillSettings();
            ChangeStyle(() => { });
            Status("已恢复默认排版。");
        };
    }

    private void RefreshPresets(Preset? selected = null)
    {
        selected ??= PresetBox.SelectedItem as Preset;
        PresetBox.DisplayMemberPath = nameof(Preset.Name);
        PresetBox.ItemsSource = state.Presets.ToArray();
        PresetBox.SelectedItem = selected;
        if (PresetBox.SelectedIndex < 0 && state.Presets.Count > 0) PresetBox.SelectedIndex = 0;
        UpdatePresetButtons();
    }

    private void UpdatePresetButtons() => LoadPresetButton.IsEnabled = DeletePresetButton.IsEnabled = PresetBox.SelectedItem is Preset;

    private void ChangeStyle(Action change)
    {
        if (settingUi) return;
        change();
        Changed();
        RequestLayout();
    }

    private void SettingNumber(Panel parent, string label, double initial, double min, double max, double step, Action<double> commit) =>
        Number(parent, label, initial, min, max, step, value => ChangeStyle(() => commit(value)));

    private static NumericField Number(Panel parent, string label, double initial, double min, double max, double step, Action<double> commit)
    {
        var field = new NumericField(label, initial, min, max, step, commit);
        parent.Children.Add(field);
        return field;
    }

    private static void Check(Panel parent, string label, bool initial, Action<bool> change)
    {
        var box = new CheckBox { Content = label, IsChecked = initial, Margin = new Thickness(0, 2, 0, 5) };
        box.Click += (_, _) => change(box.IsChecked == true);
        parent.Children.Add(box);
    }

    private static void Choice(Panel parent, string label, string[] values, string initial, Action<string> change)
    {
        parent.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 2, 0, 3) });
        var combo = new ComboBox { ItemsSource = values, SelectedItem = initial, Margin = new Thickness(0, 0, 0, 7), MaxDropDownHeight = 320 };
        AutomationProperties.SetName(combo, label);
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string value) change(value); };
        parent.Children.Add(combo);
    }

    private void ColorField(Panel parent, string label, string initial, Action<string> change)
    {
        parent.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 2, 0, 3) });
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        parent.Children.Add(row);
        var sample = new Button { Content = "选色", MinHeight = 27, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(5, 0, 0, 0) };
        DockPanel.SetDock(sample, Dock.Right);
        row.Children.Add(sample);
        var box = new TextBox { Text = initial, MaxLength = 7, Padding = new Thickness(7, 4, 7, 4), ToolTip = "输入 #RRGGBB 十六进制颜色" };
        AutomationProperties.SetName(box, label);
        row.Children.Add(box);
        var value = initial;
        void Commit()
        {
            if (!Appearance.ValidColor(box.Text)) { box.Text = value; return; }
            if (value == box.Text) return;
            value = box.Text.ToUpperInvariant();
            box.Text = value;
            ChangeStyle(() => change(value));
        }
        box.TextChanged += (_, _) => { if (Appearance.ValidColor(box.Text)) Commit(); };
        box.LostKeyboardFocus += (_, _) => Commit();
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); Workspace.Focus(); e.Handled = true; } };
        sample.Click += (_, _) =>
        {
            var (window, panel) = Dialog(label, 385);
            var input = Input(panel, "十六进制颜色", value);
            input.MaxLength = 7;
            var previewColor = new Border { Height = 42, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 3, 0, 7) };
            panel.Children.Add(previewColor);
            var swatches = new WrapPanel();
            panel.Children.Add(swatches);
            foreach (var color in new[] { "#F8F7F3", "#121315", "#FFC189", "#FFFFFF", "#000000", "#9BE6C4", "#F2DA69", "#E87474" })
            {
                var item = ButtonAt(swatches, color, () => input.Text = color);
                item.Padding = new Thickness(6, 3, 6, 3);
            }
            void Swatch()
            {
                if (Appearance.ValidColor(input.Text))
                    previewColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(input.Text));
            }
            Swatch();
            input.TextChanged += (_, _) => Swatch();
            DialogConfirm(window, panel, "应用");
            if (window.ShowDialog() == true)
            {
                if (Appearance.ValidColor(input.Text)) box.Text = input.Text;
                else Error("颜色格式有误", "请输入 #RRGGBB 格式的颜色，例如 #FFC189。");
            }
        };
    }

    private sealed class NumericField : StackPanel
    {
        private readonly Slider slider;
        private readonly TextBox box;
        private readonly Action<double> onChange;
        private readonly double min;
        private readonly double max;
        private bool updating;
        private double value;

        public NumericField(string label, double initial, double min, double max, double step, Action<double> change)
        {
            this.min = min;
            this.max = max;
            onChange = change;
            Margin = new Thickness(0, 0, 0, 7);
            var row = new DockPanel();
            box = new TextBox { MinWidth = 50, Padding = new Thickness(4, 2, 4, 2), TextAlignment = TextAlignment.Center };
            AutomationProperties.SetName(box, label + "数值");
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Children.Add(row);
            slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = Math.Max(step, (max - min) / 10),
                TickFrequency = step, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetName(slider, label);
            Children.Add(slider);
            Show(initial);
            slider.ValueChanged += (_, _) => { if (!updating) Submit(slider.Value); };
            box.LostKeyboardFocus += (_, _) => Read();
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Read();
                slider.Focus();
                e.Handled = true;
            };
        }

        public void Show(double next)
        {
            value = next;
            updating = true;
            slider.Value = next;
            box.Text = next.ToString("0.##", CultureInfo.InvariantCulture);
            updating = false;
        }

        private void Read()
        {
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var next) && double.IsFinite(next))
                Submit(Math.Clamp(next, min, max));
            else Show(value);
        }

        private void Submit(double next)
        {
            var changed = Math.Abs(value - next) > .0001;
            Show(next);
            if (changed) onChange(next);
        }
    }
}
