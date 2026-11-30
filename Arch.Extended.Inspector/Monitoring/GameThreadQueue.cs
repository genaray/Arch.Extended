using System.Collections.Concurrent;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="GameThreadQueue"/> class
///     lets other threads run work on the game thread: they put it in, the game thread runs it when it calls <see cref="Drain"/>, between two frames.
///     That is the only safe way to read a world while a game is running.
/// </summary>
public sealed class GameThreadQueue
{
    private readonly ConcurrentQueue<Action> _work = new();

    /// <summary>
    ///     Asks the game thread to run something, and waits for it.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="work">What to run. It runs on the game thread.</param>
    /// <param name="timeout">How long to wait for the game thread.</param>
    /// <returns>The result of <paramref name="work"/>.</returns>
    /// <exception cref="TimeoutException">If the game thread did not get to it in time.</exception>
    public async Task<T> RunAsync<T>(Func<T> work, TimeSpan timeout)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        _work.Enqueue(() =>
        {
            // A request that gave up already is not worth running.
            if (completion.Task.IsCompleted)
            {
                return;
            }

            try
            {
                completion.TrySetResult(work());
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        });

        using var timer = new CancellationTokenSource(timeout);
        using (timer.Token.Register(() => completion.TrySetException(new TimeoutException("The game did not answer in time."))))
        {
            return await completion.Task.ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Runs the work that is waiting. Call it on the game thread, once per frame.
    /// </summary>
    /// <param name="maxItems">How many pieces of work to run at most, so a flood of requests can not stall a frame.</param>
    /// <returns>How many pieces of work ran.</returns>
    public int Drain(int maxItems = 8)
    {
        var ran = 0;
        while (ran < maxItems && _work.TryDequeue(out var work))
        {
            work();
            ran++;
        }

        return ran;
    }
}
