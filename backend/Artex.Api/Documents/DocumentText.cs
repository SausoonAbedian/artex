using System.Diagnostics;
using System.Text;
using System.Text.Json.Serialization;

namespace Artex.Api.Documents;

// Saved as numbers: add a new value only at the end.
[JsonConverter(typeof(JsonStringEnumConverter<DocumentType>))]
public enum DocumentType { Docx, Pdf }

/// <summary>The file cannot be converted. The message is safe to show and to log: it never quotes the document.</summary>
public class DocumentTextException(string message) : Exception(message);

/// <summary>Turns an uploaded file into plain text with numbered lines ("12: text"), so an AI answer can point to a line.</summary>
public static class DocumentText
{
    public const int MaxFileBytes = 50 * 1024 * 1024;
    public const int MaxCharacters = 2_000_000;
    private const int MaxWorkerHeapBytes = 512 * 1024 * 1024;
    internal static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

    // Each worker may use the full heap limit, so only a few may run at once.
    private static readonly SemaphoreSlim Slots = new(2);

    // Files are untrusted, so they are read in a process of their own: a small file can unpack to any size
    // or loop for hours, and only a process has a hard memory limit and can be stopped.
    public static async Task<string> ExtractAsync(Stream file, DocumentType type, CancellationToken cancellationToken = default)
    {
        await Slots.WaitAsync(cancellationToken);
        try
        {
            using var worker = Process.Start(new ProcessStartInfo("dotnet", [typeof(DocumentText).Assembly.Location, DocumentTextWorker.Argument, type.ToString()])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true,
                Environment = { ["DOTNET_gcServer"] = "0", ["DOTNET_GCHeapHardLimit"] = MaxWorkerHeapBytes.ToString("X") },
            })!;
            // Read and dropped: a crash report could quote the document.
            worker.BeginErrorReadLine();

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeLimit);
            try
            {
                return Number(await RunAsync(worker, file, limit.Token));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new DocumentTextException("The file takes too long to read.");
            }
            finally
            {
                worker.Kill();
            }
        }
        finally
        {
            Slots.Release();
        }
    }

    private static async Task<string> RunAsync(Process worker, Stream file, CancellationToken cancellationToken)
    {
        var bytes = new byte[81920];
        var total = 0;
        int read;
        while ((read = await file.ReadAsync(bytes, cancellationToken)) > 0)
        {
            if ((total += read) > MaxFileBytes) throw new DocumentTextException($"The file is larger than {MaxFileBytes / 1024 / 1024} MB.");
            await worker.StandardInput.BaseStream.WriteAsync(bytes.AsMemory(0, read), cancellationToken);
        }
        if (total == 0) throw new DocumentTextException("The file is empty.");
        worker.StandardInput.Close();

        var text = new char[MaxCharacters + 1];
        var length = await worker.StandardOutput.ReadBlockAsync(text, cancellationToken);
        if (length > MaxCharacters) throw new DocumentTextException($"The file has more than {MaxCharacters} characters of text.");
        await worker.WaitForExitAsync(cancellationToken);

        return worker.ExitCode switch
        {
            0 => new string(text, 0, length),
            DocumentTextWorker.Protected => throw new DocumentTextException("The file is password-protected or in the old .doc format."),
            DocumentTextWorker.TooLarge => throw new DocumentTextException("The file unpacks to more data than allowed."),
            // The code tells a damaged file (3) from a worker that crashed or could not start.
            var code => throw new DocumentTextException($"The file is damaged or not of the given type (code {code})."),
        };
    }

    private static string Number(string text)
    {
        var numbered = new StringBuilder();
        var number = 0;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            // Control characters come from broken PDF fonts; PostgreSQL refuses \0.
            var clean = string.Concat(line.Where(c => c == '\t' || !char.IsControl(c))).TrimEnd();
            if (clean.Length > 0) numbered.Append(++number).Append(": ").Append(clean).Append('\n');
        }
        return number > 0 ? numbered.ToString() : throw new DocumentTextException("The file has no text. It may be a scan.");
    }
}
