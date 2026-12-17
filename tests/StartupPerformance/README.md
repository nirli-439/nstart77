Run on Windows:

```powershell
dotnet run --project tests/StartupPerformance/StartupPerformance.csproj -c Release
```

This measures discovery against the normal local app catalog, saves the app's optional catalog cache, and verifies that a new scanner restores the same searchable app IDs. It also verifies that overlapping refresh requests share one scan and cached search stays available while it runs. It does not launch any discovered apps.

Measured before the change: initial catalog discovery took 2637.8 ms for 192 apps. With the persisted catalog, a new scanner loaded those 192 apps in 11.3 ms; reading the search snapshot during refresh took 0.1 ms. These are catalog timings, not complete application startup times.
