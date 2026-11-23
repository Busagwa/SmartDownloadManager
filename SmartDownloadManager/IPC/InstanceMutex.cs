using System.Threading;

namespace NovaDM.IPC;

public sealed class InstanceMutex : IDisposable
{
    private Mutex? _mutex;
    private bool _ownsMutex;

    private InstanceMutex(Mutex mutex, bool isPrimary)
    {
        _mutex = mutex;
        IsPrimary = isPrimary;
        _ownsMutex = isPrimary;
    }

    public bool IsPrimary { get; }

    public static InstanceMutex Acquire()
    {
        var mutex = new Mutex(initiallyOwned: true, PipeNames.MutexName, out bool createdNew);
        if (createdNew)
            return new InstanceMutex(mutex, isPrimary: true);

        bool ownsMutex = false;
        try
        {
            ownsMutex = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            ownsMutex = true;
        }

        return new InstanceMutex(mutex, ownsMutex);
    }

    public void Dispose()
    {
        Mutex? mutex = Interlocked.Exchange(ref _mutex, null);
        if (mutex is null) return;

        if (_ownsMutex)
        {
            try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }

        mutex.Dispose();
        _ownsMutex = false;
    }
}
