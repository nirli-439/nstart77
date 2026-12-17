using System.Diagnostics;
using RaycastPersonal.Services;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var db = new DatabaseService();
        var timer = Stopwatch.StartNew();
        using var scanner = new AppScannerService(db);
        var apps = scanner.GetApps();
        Console.WriteLine($"Initial app catalog: {timer.Elapsed.TotalMilliseconds:F1} ms, {apps.Count} apps");
        timer.Restart();
        var games = scanner.DiscoverGames();
        Console.WriteLine($"Game discovery: {timer.Elapsed.TotalMilliseconds:F1} ms, {games.Count} games");
        timer.Restart();
        using var reopened = new AppScannerService(db);
        var cached = reopened.GetApps();
        Console.WriteLine($"Catalog after process restart: {timer.Elapsed.TotalMilliseconds:F1} ms, {cached.Count} apps");
        if (!apps.Select(a => a.Id).SequenceEqual(cached.Select(a => a.Id)))
            throw new Exception("Persisted catalog changed searchable app identities");
        var first = reopened.RefreshAppsAsync();
        var second = reopened.RefreshAppsAsync();
        if (!ReferenceEquals(first, second)) throw new Exception("Concurrent startup scans were not shared");
        timer.Restart();
        var snapshot = reopened.GetCachedApps();
        Console.WriteLine($"Search snapshot during refresh: {timer.Elapsed.TotalMilliseconds:F1} ms, {snapshot.Count} apps");
        first.GetAwaiter().GetResult();
        Console.WriteLine("PASS: concurrent refreshes share a scan and cached search remains available");
    }
}
