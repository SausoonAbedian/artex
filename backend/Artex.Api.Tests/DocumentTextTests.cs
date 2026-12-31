using System.IO.Compression;
using System.Text;
using Artex.Api.Documents;

namespace Artex.Api.Tests;

public class DocumentTextTests
{
    [Fact]
    public async Task Docx_becomes_numbered_lines()
    {
        var text = await Extract(DocumentType.Docx, Docx("""
            <w:p><w:pPr><w:tabs><w:tab w:val="left"/></w:tabs></w:pPr><w:r><w:t>First </w:t></w:r><w:r><w:t>line ü€</w:t></w:r></w:p>
            <w:p/>
            <w:p><w:r><w:t>a</w:t><w:tab/><w:t>b</w:t><w:br/><w:t>c</w:t></w:r></w:p>
            <w:p><w:del><w:r><w:delText>gone</w:delText></w:r></w:del><w:moveFrom><w:r><w:t>moved</w:t></w:r></w:moveFrom><w:ins><w:r><w:t>kept</w:t></w:r></w:ins></w:p>
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>cell 1</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>cell 2</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            """, ("word/footnotes.xml", Word("<w:p><w:r><w:t>note</w:t></w:r></w:p>"))));

        Assert.Equal("1: First line ü€\n2: a\tb\n3: c\n4: kept\n5: cell 1\n6: cell 2\n7: note\n", text);
    }

    [Fact]
    public async Task Pdf_becomes_numbered_lines_across_pages()
    {
        var text = await Extract(DocumentType.Pdf, Pdf(
            "BT /F1 12 Tf 50 700 Td (First line) Tj 0 -20 Td (Second line) Tj ET", "BT /F1 12 Tf 50 700 Td (Next page) Tj ET"));

        Assert.Equal("1: First line\n2: Second line\n3: Next page\n", text);
    }

    [Theory]
    [InlineData(DocumentType.Docx)]
    [InlineData(DocumentType.Pdf)]
    public async Task Bad_files_get_a_clear_error_that_quotes_nothing(DocumentType type)
    {
        var good = type == DocumentType.Docx ? Docx("<w:p><w:r><w:t>secret</w:t></w:r></w:p>") : Pdf("BT /F1 12 Tf (secret) Tj ET");
        var noText = type == DocumentType.Docx ? Docx("<w:p/>") : Pdf("");

        Assert.Equal("The file is empty.", await Error(type, []));
        Assert.Equal("The file has no text. It may be a scan.", await Error(type, noText));
        Assert.StartsWith("The file is damaged", await Error(type, "secret, not a document"u8.ToArray()));
        Assert.StartsWith("The file is damaged", await Error(type == DocumentType.Docx ? DocumentType.Pdf : DocumentType.Docx, good));
        Assert.Equal("The file is larger than 50 MB.", await Error(type, new byte[DocumentText.MaxFileBytes + 1]));
    }

    [Fact]
    public async Task Cut_off_docx_is_refused()
    {
        var docx = Docx("<w:p><w:r><w:t>secret</w:t></w:r></w:p>");

        Assert.StartsWith("The file is damaged", await Error(DocumentType.Docx, docx[..(docx.Length / 2)]));
    }

    [Fact]
    public async Task Encrypted_files_are_refused()
    {
        const string message = "The file is password-protected or in the old .doc format.";
        var key = new string('0', 64);

        Assert.Equal(message, await Error(DocumentType.Docx, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0]));
        Assert.Equal(message, await Error(DocumentType.Pdf, PdfFile(
            $"/Encrypt << /Filter /Standard /V 1 /R 2 /P -4 /O <{key}> /U <{key}> >> /ID [<00> <00>]", PageObjects("BT /F1 12 Tf (secret) Tj ET"))));
    }

    [Fact]
    public async Task Docx_with_entities_or_an_outside_file_is_refused()
    {
        var secret = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secret, "secret");
            var xml = $"<!DOCTYPE x [<!ENTITY e SYSTEM \"{new Uri(secret)}\">]>" + Word("<w:p><w:r><w:t>&e;</w:t></w:r></w:p>");

            Assert.StartsWith("The file is damaged", await Error(DocumentType.Docx, Zip(Rels, ("word/document.xml", xml))));
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Fact]
    public async Task Small_docx_that_unpacks_to_a_gigabyte_is_refused()
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, Rels);
            using var entry = zip.CreateEntry("word/document.xml", CompressionLevel.Fastest).Open();
            entry.Write("<d><t>"u8);
            WriteGigabyte(entry);
        }

        Assert.Equal("The file unpacks to more data than allowed.", await Error(DocumentType.Docx, file.ToArray()));
    }

    [Fact]
    public async Task Small_pdf_that_unpacks_to_a_gigabyte_is_refused()
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) WriteGigabyte(zlib);
        var objects = PageObjects("");
        objects[^1] = [.. Latin($"<< /Filter /FlateDecode /Length {packed.Length} >> stream\n"), .. packed.ToArray(), .. Latin("\nendstream")];

        Assert.Equal("The file unpacks to more data than allowed.", await Error(DocumentType.Pdf, PdfFile("", objects)));
    }

    [Fact]
    public async Task Too_much_text_is_refused() =>
        Assert.Equal("The file has more than 2000000 characters of text.",
            await Error(DocumentType.Docx, Docx($"<w:p><w:r><w:t>{new string('a', DocumentText.MaxCharacters + 1)}</w:t></w:r></w:p>")));

    [Fact]
    public async Task Caller_can_cancel() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DocumentText.ExtractAsync(new MemoryStream(Pdf("")), DocumentType.Pdf, new CancellationToken(canceled: true)));

    private static Task<string> Extract(DocumentType type, byte[] file) => DocumentText.ExtractAsync(new MemoryStream(file), type);

    private static async Task<string> Error(DocumentType type, byte[] file)
    {
        var error = await Assert.ThrowsAsync<DocumentTextException>(() => Extract(type, file));
        Assert.DoesNotContain("secret", error.ToString());
        return error.Message;
    }

    private static readonly (string, string) Rels = ("_rels/.rels", """
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1"
          Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
        """);

    private static string Word(string body) =>
        $"<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>{body}</w:body></w:document>";

    internal static byte[] Docx(string body, params (string, string)[] more) => Zip([Rels, ("word/document.xml", Word(body)), .. more]);

    private static byte[] Zip(params (string, string)[] entries)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create)) Write(zip, entries);
        return file.ToArray();
    }

    private static void Write(ZipArchive zip, params (string Name, string Text)[] entries)
    {
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
    }

    private static void WriteGigabyte(Stream stream)
    {
        var megabyte = new byte[1024 * 1024];
        Array.Fill(megabyte, (byte)' ');
        for (var i = 0; i < 1024; i++) stream.Write(megabyte);
    }

    private static byte[] Pdf(params string[] pages) => PdfFile("", PageObjects(pages));

    private static List<byte[]> PageObjects(params string[] pages)
    {
        var kids = string.Join(' ', pages.Select((_, i) => $"{4 + i * 2} 0 R"));
        List<byte[]> objects =
        [
            Latin("<< /Type /Catalog /Pages 2 0 R >>"),
            Latin($"<< /Type /Pages /Kids [{kids}] /Count {pages.Length} >>"),
            Latin("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        ];
        foreach (var content in pages)
        {
            objects.Add(Latin($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {objects.Count + 2} 0 R >>"));
            objects.Add(Latin($"<< /Length {content.Length} >> stream\n{content}\nendstream"));
        }
        return objects;
    }

    private static byte[] PdfFile(string trailer, List<byte[]> objects)
    {
        using var file = new MemoryStream();
        file.Write("%PDF-1.4\n"u8);
        var offsets = new List<long>();
        foreach (var body in objects)
        {
            offsets.Add(file.Position);
            file.Write([.. Latin($"{offsets.Count} 0 obj\n"), .. body, .. Latin("\nendobj\n")]);
        }
        var xref = file.Position;
        file.Write(Latin($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n" + string.Concat(offsets.Select(o => $"{o:D10} 00000 n \n"))
            + $"trailer << /Size {objects.Count + 1} /Root 1 0 R {trailer} >>\nstartxref\n{xref}\n%%EOF"));
        return file.ToArray();
    }

    private static byte[] Latin(string text) => Encoding.Latin1.GetBytes(text);
}
