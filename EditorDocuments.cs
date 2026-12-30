using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Xml.Linq;

namespace Scribe;

static class EditorDocuments
{
    record BlockText(string Value, bool Highlight = false, bool Note = false, bool Heading = false);
    static IEnumerable<BlockText> Blocks(IEnumerable<Line> lines)
    {
        var b = new StringBuilder();
        Line? prev = null;
        foreach (var line in lines)
        {
            if (b.Length > 0 && prev != null && (prev.Speaker != line.Speaker || prev.Highlight != line.Highlight ||
                line.Start - prev.End > 1400 || b.Length > 480 || !string.IsNullOrWhiteSpace(line.Annotation)))
            {
                yield return new(b.ToString(), prev.Highlight);
                b.Clear();
            }
            if (b.Length == 0)
                b.Append(line.Author);
            else
                b.Append(' ');
            b.Append(line.Text);
            prev = line;
            if (!string.IsNullOrWhiteSpace(line.Annotation))
            {
                yield return new(b.ToString(), line.Highlight);
                b.Clear();
                yield return new(line.Time + "  " + line.Annotation, Note: true);
            }
        }
        if (b.Length > 0)
            yield return new(b.ToString(), prev?.Highlight == true);
    }
    public static string Paragraphs(IEnumerable<Line> lines) =>
        string.Join(Environment.NewLine + Environment.NewLine, Blocks(lines).Where(b => !b.Note).Select(b => b.Value));
    static IEnumerable<BlockText> Document(Session session)
    {
        yield return new(session.Title, Heading: true);
        foreach (var block in Blocks(session.Lines))
            yield return block;
        if (!string.IsNullOrWhiteSpace(session.Notes))
        {
            yield return new("Notes", Heading: true);
            yield return new(session.Notes);
        }
    }
    public static Task WriteAsync(string path, string format, Session session)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                Write(path, format, session);
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        })
        {
            IsBackground = true
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return done.Task;
    }
    public static void Write(string path, string format, Session session)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (format == "pdf")
                    WritePdf(file, session);
                else if (format == "docx")
                    WriteWord(file, session);
                else
                    throw new ArgumentException("Unsupported format.");
            }
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    static void WriteWord(Stream file, Session session)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Create, true);
        void Part(string name, XElement xml)
        {
            using var stream = zip.CreateEntry(name).Open();
            xml.Save(stream, SaveOptions.DisableFormatting);
        }
        XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Part("[Content_Types].xml", new XElement(types + "Types",
            new XElement(types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(types + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"))));
        Part("_rels/.rels", new XElement(rel + "Relationships", new XElement(rel + "Relationship", new XAttribute("Id", "rId1"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
            new XAttribute("Target", "word/document.xml"))));
        var body = new XElement(w + "body");
        foreach (var block in Document(session))
            foreach (string line in block.Value.ReplaceLineEndings("\n").Split('\n'))
            {
                var style = new XElement(w + "rPr");
                if (block.Heading)
                    style.Add(new XElement(w + "b"));
                if (block.Note)
                    style.Add(new XElement(w + "i"));
                style.Add(new XElement(w + "color", new XAttribute(w + "val", block.Note ? "3E5299" : "182231")),
                    new XElement(w + "sz", new XAttribute(w + "val", block.Heading ? 36 : block.Note ? 20 : 23)));
                if (block.Highlight)
                    style.Add(new XElement(w + "highlight", new XAttribute(w + "val", "yellow")));
                body.Add(new XElement(w + "p", new XElement(w + "pPr", new XElement(w + "spacing", new XAttribute(w + "after", "160"))),
                    new XElement(w + "r", style, new XElement(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line))));
            }
        Part("word/document.xml", new XElement(w + "document", new XAttribute(XNamespace.Xmlns + "w", w), body));
    }

    // WPF supplies shaping and font fallback. Render one page at a time for a printable, offline PDF.
    static void WritePdf(Stream file, Session session)
    {
        const int width = 794, height = 1123;
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 16,
            PageWidth = width,
            PageHeight = height,
            ColumnWidth = width,
            PagePadding = new Thickness(64),
            Background = Brushes.White,
            Foreground = Brushes.Black,
            TextAlignment = TextAlignment.Left
        };
        foreach (var b in Document(session))
        {
            var p = new Paragraph(new Run(b.Value)) { Margin = new Thickness(0, 0, 0, 14) };
            if (b.Highlight)
                p.Background = Brushes.LightGoldenrodYellow;
            if (b.Note)
            {
                p.FontStyle = FontStyles.Italic;
                p.Foreground = Brushes.DarkSlateBlue;
                p.FontSize = 14;
            }
            if (b.Heading)
            {
                p.FontSize = 25;
                p.FontWeight = FontWeights.SemiBold;
                p.KeepWithNext = true;
            }
            doc.Blocks.Add(p);
        }
        var paginator = ((IDocumentPaginatorSource)doc).DocumentPaginator;
        if (paginator is DynamicDocumentPaginator dynamicPages)
            dynamicPages.IsBackgroundPaginationEnabled = false;
        paginator.PageSize = new Size(width, height);
        paginator.ComputePageCount();
        int count = paginator.PageCount;
        if (count == 0)
            throw new InvalidDataException("No pages to export.");
        var offsets = new long[3 + count * 3];
        void Print(string s) => file.Write(Encoding.ASCII.GetBytes(s));
        void Begin(int id)
        {
            offsets[id] = file.Position;
            Print($"{id} 0 obj\n");
        }
        Print("%PDF-1.4\n");
        Begin(1);
        Print("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(2);
        Print($"<< /Type /Pages /Count {count} /Kids [");
        for (int i = 0; i < count; i++)
            Print($"{3 + i * 3} 0 R ");
        Print("] >>\nendobj\n");
        for (int i = 0; i < count; i++)
        {
            using var page = paginator.GetPage(i);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var rect = new Rect(0, 0, width, height);
                dc.DrawRectangle(Brushes.White, null, rect);
                var brush = new VisualBrush(page.Visual) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = rect, Stretch = Stretch.Fill };
                dc.DrawRectangle(brush, null, rect);
                var number = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.DimGray, 2);
                dc.DrawText(number, new Point(width - 85, height - 46));
            }
            var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var codec = new JpegBitmapEncoder { QualityLevel = 93 };
            codec.Frames.Add(BitmapFrame.Create(bitmap));
            using var jpg = new MemoryStream();
            codec.Save(jpg);
            int id = 3 + i * 3;
            Begin(id);
            Print($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Img {id + 2} 0 R >> >> /Contents {id + 1} 0 R >>\nendobj\n");
            const string draw = "q 595 0 0 842 0 0 cm /Img Do Q\n";
            Begin(id + 1);
            Print($"<< /Length {draw.Length} >>\nstream\n{draw}endstream\nendobj\n");
            Begin(id + 2);
            Print($"<< /Type /XObject /Subtype /Image /Width {width * 2} /Height {height * 2} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpg.Length} >>\nstream\n");
            jpg.WriteTo(file);
            Print("\nendstream\nendobj\n");
        }
        long start = file.Position;
        Print($"xref\n0 {offsets.Length}\n0000000000 65535 f \n");
        foreach (long offset in offsets.Skip(1))
            Print(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Print($"trailer\n<< /Size {offsets.Length} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
    }
}
