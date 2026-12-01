using ChatServe.Api.Messaging;

namespace ChatServe.Api.Tests;

public class KeyedLockTests
{
    [Fact]
    public async Task Same_key_runs_one_at_a_time_different_keys_in_parallel()
    {
        var locks = new KeyedLock();
        Task<IDisposable> waiting;

        using (await locks.AcquireAsync("customer-1", default))
        {
            waiting = locks.AcquireAsync("customer-1", default);
            Assert.False(waiting.IsCompleted);

            using var other = await locks.AcquireAsync("customer-2", default).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(waiting.IsCompleted);
        }

        using var next = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
