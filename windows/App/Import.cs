using System.IO;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace Teleprompter;

public static class ScriptImport
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly MarkdownPipeline MarkdownParser = new MarkdownPipelineBuilder().DisableHtml().Build();

    public static string Read(string path, bool gb18030 = false)
    {
        if (new FileInfo(path).Length > 50 * 1024 * 1024) throw new InvalidDataException("请选择小于 50 MB 的稿件文件。");
        var value = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" => ReadText(path, gb18030),
            ".md" => ReadMarkdown(ReadText(path, false)),
            ".docx" => ReadWord(path),
            _ => throw new InvalidDataException("请选择 TXT、DOCX 或 Markdown 文件。")
        };
        value = value.ReplaceLineEndings("\n").Trim();
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("文件没有可提取的正文。");
        if (value.Length > 300000) throw new InvalidDataException("单稿最多支持 300,000 字符，请将长稿拆分后导入播放队列。");
        return value;
    }

    private static string ReadText(string path, bool gb18030)
    {
        var data = File.ReadAllBytes(path);
        var bytes = data.AsSpan();
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return Utf8.GetString(bytes[3..]);
        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE })) return new UnicodeEncoding(false, true, true).GetString(bytes[2..]);
        if (bytes.StartsWith(new byte[] { 0xFE, 0xFF })) return new UnicodeEncoding(true, true, true).GetString(bytes[2..]);
        if (!gb18030) return Utf8.GetString(data);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding("GB18030", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(data);
    }

    private static string ReadWord(string path)
    {
        using var doc = WordprocessingDocument.Open(path, false, new OpenSettings { MaxCharactersInPart = 25_000_000 });
        var body = doc.MainDocumentPart?.Document?.Body ?? throw new InvalidDataException("Word 文件中没有正文。");
        var result = new StringBuilder();
        foreach (var paragraph in body.Descendants<Word.Paragraph>())
        {
            if (paragraph.ParagraphProperties?.NumberingProperties is not null) result.Append("• ");
            foreach (var item in paragraph.Descendants().Where(element => element.Ancestors<Word.Paragraph>().FirstOrDefault() == paragraph))
            {
                switch (item)
                {
                    case Word.Text text: result.Append(text.Text); break;
                    case Word.Break or Word.CarriageReturn: result.Append('\n'); break;
                    case Word.TabChar: result.Append('\t'); break;
                }
            }
            result.Append('\n');
        }
        return result.ToString();
    }

    private static string ReadMarkdown(string source)
    {
        var output = new StringBuilder();
        foreach (var block in Markdown.Parse(source, MarkdownParser)) RenderBlock(block, output, 0);
        return output.ToString();
    }

    private static void RenderBlock(Block block, StringBuilder output, int depth)
    {
        switch (block)
        {
            case ListBlock list:
                var ordinal = int.TryParse(list.OrderedStart, out var start) ? start : 1;
                foreach (var child in list.OfType<ListItemBlock>())
                {
                    output.Append(' ', depth * 2).Append(list.IsOrdered ? $"{ordinal++}. " : "• ");
                    foreach (var item in child) RenderBlock(item, output, depth + 1);
                }
                break;
            case ContainerBlock container:
                foreach (var child in container) RenderBlock(child, output, depth);
                break;
            case LeafBlock { Inline: not null } text:
                foreach (var item in text.Inline) RenderInline(item, output);
                output.Append(depth == 0 ? "\n\n" : "\n");
                break;
            case CodeBlock code:
                output.Append(code.Lines.ToString()).Append("\n\n");
                break;
        }
    }

    private static void RenderInline(Inline item, StringBuilder output)
    {
        switch (item)
        {
            case LiteralInline text: output.Append(text.Content.ToString()); break;
            case CodeInline code: output.Append(code.Content); break;
            case AutolinkInline link: output.Append(link.Url); break;
            case HtmlEntityInline entity: output.Append(entity.Transcoded.ToString()); break;
            case LineBreakInline line: output.Append(line.IsHard ? '\n' : ' '); break;
            case ContainerInline container:
                foreach (var child in container) RenderInline(child, output);
                break;
        }
    }
}
