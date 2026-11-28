using System.Drawing;
using System.Threading;
using iCmd.UI;

namespace iCmd;

internal static class Program
{
    private const string MutexName = @"Local\iCmd.SingleInstance";
    private const string ActivateEventName = @"Local\iCmd.Activate";

    [STAThread]
    private static void Main()
    {
        var mutex = new Mutex(true, MutexName, out var createdNew);
        var ownsMutex = createdNew;

        if (!createdNew)
        {
            try
            {
                ownsMutex = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                ownsMutex = true;
            }
        }

        if (!ownsMutex)
        {
            SignalExistingInstance();
            mutex.Dispose();
            return;
        }

        using (mutex)
        {
            using var activateEvent = new EventWaitHandle(
                false,
                EventResetMode.AutoReset,
                ActivateEventName);

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetDefaultFont(new Font("Segoe UI", 9F));

            using var context = new TrayAppContext(activateEvent);
            Application.Run(context);
        }
    }

    private static void SignalExistingInstance()
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                existing.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(100);
            }
            catch
            {
                return;
            }
        }
    }
}
