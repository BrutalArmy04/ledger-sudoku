using LedgerSudoku.Api.Caching;
using LedgerSudoku.Tests.PuzzleBank;
using Xunit;

namespace LedgerSudoku.Tests.Caching;

public sealed class SingleFlightCacheTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly TestTimeProvider _clock = new(Now);
    private int _loads;

    [Fact]
    public async Task ManyKeys_StayBoundedAndDropTheOldest()
    {
        SingleFlightCache<int, string> cache = CreateCache(maxEntries: 3);

        for (int key = 0; key < 50; key++)
        {
            await cache.GetOrLoadAsync(key, Load("value"), CancellationToken.None);
            Assert.True(cache.Count <= 3);
        }

        Assert.Equal(50, _loads);
        await cache.GetOrLoadAsync(49, Load("value"), CancellationToken.None);
        Assert.Equal(50, _loads);
        await cache.GetOrLoadAsync(0, Load("value"), CancellationToken.None);
        Assert.Equal(51, _loads);
    }

    [Fact]
    public async Task RemoveDuringLoad_NextCallerLoadsAgain()
    {
        SingleFlightCache<int, string> cache = CreateCache();
        var staleLoad = new TaskCompletionSource<CacheResult<string>>();

        Task<string> stale = cache.GetOrLoadAsync(1, _ => staleLoad.Task, CancellationToken.None);
        cache.Remove(1);
        string fresh = await cache.GetOrLoadAsync(1, Load("fresh"), CancellationToken.None);
        staleLoad.SetResult(new("stale", Now.AddMinutes(1)));

        Assert.Equal("fresh", fresh);
        Assert.Equal("stale", await stale);
        Assert.Equal("fresh", await cache.GetOrLoadAsync(1, Load("unused"), CancellationToken.None));
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task FailedLoad_ReachesEveryWaiterAndIsNotCached()
    {
        SingleFlightCache<int, string> cache = CreateCache();
        var failing = new TaskCompletionSource<CacheResult<string>>();

        Task<string> first = cache.GetOrLoadAsync(1, _ => failing.Task, CancellationToken.None);
        Task<string> second = cache.GetOrLoadAsync(1, Load("unused"), CancellationToken.None);
        failing.SetException(new InvalidOperationException("failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        Assert.Equal(0, cache.Count);
        Assert.Equal("ok", await cache.GetOrLoadAsync(1, Load("ok"), CancellationToken.None));
    }

    [Fact]
    public async Task HostStopping_CancelsTheLoad()
    {
        using var stopping = new CancellationTokenSource();
        var cache = new SingleFlightCache<int, string>(_clock, 10, TimeSpan.FromMinutes(1), stopping.Token);

        Task<string> pending = cache.GetOrLoadAsync(
            1,
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new("never", Now);
            },
            CancellationToken.None);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, cache.Count);
    }

    private SingleFlightCache<int, string> CreateCache(int maxEntries = 10) =>
        new(_clock, maxEntries, TimeSpan.FromMinutes(1), CancellationToken.None);

    private Func<CancellationToken, Task<CacheResult<string>>> Load(string value) => _ =>
    {
        _loads++;
        return Task.FromResult(new CacheResult<string>(value, Now.AddMinutes(1)));
    };
}
