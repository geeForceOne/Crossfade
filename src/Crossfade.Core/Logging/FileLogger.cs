using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Crossfade.Core.Logging;

// Writes the app's log to one file per day in the data volume (logs/crossfade-2026-12-05.log), so it
// survives restarts and can be read on Admin → Logs. Files older than LogFiles.KeepDays are deleted.
// Writing happens on a background task; logging never waits for the disk.
public sealed class FileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly string _directory;
    private readonly Func<DateTime> _utcNow;
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly Task _writer;
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public FileLoggerProvider(string directory, Func<DateTime>? utcNow = null)
    {
        _directory = directory;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        Directory.CreateDirectory(directory);
        _writer = Task.Run(WriteLoopAsync);
    }

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, c => new FileLogger(this, c));

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    private void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private async Task WriteLoopAsync()
    {
        string? openDay = null;
        StreamWriter? file = null;
        try
        {
            while (await _queue.Reader.WaitToReadAsync())
            {
                while (_queue.Reader.TryRead(out var line))
                {
                    var day = line[..10];
                    if (day != openDay)
                    {
                        if (file is not null) await file.DisposeAsync();
                        file = Open(day);
                        openDay = day;
                        LogFiles.DeleteOld(_directory, _utcNow());
                    }
                    if (file is not null)
                        await file.WriteAsync(line);
                }
                if (file is not null)
                    await file.FlushAsync();
            }
        }
        finally
        {
            if (file is not null) await file.DisposeAsync();
        }
    }

    // Shared for reading, so the Logs page can show the file while it's written. A file that can't be
    // opened (disk full, permissions) loses its lines; the console log still has them.
    private StreamWriter? Open(string day)
    {
        try
        {
            var stream = new FileStream(Path.Combine(_directory, LogFiles.NameOf(day)), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return new StreamWriter(stream, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't open the log file in {_directory}: {ex.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        try { _writer.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { }
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        private readonly string _source = LogFiles.ShortCategory(category);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var context = new List<string>();
            owner._scopes.ForEachScope((scope, list) =>
            {
                if (scope?.ToString() is { Length: > 0 } text && !list.Contains(text)) list.Add(text);
            }, context);
            var entry = new LogEntry(owner._utcNow(), logLevel, _source, string.Join(" · ", context), formatter(state, exception), exception?.ToString());
            owner.Enqueue(LogFiles.Format(entry));
        }
    }
}
