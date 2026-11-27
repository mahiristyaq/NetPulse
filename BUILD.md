# Building & Packaging NetPulse

This guide covers building **NetPulse**, running the **xUnit** test suite, publishing standalone binaries, and creating a Windows installer with **Inno Setup**.

---

## Prerequisites

- **OS:** Windows 10/11 (x64 or ARM64)
- **.NET SDK:** [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`8.0.x` or newer)
  - Verify installation:
    ```powershell
    dotnet --version
    ```
- **Optional (for Installer):** [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`iscc.exe` on `PATH` or installed in default location)

---

## 1. Restore & Build

From the repository root (`NetPulse/`):

```powershell
dotnet restore NetPulse.sln
dotnet build NetPulse.sln -c Release
```

To run the WPF application directly in Debug or Release:

```powershell
dotnet run --project src/NetPulse.App/NetPulse.App.csproj -c Release
```

---

## 2. Run Unit Tests

`NetPulse.Tests` targets `net8.0` and tests `NetPulse.Core` (`SpeedFormatter`, `NetworkMonitorService`, `SqliteHistoryRepository`, and `SettingsService`) without requiring a UI session:

```powershell
dotnet test tests/NetPulse.Tests/NetPulse.Tests.csproj -c Release --verbosity normal
```

---

## 3. Publish Binaries

### Framework-Dependent (Smaller, requires .NET 8 Desktop Runtime on target PC)
```powershell
dotnet publish src/NetPulse.App/NetPulse.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -o artifacts/publish/win-x64-fdd
```

### Self-Contained Single-File (Recommended for Portable & Installer)
```powershell
dotnet publish src/NetPulse.App/NetPulse.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -o artifacts/publish/win-x64-sc
```

For **Portable Mode** distribution, create an empty `portable.flag` file inside the published output folder before zipping:

```powershell
New-Item -Path artifacts/publish/win-x64-sc/portable.flag -ItemType File -Force
Compress-Archive -Path artifacts/publish/win-x64-sc/* -DestinationPath artifacts/NetPulse-Portable-win-x64.zip -Force
```

---

## 4. Build Windows Installer (Inno Setup)

Once `artifacts/publish/win-x64-sc` is built, compile an Inno Setup script (`installer/NetPulse.iss`) using `iscc.exe`:

```powershell
iscc installer/NetPulse.iss
```

### Example `NetPulse.iss` Configuration
If creating or customizing `installer/NetPulse.iss`:
- Point `Source: "..\artifacts\publish\win-x64-sc\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs`
- Do **not** include `portable.flag` in the installed `{app}` directory so installed copies use `%LocalAppData%\NetPulse\` by default.
- Optionally add a `[Tasks]` entry for launching on Windows startup or creating a Start Menu shortcut (`{autoprograms}\NetPulse\NetPulse.lnk`).
