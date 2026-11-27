namespace NetPulse.Core.Utilities;

public interface IAppLogger
{
    bool Enabled { get; set; }
    string LogDirectory { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
}

public sealed class FileLogger : IAppLogger
{
    private readonly object _gate = new();
    private readonly string _logFilePath;
    private readonly long _maxFileBytes;
    private readonly int _maxArchivedFiles;

    public bool Enabled { get; set; } = true;
    public string LogDirectory { get; }

    public FileLogger(string logDirectory, string fileName = "netpulse.log", long maxFileBytes = 5 * 1024 * 1024, int maxArchivedFiles = 3)
    {
        LogDirectory = logDirectory;
        _logFilePath = Path.Combine(logDirectory, fileName);
        _maxFileBytes = maxFileBytes;
        _maxArchivedFiles = maxArchivedFiles;
        Directory.CreateDirectory(logDirectory);
    }

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        if (!Enabled) return;

        try
        {
            lock (_gate)
            {
                RotateIfNeeded();
                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
                if (ex is not null)
                {
                    line += Environment.NewLine + ex;
                }
                File.AppendAllText(_logFilePath, line + Environment.NewLine);
            }
        }
        catch
        {
            // Never crash the app due to logging I/O issues.
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logFilePath)) return;
        var info = new FileInfo(_logFilePath);
        if (info.Length < _maxFileBytes) return;

        for (int i = _maxArchivedFiles; i >= 1; i--)
        {
            var src = i == 1 ? _logFilePath : $"{_logFilePath}.{i - 1}";
            var dst = $"{_logFilePath}.{i}";
            if (File.Exists(dst))
            {
                File.Delete(dst);
            }
            if (File.Exists(src))
            {
                File.Move(src, dst);
            }
        }
    }
}
