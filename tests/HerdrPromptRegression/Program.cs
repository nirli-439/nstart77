using System.Text.Json;
using RaycastPersonal.Services;

// dotnet run --project tests/HerdrPromptRegression
// The child only records the arguments it received. It never launches a program.
const string marker = "NSTART77_FAKE_HERDR_LOG";
if (Environment.GetEnvironmentVariable(marker) is { } log)
{
    if (args is ["ls"])
    {
        Console.WriteLine("""{"spaces":[]}""");
        return 0;
    }
    if (args is not ["do", "space.new", _]) return 1;
    File.AppendAllText(log, JsonSerializer.Serialize(args) + Environment.NewLine);
    return 0;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// Fail closed if a real installation could be selected or if run via dotnet <dll>.
Environment.SetEnvironmentVariable("PATH", AppContext.BaseDirectory);
var fake = Path.Combine(AppContext.BaseDirectory, "herdr-app.exe");
Check(string.Equals(Environment.ProcessPath, fake, StringComparison.OrdinalIgnoreCase)
    && HerdrService.AppExe() == fake && HerdrService.IsRunning(), "Run the Windows test apphost only");

var folder = Directory.CreateTempSubdirectory("Herdr test & space ").FullName;
var capture = Path.Combine(folder, "calls.jsonl");
Environment.SetEnvironmentVariable(marker, capture);
try
{
    const string name = "UI \"review\" & בדיקה";
    const string prompt = "--help \"quoted\" 'text' & | ; < > %PATH% $(1+1)\r\nשלום 😀 C:\\demo folder\\";
    var db = new DatabaseService();
    var service = new HerdrService(db);
    int hidden = 0;
    Task<(bool Ok, string Message)> Launch(string agent, string? text = prompt, string? path = null) =>
        service.NewSpaceAsync(name, path ?? folder, agent, text, () => hidden++);

    string[] agents = ["claude", "codex", "gemini", "agy"];
    foreach (var agent in agents)
    {
        var result = await Launch(agent);
        Check(result.Ok, $"{agent} failed: {result.Message}");
    }
    Check((await Launch("agy", "   ")).Ok, "Empty Antigravity session rejected");
    Check((await Launch("none", null)).Ok, "Empty shell rejected");
    Check(!(await Launch("none")).Ok, "Prompt accepted for shell");
    Check(!(await Launch("cmd.exe")).Ok, "Unknown agent accepted");
    Check(!(await Launch("codex", path: Path.Combine(folder, "missing"))).Ok, "Missing folder accepted");
    AiCliLauncher.Missing = "gemini";
    Check(!(await Launch("gemini")).Ok, "Missing CLI accepted");
    db.Enabled = false;
    Check(!(await Launch("agy")).Ok, "Disabled integration accepted");

    var calls = File.ReadAllLines(capture);
    Check(calls.Length == agents.Length + 2 && hidden == calls.Length, "Unexpected launches or hides");
    for (int i = 0; i < calls.Length; i++)
    {
        var argv = JsonSerializer.Deserialize<string[]>(calls[i])!;
        using var doc = JsonDocument.Parse(argv[2]);
        var payload = doc.RootElement;
        Check(payload.GetProperty("name").GetString() == name && payload.GetProperty("folder").GetString() == folder
            && payload.GetProperty("machine").GetString() == "" && payload.GetProperty("focus").GetBoolean(), "Wrong target");
        if (i == agents.Length + 1)
        {
            Check(!payload.TryGetProperty("argv", out _) && !payload.TryGetProperty("task", out _), "Shell received arguments");
            continue;
        }
        var command = payload.GetProperty("argv").Deserialize<string[]>()!;
        if (i == agents.Length)
        {
            Check(command.SequenceEqual(["agy"]) && !payload.TryGetProperty("task", out _),
                "Empty Antigravity session received a prompt flag");
            continue;
        }
        if (agents[i] == "agy")
        {
            Check(command.SequenceEqual(["agy", "-i", prompt]), "Antigravity needs one interactive prompt argument");
            Check(!payload.TryGetProperty("task", out _), "Herdr would append the prompt a second time");
            continue;
        }
        Check(command.SequenceEqual([agents[i]]), "Wrong agent command");
        Check(payload.GetProperty("task").GetString() == prompt, "Prompt changed in transit");
    }
    Console.WriteLine("PASS: 4 agent prompts, empty Antigravity session, empty shell, 5 rejected requests. Fake Herdr only.");
    return 0;
}
finally
{
    File.Delete(capture);
    Directory.Delete(folder);
}
