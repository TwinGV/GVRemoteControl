namespace GVRemoteControl.Services;

/// <summary>
/// Ensures only one instance of GVRemoteControl runs per user session and signals
/// the existing instance to restore its window when a second launch occurs.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\GVRemoteControl.SingleInstance.Mutex";
    private const string ActivateEventName = @"Local\GVRemoteControl.ActivateEvent";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _registeredWait;
    private bool _ownsMutex;

    public bool TryAcquirePrimaryInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, name: MutexName, createdNew: out bool createdNew);
        _ownsMutex = createdNew;

        if (!createdNew)
        {
            SignalExistingInstance();
            return false;
        }

        _activateEvent = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: ActivateEventName);

        return true;
    }

    public void StartListening(Action onActivateRequested)
    {
        if (_activateEvent is null)
        {
            return;
        }

        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (state, timedOut) =>
            {
                if (!timedOut && state is Action callback)
                {
                    callback();
                }
            },
            onActivateRequested,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out EventWaitHandle? existing))
            {
                using (existing)
                {
                    existing.Set();
                }
            }
        }
        catch
        {
            // Ignore signaling errors if the primary process is shutting down.
        }
    }

    public void Dispose()
    {
        _registeredWait?.Unregister(null);
        _registeredWait = null;

        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                    // Ignore if already released or abandoned.
                }
            }

            _mutex.Dispose();
            _mutex = null;
        }
    }
}
