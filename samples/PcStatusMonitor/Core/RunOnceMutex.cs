namespace PcStatusMonitor;

public static class RunOnceMutex
{
    public static int Run(string name, Func<int> execute, Func<int> onBusy)
    {
        using var mutex = new Mutex(false, name);
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
            return onBusy();

        try { return execute(); }
        finally { mutex.ReleaseMutex(); }
    }
}