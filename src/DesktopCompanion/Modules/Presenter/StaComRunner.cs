using System.Collections.Concurrent;

namespace DesktopCompanion.Modules.Presenter;

/// <summary>
/// Runs late-bound COM and UI Automation calls on a single dedicated STA background thread
/// with per-call timeouts so WPF rendering never blocks and COM apartments stay consistent.
/// </summary>
internal sealed class StaComRunner : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new(boundedCapacity: 16);
    private readonly Thread _thread;
    private volatile bool _disposed;

    public StaComRunner(string name = "DesktopCompanion.StaCom")
    {
        _thread = new Thread(ThreadLoop)
        {
            Name = name,
            IsBackground = true
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public Task<T?> RunAsync<T>(Func<T?> work, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_disposed || _queue.IsAddingCompleted)
        {
            return Task.FromResult<T?>(default);
        }

        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool enqueued = false;

        try
        {
            enqueued = _queue.TryAdd(() =>
            {
                if (tcs.Task.IsCompleted)
                {
                    return;
                }

                try
                {
                    tcs.TrySetResult(work());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
        }
        catch (InvalidOperationException)
        {
            return Task.FromResult<T?>(default);
        }

        if (!enqueued)
        {
            return Task.FromResult<T?>(default);
        }

        if (timeout > TimeSpan.Zero)
        {
            _ = tcs.Task.WaitAsync(timeout).ContinueWith(
                t =>
                {
                    if (t.IsFaulted && t.Exception?.InnerException is TimeoutException)
                    {
                        tcs.TrySetResult(default);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return tcs.Task;
    }

    public void Post(Action work)
    {
        if (_disposed || _queue.IsAddingCompleted)
        {
            return;
        }

        try
        {
            _queue.TryAdd(work);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ThreadLoop()
    {
        foreach (Action item in _queue.GetConsumingEnumerable())
        {
            try
            {
                item();
            }
            catch
            {
                // Work items manage their own TaskCompletionSource or safe fallback.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.CompleteAdding();
        try
        {
            _thread.Join(TimeSpan.FromMilliseconds(400));
        }
        catch
        {
        }

        _queue.Dispose();
    }
}
