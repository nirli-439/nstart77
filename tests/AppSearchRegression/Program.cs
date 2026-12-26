using System.IO;
using System.Text.Json;
using RaycastPersonal.Services;

// Exercise cmd.exe with a harmless pipeline in a hidden, redirected console.
var info = PowerFeaturesHelper.CommandPromptStartInfo("echo \"A & B\" | findstr /L /C:\"A & B\"");
if (info.CreateNoWindow || info.UseShellExecute ||
    info.WorkingDirectory != Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
    throw new Exception("Wrong Command Prompt launch settings");
info.CreateNoWindow = true;
info.RedirectStandardInput = info.RedirectStandardOutput = true;
using (var cmd = System.Diagnostics.Process.Start(info)!)
{
    cmd.StandardInput.WriteLine("@echo SESSION_%COMSPEC%");
    cmd.StandardInput.WriteLine("exit");
    cmd.StandardInput.Close();
    if (!cmd.WaitForExit(5000))
    {
        cmd.Kill();
        throw new Exception("Command Prompt did not finish");
    }
    var output = cmd.StandardOutput.ReadToEnd();
    if (!output.Contains("\"A & B\"") || !output.Contains("SESSION_" + Environment.GetEnvironmentVariable("COMSPEC")))
        throw new Exception("Command line quoting or interactive session failed");
}
Console.WriteLine("PASS: cmd quoting, pipe and interactive session");

// All catalog test data lives under a temporary directory. No discovered apps are launched.
var root = Directory.CreateTempSubdirectory("nstart77-apps-");
Environment.SetEnvironmentVariable("NSTART77_DATA_DIR", root.FullName);
try
{
    var db = new DatabaseService();
    var scope = root.CreateSubdirectory("Portable");
    var tools = scope.CreateSubdirectory("Tools");
    var deep = tools.CreateSubdirectory(@"a\b\c");
    db.SetSetting("appSearchScopes", JsonSerializer.Serialize(new[] { scope.FullName, scope.FullName + "\\" }));

    string AddExe(string name, DirectoryInfo folder)
    {
        var path = Path.Combine(folder.FullName, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), path);
        return path;
    }
    var portable = AddExe("RegressionPortable", tools);
    var shortcutTarget = AddExe("RegressionTarget", tools);
    AddExe("RegressionSetup", tools);
    AddExe("RegressionHelper", tools);
    AddExe("RegressionDeep", deep);
    File.SetAttributes(AddExe("RegressionHidden", tools), FileAttributes.Hidden);
    var link = Path.Combine(scope.FullName, "Regression Link.lnk");
    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
    dynamic shortcut = shell.CreateShortcut(link);
    shortcut.TargetPath = shortcutTarget;
    shortcut.Arguments = "--example";
    shortcut.Save();

    using var scanner = new AppScannerService(db);
    var apps = scanner.RefreshApps().Where(a => a.Path.StartsWith(scope.FullName, StringComparison.OrdinalIgnoreCase)).ToList();
    if (apps.Count != 2 || apps.Single(a => a.Path == portable).WorkingDirectory != tools.FullName ||
        apps.Single(a => a.Path == shortcutTarget) is not { Name: "Regression Link", Arguments: "--example" })
        throw new Exception("Unexpected portable apps: " + string.Join(", ", apps.Select(a => a.Name)));

    db.SetSetting("appDeepSearch", "true");
    if (!scanner.RefreshApps().Any(a => a.Name == "RegressionDeep"))
        throw new Exception("Deep Search did not include the nested app.");

    using var updated = new ManualResetEventSlim();
    scanner.AppsUpdated += list =>
    {
        if (list.Any(a => a.Name == "RegressionTarget") && !list.Any(a => a.Name is "Regression Link" or "RegressionPortable"))
            updated.Set();
    };
    scanner.StartWatching();
    File.Move(portable, portable + ".disabled");
    File.Delete(link);
    if (!updated.Wait(TimeSpan.FromSeconds(30)))
        throw new Exception("App list did not refresh after shortcut removal and executable rename.");
    Console.WriteLine("PASS: portable search, filters, shortcut priority, depth, and watcher refresh");
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    root.Delete(recursive: true);
}
