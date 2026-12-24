namespace DAI.Emulator.Core;

public enum DaiLogLevel { Detail, Info, Warning, Error }

public readonly record struct DaiLogEntry(DateTime Time, DaiLogLevel Level, string Source, string Message, int Repeat);

/// <summary>Collects what happens in the emulated machine (disk unit, cassette, start/stop) so the user can follow it in a window.
/// Single threaded; identical consecutive messages are merged into one with a repeat count.</summary>
public sealed class DaiLog
{
    private readonly List<DaiLogEntry> entries = new();
    public const int MaxEntries = 5000;
    /// <summary>Raised for each new entry (isUpdate = false) or when the last entry's repeat count increased (isUpdate = true).</summary>
    public event Action<DaiLogEntry, bool>? Added;
    public int ErrorCount { get; private set; }
    public int WarningCount { get; private set; }
    public IReadOnlyList<DaiLogEntry> Entries => entries;

    public void Add(DaiLogLevel level, string source, string message)
    {
        if (level == DaiLogLevel.Error) ErrorCount++;
        else if (level == DaiLogLevel.Warning) WarningCount++;
        if (entries.Count > 0)
        {
            var last = entries[^1];
            if (last.Level == level && last.Source == source && last.Message == message)
            {
                var upd = last with { Repeat = last.Repeat + 1, Time = DateTime.Now };
                entries[^1] = upd; Added?.Invoke(upd, true);
                return;
            }
        }
        var e = new DaiLogEntry(DateTime.Now, level, source, message, 1);
        entries.Add(e);
        if (entries.Count > MaxEntries) entries.RemoveRange(0, entries.Count - MaxEntries + 500);
        Added?.Invoke(e, false);
    }

    public void Info(string source, string message) => Add(DaiLogLevel.Info, source, message);
    public void Detail(string source, string message) => Add(DaiLogLevel.Detail, source, message);
    public void Warn(string source, string message) => Add(DaiLogLevel.Warning, source, message);
    public void Error(string source, string message) => Add(DaiLogLevel.Error, source, message);
    public void Clear() { entries.Clear(); ErrorCount = WarningCount = 0; }
}
