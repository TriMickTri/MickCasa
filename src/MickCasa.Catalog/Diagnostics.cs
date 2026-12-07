using System.Globalization;
using System.Runtime.CompilerServices;

namespace MickCasa.Catalog;

public static class CodeTrace
{
    private static readonly object Gate = new();
    private static readonly AsyncLocal<Call?> CurrentCall = new();
    private static StreamWriter? writer;
    private static string? directory;
    private static volatile bool tracing;
    private static long nextCall;
    private static int activeCalls;

    public static void Configure(string dataDirectory, bool enabled)
    {
        lock (Gate)
        {
            tracing = false;
            if (!enabled)
            {
                if (activeCalls == 0) CloseWriter();
                return;
            }
            if (writer is not null && directory == dataDirectory)
            {
                tracing = true;
                return;
            }
            CloseWriter();
            try
            {
                writer = DiagnosticFiles.Open(dataDirectory, "code-trace.log");
                writer.AutoFlush = true;
                directory = dataDirectory;
                tracing = true;
            }
            catch (Exception error) when (DiagnosticFiles.IsWriteError(error)) { }
        }
    }

    private static void CloseWriter()
    {
        try { writer?.Dispose(); }
        catch (IOException) { }
        writer = null;
        activeCalls = 0;
    }

    public static Call? Enter([CallerMemberName] string member = "", [CallerFilePath] string file = "")
    {
        if (!tracing) return null;
        lock (Gate)
        {
            if (!tracing || writer is null) return null;
            var parent = CurrentCall.Value;
            while (parent is not null && !parent.IsActive(writer))
                parent = parent.Parent;
            var call = new Call(writer, ++nextCall, $"{Path.GetFileNameWithoutExtension(file)}.{member}", parent);
            CurrentCall.Value = call;
            activeCalls++;
            call.Write("ENTER");
            return call;
        }
    }

    public static bool ReadSetting(string dataDirectory)
    {
        try { return File.ReadAllText(Path.Combine(dataDirectory, "code-trace.txt")).Trim() == "on"; }
        catch (Exception error) when (DiagnosticFiles.IsWriteError(error)) { return false; }
    }

    public static void SaveSetting(string dataDirectory, bool enabled)
    {
        Directory.CreateDirectory(dataDirectory);
        string path = Path.Combine(dataDirectory, "code-trace.txt");
        File.WriteAllText(path + ".tmp", enabled ? "on" : "off");
        File.Move(path + ".tmp", path, overwrite: true);
        Configure(dataDirectory, enabled);
    }

    public sealed class Call : IDisposable
    {
        private readonly StreamWriter output;
        private readonly long id;
        private readonly string label;
        private readonly int depth;
        private bool completed;
        private string result = "rc=0";

        internal Call? Parent { get; }

        internal Call(StreamWriter output, long id, string member, Call? parent)
        {
            this.output = output;
            this.id = id;
            Parent = parent;
            depth = parent is null ? 0 : parent.depth + 1;
            label = new string('.', depth * 3) + member;
        }

        internal bool IsActive(StreamWriter currentWriter) => !completed && ReferenceEquals(output, currentWriter);

        public void Fail(Exception error) =>
            result = error is OperationCanceledException ? "rc=1 canceled" : $"rc=-1 {error.GetType().Name}";

        public void Incomplete() => result = "rc=2 incomplete";

        public void Dispose()
        {
            lock (Gate)
            {
                if (completed) return;
                completed = true;
                if (ReferenceEquals(CurrentCall.Value, this)) CurrentCall.Value = Parent;
                if (!ReferenceEquals(output, writer)) return;
                Write($"EXIT {result}");
                activeCalls--;
                if (!tracing && activeCalls == 0) CloseWriter();
            }
        }

        internal void Write(string entry)
        {
            lock (Gate)
            {
                if (!ReferenceEquals(output, writer)) return;
                try { output.WriteLine($"{DiagnosticFiles.Timestamp} {Environment.ProcessId}:{id} {label} {entry}"); }
                catch (Exception error) when (DiagnosticFiles.IsWriteError(error)) { }
            }
        }
    }
}

public static class ScanLog
{
    private static readonly object Gate = new();

    public static void Write(string dataDirectory, string scanId, IEnumerable<string> entries)
    {
        lock (Gate)
        {
            try
            {
                using var writer = DiagnosticFiles.Open(dataDirectory, "scan.log");
                foreach (string entry in entries)
                    writer.WriteLine($"{DiagnosticFiles.Timestamp} {scanId} {entry}");
            }
            catch (Exception error) when (DiagnosticFiles.IsWriteError(error)) { }
        }
    }

    public static string Entry(string action, string path) => $"{action} {System.Text.Json.JsonSerializer.Serialize(path)}";
}

internal static class DiagnosticFiles
{
    internal static string Timestamp => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    internal static StreamWriter Open(string dataDirectory, string name)
    {
        string directory = Directory.CreateDirectory(Path.Combine(dataDirectory, "diagnostics")).FullName;
        return new StreamWriter(new FileStream(Path.Combine(directory, name), FileMode.Append,
            FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
    }

    internal static bool IsWriteError(Exception error) => error is IOException or UnauthorizedAccessException;
}
