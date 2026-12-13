using System.Text;

namespace VirtualPacDrive.Core.Util;

/// <summary>
/// A small thread-safe log: lines go to a rotating file (1 MB, 3 files) and to a ring buffer the Diagnostics page shows.
/// Nothing in here may ever throw -- logging must not be able to take the program down.
/// </summary>
public static class Log
{
    private const int RingSize = 600;
    private const long MaxFileBytes = 1_000_000;

    private static readonly object Gate = new();
    private static readonly Queue<string> Ring = new();
    private static string? _path;

    /// <summary>Raised (on the calling thread) with every new line.</summary>
    public static event Action<string>? LineWritten;

    public static string? FilePath => _path;

    /// <summary>Starts writing to <paramref name="path"/> (null: keep lines in memory only).</summary>
    public static void Init(string? path)
    {
        lock (Gate)
        {
            _path = path;
            try
            {
                if (path is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    Rotate(path);
                }
            }
            catch (Exception)
            {
                _path = null;
            }
        }
    }

    public static void Debug(string message) => Write("DBG", message);

    public static void Info(string message) => Write("INF", message);

    public static void Warn(string message) => Write("WRN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    /// <summary>The most recent lines, oldest first.</summary>
    public static IReadOnlyList<string> Snapshot()
    {
        lock (Gate)
        {
            return [.. Ring];
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Ring.Clear();
        }
    }

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}";
        lock (Gate)
        {
            Ring.Enqueue(line);
            while (Ring.Count > RingSize)
            {
                Ring.Dequeue();
            }

            if (_path is not null)
            {
                try
                {
                    File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8);
                    if (new FileInfo(_path).Length > MaxFileBytes)
                    {
                        Rotate(_path);
                    }
                }
                catch (Exception)
                {
                    // A locked or full disk is not worth a crash.
                }
            }
        }

        try
        {
            LineWritten?.Invoke(line);
        }
        catch (Exception)
        {
            // A broken listener must not break the caller.
        }
    }

    private static void Rotate(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length <= MaxFileBytes)
        {
            return;
        }

        string older = path + ".2";
        string old = path + ".1";
        if (File.Exists(older))
        {
            File.Delete(older);
        }

        if (File.Exists(old))
        {
            File.Move(old, older);
        }

        File.Move(path, old);
    }
}
