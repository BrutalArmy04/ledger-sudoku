namespace LedgerSudoku.Api.Caching;

public readonly record struct CacheResult<TValue>(TValue Value, DateTimeOffset ExpiresAtUtc);

// Bounded in-memory cache where concurrent misses for one key share a single load.
// Loads do not use the caller's cancellation token, so a caller that leaves cannot fail the others.
public sealed class SingleFlightCache<TKey, TValue>(
    TimeProvider timeProvider,
    int maxEntries,
    TimeSpan loadTimeout,
    CancellationToken stoppingToken)
    where TKey : notnull
{
    private readonly object _gate = new();
    private readonly Dictionary<TKey, Entry> _entries = [];
    private long _nextSequence;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public Task<TValue> GetOrLoadAsync(
        TKey key,
        Func<CancellationToken, Task<CacheResult<TValue>>> load,
        CancellationToken ct)
    {
        Entry? entry;
        bool startLoad = false;

        lock (_gate)
        {
            // A null expiry means the load is still running, so callers join it.
            if (!_entries.TryGetValue(key, out entry) || entry.ExpiresAtUtc <= timeProvider.GetUtcNow())
            {
                _entries.Remove(key);
                if (_entries.Count >= maxEntries)
                {
                    _entries.Remove(_entries.MinBy(pair => pair.Value.Sequence).Key);
                }

                entry = new Entry(_nextSequence++);
                _entries.Add(key, entry);
                startLoad = true;
            }
        }

        if (startLoad)
        {
            _ = RunLoadAsync(key, entry, load);
        }

        return entry.Completion.Task.WaitAsync(ct);
    }

    public void Remove(TKey key)
    {
        lock (_gate)
        {
            _entries.Remove(key);
        }
    }

    private async Task RunLoadAsync(
        TKey key,
        Entry entry,
        Func<CancellationToken, Task<CacheResult<TValue>>> load)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            cts.CancelAfter(loadTimeout);

            CacheResult<TValue> result = await load(cts.Token).ConfigureAwait(false);
            lock (_gate)
            {
                entry.ExpiresAtUtc = result.ExpiresAtUtc;
            }

            entry.Completion.SetResult(result.Value);
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out Entry? current) && ReferenceEquals(current, entry))
                {
                    _entries.Remove(key);
                }
            }

            entry.Completion.SetException(ex);

            // Reading the exception marks it as observed when every caller has already left.
            _ = entry.Completion.Task.Exception;
        }
    }

    private sealed class Entry(long sequence)
    {
        public long Sequence { get; } = sequence;

        public DateTimeOffset? ExpiresAtUtc { get; set; }

        public TaskCompletionSource<TValue> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
