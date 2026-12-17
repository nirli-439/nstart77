Run on Windows with the .NET 8 desktop runtime:

```powershell
dotnet run --project tests/KeyboardCaptureRegression -c Release
dotnet run --project tests/KeyboardCaptureRegression -c Release -p:NativeSmoke=true
```

The default checks replay key events through the production handler with a fake native boundary. No desktop keystrokes or user settings are changed. Image checks use a synthetic desktop with a popup and negative monitor coordinates.

The native smoke check installs and removes the actual Windows keyboard hook, verifying that its message loop responds independently of the main thread. It sends no keyboard input.
