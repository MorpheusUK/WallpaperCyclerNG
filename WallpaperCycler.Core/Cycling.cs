namespace WallpaperCycler.Core;

public sealed class Cycle(TimeProvider clock, Func<int, int> randomIndex)
{
    private readonly List<string> history = [];
    private int historyIndex = -1;
    private int sequenceStartIndex;
    private DateTimeOffset deadline;
    private IReadOnlyList<TimeOnly> dailyTimes = [];
    public string? Current => historyIndex < 0 ? null : history[historyIndex];
    public bool Running { get; private set; }
    public TimeSpan Interval { get; private set; }
    public TimeSpan? Remaining => Running ? TimeSpan.FromTicks(Math.Max(0, (deadline - clock.GetUtcNow()).Ticks)) : null;
    public bool Due => Remaining == TimeSpan.Zero;

    public void Configure(bool running, TimeSpan interval, IReadOnlyList<TimeOnly>? times = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        Interval = interval;
        dailyTimes = times ?? [];
        Running = running;
        ResetDeadline();
    }

    public void Stop() => Running = false;
    public void ResumeIntervalFrom(DateTimeOffset lastCycle)
    {
        if (dailyTimes.Count == 0)
            deadline = lastCycle + Interval;
    }

    public void ResetDeadline()
    {
        var now = clock.GetUtcNow();
        deadline = dailyTimes.Count == 0 ? now + Interval : NextDaily(now, clock.LocalTimeZone, dailyTimes);
    }

    private static DateTimeOffset NextDaily(DateTimeOffset now, TimeZoneInfo zone, IReadOnlyList<TimeOnly> times)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        while (true)
        {
            DateTimeOffset? earliest = null;
            foreach (var time in times)
            {
                var local = date.ToDateTime(time);
                if (zone.IsInvalidTime(local))
                    continue;
                var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
                var candidate = new DateTimeOffset(local, offset);
                if (candidate > now && (earliest is null || candidate < earliest))
                    earliest = candidate;
            }
            if (earliest is { } next)
                return next;
            date = date.AddDays(1);
        }
    }

    public string? Next(IReadOnlyList<string> ordered, Func<string, bool> eligible, bool random,
        bool fromBeginning = false, Func<string, bool>? category = null, string? savedCategoryAnchor = null)
    {
        string? anchor = fromBeginning ? null : Current;
        if (!fromBeginning && category is not null && (anchor is null || !category(anchor)))
            anchor = history.Take(historyIndex + 1).Skip(sequenceStartIndex).LastOrDefault(category) ?? savedCategoryAnchor;
        bool Candidate(string path) => eligible(path) && (category is null || category(path));
        if (random)
        {
            var available = ordered.Where(Candidate).ToArray();
            if (category is not null && available.Length > 1)
                available = available.Where(path => !StringComparer.OrdinalIgnoreCase.Equals(path, Current)).ToArray();
            return available.Length == 0 ? null : available[randomIndex(available.Length)];
        }

        var currentIndex = -1;
        for (var index = 0; index < ordered.Count; index++)
            if (StringComparer.OrdinalIgnoreCase.Equals(ordered[index], anchor))
            {
                currentIndex = index;
                break;
            }

        for (var offset = 1; offset <= ordered.Count; offset++)
        {
            var candidate = ordered[(currentIndex + offset) % ordered.Count];
            if (Candidate(candidate))
                return candidate;
        }
        return null;
    }

    public string? Previous => historyIndex > 0 ? history[historyIndex - 1] : null;

    public void MarkSequenceStart() => sequenceStartIndex = Math.Max(0, historyIndex);

    public string? FindPrevious(Func<string, bool> matches) =>
        history.Take(Math.Max(0, historyIndex)).LastOrDefault(matches);

    public static string? NextCategory(IEnumerable<string> available, string? current)
    {
        var categories = available.Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return categories.Length == 0 ? null :
            categories[(Array.FindIndex(categories, category => StringComparer.OrdinalIgnoreCase.Equals(category, current)) + 1) % categories.Length];
    }

    public void Record(string path)
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(path, Current))
        {
            history.RemoveRange(historyIndex + 1, history.Count - historyIndex - 1);
            history.Add(path);
            historyIndex++;
        }
        ResetDeadline();
    }

    public void RecordPrevious()
    {
        if (Previous is not null)
            historyIndex--;
        ResetDeadline();
    }

    public void RecordPrevious(string path)
    {
        for (int index = historyIndex - 1; index >= 0; index--)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(history[index], path))
                continue;
            historyIndex = index;
            ResetDeadline();
            return;
        }
    }
}
