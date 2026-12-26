namespace RaycastPersonal.Services
{
    public sealed class DatabaseService
    {
        public bool Enabled { get; set; } = true;
        public string? GetSetting(string key) => key == "herdrEnabled" && !Enabled ? "false" : null;
    }

    static class FileSearchService
    {
        public static string ExpandUserPath(string path) => path;
    }

    static class AiCliLauncher
    {
        public sealed record Cli(string Id, bool Installed)
        {
            public string Command => Id;
            public string Name => Id;
        }

        public static string? Missing { get; set; }
        public static IEnumerable<Cli> Detect(bool force = false) =>
            new[] { "claude", "codex", "gemini", "agy" }.Select(id => new Cli(id, id != Missing));
    }

    static class Win32Native
    {
        public static nint FindVisibleWindowByProcessName(string name) => 1;
        public static void ForceForeground(nint hwnd) { }
    }
}

namespace System.Windows
{
    sealed class Application
    {
        public static Application Current { get; } = new();
        public Application Dispatcher => this;
        public void Invoke(Action action) => action();
    }
}
