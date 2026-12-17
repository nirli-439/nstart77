using System.Reflection;
using System.Windows.Threading;
using RaycastPersonal.Services;

// Installs the real native hook, without generating any desktop input.
internal static class NativeSmoke
{
    [STAThread]
    private static void Main()
    {
        var uiDispatcher = Dispatcher.CurrentDispatcher;
        var service = new WinKeyInterceptorService(new DatabaseService());
        try
        {
            service.Start();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var hook = (nint)typeof(WinKeyInterceptorService).GetField("_hookId", flags)!.GetValue(service)!;
            var dispatcher = (Dispatcher)typeof(WinKeyInterceptorService).GetField("_hookDispatcher", flags)!.GetValue(service)!;
            if (hook == 0 || dispatcher == uiDispatcher) throw new Exception("Native hook was not installed on a dedicated thread");
            var ping = Task.Run(() => dispatcher.Invoke(() => Environment.CurrentManagedThreadId));
            if (!ping.Wait(TimeSpan.FromSeconds(2)) || ping.Result == Environment.CurrentManagedThreadId)
                throw new Exception("Native hook message loop stalled while UI was occupied");
            Console.WriteLine("PASS: real Windows keyboard hook installed on an independent, responsive thread");
        }
        finally { service.Dispose(); }
        Console.WriteLine("PASS: native hook shut down cleanly");
    }
}
