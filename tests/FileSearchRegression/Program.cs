using Microsoft.Data.Sqlite;
using RaycastPersonal.Services;

// Exercise the production TSV cache and search without reading the user's files or launcher settings.
var temp = Directory.CreateTempSubdirectory("nstart77-file-search-");
Environment.SetEnvironmentVariable("NSTART77_DATA_DIR", temp.FullName);
try
{
    var db = new DatabaseService();
    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    Environment.SetEnvironmentVariable("NSTART77_SEARCH_ROOT", @"C:\Docs");
    using (var cache = File.CreateText(Path.Combine(temp.FullName, "file_index.tsv")))
    {
        void Add(string path, long time, bool folder = false) =>
            cache.WriteLine($"{(folder ? 1 : 0)}\t123\t{time}\t{path}");

        for (int i = 0; i < 100; i++) Add($@"C:\Docs\Budget draft {i}.txt", 100 + i);
        Add(@"C:\Docs\Budget", 1, true);
        Add(@"C:\DOCS\BUDGET", 1, true); // overlapping scopes
        Add(@"C:\Docs\Budget.pdf", 2);
        Add(@"C:\Docs\My Budget.xlsx", 200);
        Add(@"C:\Budget\2025\notes.txt", 300);
        Add(@"C:\Budget\2025.pdf", 250);
        Add(@"C:\Budget\2025.pdf.old", 251);
        Add(@"C:\Budget\reports.pdf", 252, true);
        Add($@"{home}\My Reports\סיכום שנתי.txt", 10);
    }

    var files = new FileSearchService(db);
    void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    var launch = files.Search("  BUDGET  ", 5);
    Check(launch.Count == 5 && launch[0].IsDirectory && launch[0].MatchKind == "exact", "Exact folder first");
    Check(launch[1].Name == "Budget.pdf" && launch[1].MatchKind == "stem", "Stem beats newer prefixes, no duplicates");
    Check(launch[2].Name == "Budget draft 99.txt" && launch[2].MatchKind == "prefix", "Newest prefix first");
    Check(files.Search("Budget.pdf", 1).Single().MatchKind == "exact", "Exact filename");
    Check(files.Search("draft budget", 1).Single().MatchKind == "contains", "Terms in any order");
    var mixed = files.Search("budget 2025");
    Check(mixed.Count == 3 && mixed[0].MatchKind == "mixed" && mixed[^1].MatchKind == "path", "Name plus parent beats ancestor only");
    Check(files.Search("Budget/2025", 1).Single().MatchKind == "mixed", "Relative forward slash path");
    Check(files.Search("\"~/My Reports/סיכום שנתי.txt\"").Single().MatchKind == "exact", "Quoted home path with spaces");
    Check(files.Search(@"%NSTART77_SEARCH_ROOT%\Budget.pdf").Single().MatchKind == "exact", "Environment expansion");
    foreach (var query in new[] { "*.PDF", ".pdf", "budget *.pdf" })
    {
        var results = files.Search(query);
        Check(results.Count == 2 && results.All(f => f.Extension == ".pdf"), $"Suffix filter {query}");
    }
    Check(files.Search("  ", 1).Single().Name == "notes.txt", "Empty query returns newest");
    Check(files.Search("budget", 0).Count == 0 && files.Search("missing").Count == 0, "Empty results");
    Check(launch[1].MatchKind == "stem", "Searches leave preceding results unchanged");
    Console.WriteLine("File search regression checks passed.");
}
finally
{
    SqliteConnection.ClearAllPools();
    temp.Delete(recursive: true);
}
