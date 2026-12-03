using System.IO;
using System.Text.Json;

namespace Teleprompter;

public sealed class Appearance
{
    public string Font { get; set; } = "Microsoft YaHei";
    public double Size { get; set; } = 72;
    public string Weight { get; set; } = "500";
    public double Line { get; set; } = 1.52;
    public double Letter { get; set; }
    public double Paragraph { get; set; } = 22;
    public string Align { get; set; } = "left";
    public string Foreground { get; set; } = "#F8F7F3";
    public string Background { get; set; } = "#121315";
    public double Top { get; set; } = 5;
    public double Bottom { get; set; } = 5;
    public double Left { get; set; } = 8;
    public double Right { get; set; } = 8;
    public double Width { get; set; } = 90;
    public bool MirrorX { get; set; }
    public bool MirrorY { get; set; }
    public bool Guide { get; set; } = true;
    public bool Highlight { get; set; } = true;
    public bool Dim { get; set; } = true;
    public double GuidePosition { get; set; } = 39;
    public double FocusHeight { get; set; } = 18;
    public double GuideOpacity { get; set; } = 85;
    public double HighlightOpacity { get; set; } = 6;
    public double DimOpacity { get; set; } = 32;
    public string GuideColor { get; set; } = "#F4A86A";
    public Appearance Copy() => (Appearance)MemberwiseClone();

    internal void Normalize()
    {
        Font = string.IsNullOrWhiteSpace(Font) ? "Microsoft YaHei" : Font;
        if (Weight is not ("400" or "500" or "600" or "700")) Weight = "500";
        if (Align is not ("left" or "center" or "right" or "justify")) Align = "left";
        Foreground = Color(Foreground, "#F8F7F3"); Background = Color(Background, "#121315");
        GuideColor = Color(GuideColor, "#F4A86A");
        Size = Math.Clamp(Size, 18, 180); Line = Math.Clamp(Line, 1, 2.8);
        Letter = Math.Clamp(Letter, -3, 18); Paragraph = Math.Clamp(Paragraph, 0, 120);
        Top = Math.Clamp(Top, 0, 25); Bottom = Math.Clamp(Bottom, 0, 25);
        Left = Math.Clamp(Left, 0, 25); Right = Math.Clamp(Right, 0, 25);
        Width = Math.Clamp(Width, 35, 100); GuidePosition = Math.Clamp(GuidePosition, 10, 85);
        FocusHeight = Math.Clamp(FocusHeight, 5, 40); GuideOpacity = Math.Clamp(GuideOpacity, 0, 100);
        HighlightOpacity = Math.Clamp(HighlightOpacity, 0, 60); DimOpacity = Math.Clamp(DimOpacity, 0, 90);
    }

    public static bool ValidColor(string? value) => value is { Length: 7 } && value[0] == '#' && value.AsSpan(1).ToArray().All(Uri.IsHexDigit);
    private static string Color(string? value, string fallback) => ValidColor(value) ? value! : fallback;
}

public sealed record Marker(string Name, int Offset);
public sealed record ReadingAnchor(int Offset, double Fraction = 0);
public sealed record Preset(string Name, Appearance Style);

public sealed class Script
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "未命名稿件";
    public string Draft { get; set; } = "";
    public string Live { get; set; } = "";
    public List<Marker> Markers { get; set; } = [];
    public List<Marker> LiveMarkers { get; set; } = [];
    public ReadingAnchor Position { get; set; } = new(0);
    public override string ToString() => Title;
}

public static class DraftEdits
{
    public static List<Marker> MoveMarkers(string before, string after, List<Marker> markers)
    {
        if (markers.Count == 0 || before == after) return markers;
        var prefix = 0;
        var shorter = Math.Min(before.Length, after.Length);
        while (prefix < shorter && before[prefix] == after[prefix]) prefix++;
        var suffix = 0;
        while (suffix < shorter - prefix && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        var end = before.Length - suffix;
        return markers.Select(marker => marker with
        {
            Offset = marker.Offset < prefix ? marker.Offset : marker.Offset >= end
                ? marker.Offset + after.Length - before.Length : prefix
        }).ToList();
    }
}

public sealed class WorkspaceState
{
    public int Version { get; set; } = 1;
    public List<Script> Scripts { get; set; } = [];
    public List<Guid> Queue { get; set; } = [];
    public Guid? Selected { get; set; }
    public Appearance Style { get; set; } = new();
    public List<Preset> Presets { get; set; } = [];
    public Dictionary<string, string> Keys { get; set; } = new();
    public string? Display { get; set; }
    public double Speed { get; set; } = 64;
    public bool UseWordsPerMinute { get; set; } = true;
    public int WordsPerMinute { get; set; } = 180;
    public int Countdown { get; set; } = 3;
    public bool Manual { get; set; }
    public bool StraightPreview { get; set; }

    public static WorkspaceState Create()
    {
        const string sample = "欢迎使用扩展屏提词器。\n\n这里是可以立即排练的示例稿。按空格键开始或暂停，按上、下方向键移动一行。\n\n连接副屏后，选择输出屏，再打开全屏输出。镜像设置可以在右侧实时预览。\n\nThe quick brown fox jumps over the lazy dog.\n0123456789　→　←\n\n演出前，请确认阅读位置、滚动速度和镜像方向。";
        var script = new Script { Title = "扩展屏排练示例", Draft = sample, Live = sample };
        return new() { Scripts = [script], Selected = script.Id };
    }

    internal void Normalize()
    {
        if (Version != 1) throw new InvalidDataException("此备份的数据版本与当前应用不兼容。");
        if (Scripts is null || Style is null || Queue is null || Presets is null || Keys is null ||
            Scripts.Any(s => s is null || s.Title is null || s.Live is null || s.Draft is null || s.Position is null || s.Markers is null || s.LiveMarkers is null) ||
            Scripts.Select(s => s.Id).Distinct().Count() != Scripts.Count || Presets.Any(p => p is null || p.Style is null || p.Name is null))
            throw new InvalidDataException("数据结构有误。");
        foreach (var script in Scripts)
        {
            script.Position = new ReadingAnchor(Math.Clamp(script.Position.Offset, 0, script.Live.Length), Math.Clamp(script.Position.Fraction, 0, .99));
            if (script.Markers.Concat(script.LiveMarkers).Any(m => m is null || m.Name is null || m.Offset < 0))
                throw new InvalidDataException("稿件标记有误。");
        }
        var ids = Scripts.Select(s => s.Id).ToHashSet();
        Queue.RemoveAll(id => !ids.Contains(id));
        if (Selected is null || !ids.Contains(Selected.Value)) Selected = Scripts.FirstOrDefault()?.Id;
        Style.Normalize();
        foreach (var preset in Presets) preset.Style.Normalize();
        Speed = Math.Clamp(Speed, 10, 480);
        WordsPerMinute = Math.Clamp(WordsPerMinute, 30, 900);
        Countdown = Math.Clamp(Countdown, 0, 15);
    }
}

public sealed class StateStore : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string file;
    private readonly FileStream instanceLock;
    private bool preserveOld;

    public StateStore(string dir)
    {
        Directory.CreateDirectory(dir);
        instanceLock = new FileStream(Path.Combine(dir, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        file = Path.Combine(dir, "workspace.json");
    }

    public (WorkspaceState State, string? Message) Load()
    {
        if (!File.Exists(file) && !File.Exists(file + ".bak")) return (WorkspaceState.Create(), null);
        string? error = null;
        foreach (var candidate in new[] { file, file + ".bak" })
        {
            try
            {
                var state = Read(candidate);
                preserveOld = candidate == file;
                return (state, error is null ? null : "已从上次有效备份恢复，播放保持暂停。");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { error = ex.Message; }
        }
        throw new InvalidDataException($"工作区及自动备份均无法读取，原文件已保留。\n{file}\n{error}");
    }

    public static WorkspaceState Read(string path)
    {
        using var stream = File.OpenRead(path);
        var result = JsonSerializer.Deserialize<WorkspaceState>(stream, Json) ?? throw new InvalidDataException("备份为空。");
        result.Normalize();
        return result;
    }

    public void Save(WorkspaceState state)
    {
        Write(file, state, preserveOld ? file + ".bak" : null);
        preserveOld = true;
    }

    public static void Backup(string path, WorkspaceState state) => Write(path, state, null);

    private static void Write(string path, WorkspaceState state, string? backup)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, state, Json);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temp, path, backup);
            else File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    public void Dispose() => instanceLock.Dispose();
}
