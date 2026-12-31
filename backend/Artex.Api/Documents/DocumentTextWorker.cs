using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace Artex.Api.Documents;

// The process that DocumentText starts: file on standard input, text on standard output, result as exit code.
static class DocumentTextWorker
{
    public const string Argument = "extract-text";
    public const int Damaged = 3, Protected = 4, TooLarge = 5;

    public static int Run(string type)
    {
        // At once, because PdfPig swallows this error and would go on without the text.
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            if (e.Exception is OutOfMemoryException) Environment.Exit(TooLarge);
        };
        // DocumentText stops this process sooner, unless the API itself died.
        using var clock = new Timer(_ => Environment.Exit(Damaged), null, DocumentText.TimeLimit * 2, Timeout.InfiniteTimeSpan);
        try
        {
            using var file = new MemoryStream();
            using (var input = Console.OpenStandardInput()) input.CopyTo(file);
            file.Position = 0;
            using var output = new StreamWriter(Console.OpenStandardOutput());
            if (type == nameof(DocumentType.Pdf)) return WritePdf(file, output);
            return WriteDocx(file, output);
        }
        catch (Exception)
        {
            return Damaged;
        }
    }

    private static int WritePdf(Stream file, TextWriter output)
    {
        try
        {
            using var pdf = PdfDocument.Open(file);
            foreach (var page in pdf.GetPages()) output.WriteLine(ContentOrderTextExtractor.GetText(page));
            return 0;
        }
        catch (PdfDocumentEncryptedException)
        {
            return Protected;
        }
    }

    // shortcut: leaves out automatic list and heading numbers, headers and footers; read numbering.xml when answers must quote "3.2".
    private static int WriteDocx(MemoryStream file, TextWriter output)
    {
        // Word puts a password-protected .docx in the container that old .doc files use.
        if (file.GetBuffer().AsSpan(0, (int)file.Length).StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0])) return Protected;

        using var zip = new ZipArchive(file);
        using var rels = OpenXml(zip.GetEntry("_rels/.rels")!);
        var main = XDocument.Load(rels).Root!.Elements()
            .First(r => r.Attribute("Type")!.Value.EndsWith("/officeDocument")).Attribute("Target")!.Value.TrimStart('/');
        WriteWordXml(zip.GetEntry(main)!, output);
        var folder = main[..(main.LastIndexOf('/') + 1)];
        foreach (var notes in new[] { "footnotes.xml", "endnotes.xml" })
        {
            if (zip.GetEntry(folder + notes) is { } entry) WriteWordXml(entry, output);
        }
        return 0;
    }

    // XmlReader's defaults refuse a DTD, so no entities and no outside files.
    private static XmlReader OpenXml(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new() { CloseInput = true });

    // Names without namespace: Word has two sets of namespaces, and formulas keep their text in m:t.
    private static void WriteWordXml(ZipArchiveEntry entry, TextWriter output)
    {
        using var xml = OpenXml(entry);
        xml.Read();
        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element)
            {
                switch (xml.LocalName)
                {
                    // Paragraph settings, text removed with track changes, and a second copy of text boxes.
                    case "pPr" or "del" or "moveFrom" or "Fallback":
                        xml.Skip();
                        continue;
                    case "t":
                        output.Write(xml.ReadElementContentAsString());
                        continue;
                    case "p" or "br" or "cr":
                        output.WriteLine();
                        break;
                    case "tab" or "ptab":
                        output.Write('\t');
                        break;
                    case "noBreakHyphen":
                        output.Write('-');
                        break;
                }
            }
            else if (xml is { NodeType: XmlNodeType.EndElement, LocalName: "p" })
            {
                output.WriteLine();
            }
            xml.Read();
        }
    }
}
