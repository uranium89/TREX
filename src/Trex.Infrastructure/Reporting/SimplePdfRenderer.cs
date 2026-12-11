using System.Globalization;
using System.Text;

using Trex.Application.Reporting;

namespace Trex.Infrastructure.Reporting;

/// <summary>
/// Minimal text PDF renderer for portable reports. It emits a valid PDF 1.4 document with a
/// stand-in Helvetica font; no scripting, embedded files, or external resources are used.
/// </summary>
public sealed class SimplePdfRenderer : IPdfRenderer
{
    private const int LinesPerPage = 48;

    public byte[] Render(string title, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var pages = new List<string[]>();
        var allLines = new List<string> { title, string.Empty };
        allLines.AddRange(lines);
        for (var index = 0; index < allLines.Count; index += LinesPerPage)
        {
            pages.Add(allLines.Skip(index).Take(LinesPerPage).ToArray());
        }

        if (pages.Count == 0)
        {
            pages.Add([]);
        }

        var objects = new List<string>();
        var pageObjectIds = new List<int>();
        var nextId = 4;
        var pageContents = new List<(int PageId, int ContentId, string[] PageLines)>();
        foreach (var pageLines in pages)
        {
            var pageId = nextId++;
            var contentId = nextId++;
            pageObjectIds.Add(pageId);
            pageContents.Add((pageId, contentId, pageLines));
        }

        objects.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objects.Add($"<< /Type /Pages /Kids [{string.Join(' ', pageObjectIds.Select(id => $"{id} 0 R"))}] /Count {pageObjectIds.Count} >>");
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");

        foreach (var (pageId, contentId, pageLines) in pageContents)
        {
            var content = BuildContent(pageLines);
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>");
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream");
        }

        var builder = new StringBuilder();
        builder.Append("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.Append(index + 1).Append(" 0 obj\n").Append(objects[index]).Append("\nendobj\n");
        }

        var xrefOffset = Encoding.ASCII.GetByteCount(builder.ToString());
        builder.Append("xref\n0 ").Append(objects.Count + 1).Append('\n')
            .Append("0000000000 65535 f \n");
        for (var index = 1; index < offsets.Count; index++)
        {
            builder.Append(offsets[index].ToString("D10", CultureInfo.InvariantCulture))
                .Append(" 00000 n \n");
        }

        builder.Append("trailer\n<< /Size ").Append(objects.Count + 1)
            .Append(" /Root 1 0 R >>\nstartxref\n").Append(xrefOffset)
            .Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static string BuildContent(string[] lines)
    {
        var builder = new StringBuilder("BT\n/F1 10 Tf\n14 TL\n50 800 Td\n");
        foreach (var line in lines)
        {
            builder.Append('(').Append(Escape(line)).Append(") Tj\nT*\n");
        }

        builder.Append("ET");
        return builder.ToString();
    }

    private static string Escape(string line)
    {
        var ascii = new string(line.Select(character =>
            character is >= ' ' and <= '~' ? character : '?').ToArray());
        return ascii.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
    }
}