[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [switch]$SkipTests,
    [switch]$NoRestore,
    [switch]$DisableBuildServers
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$SolutionPath = Join-Path $RepoRoot "NetPulse.sln"
$AppProjectPath = Join-Path $RepoRoot "src\NetPulse.App\NetPulse.App.csproj"
$PublishDir = Join-Path $RepoRoot "publish\win-x64"
$DistDir = Join-Path $RepoRoot "dist"
$PortableStagingDir = Join-Path $RepoRoot "publish\portable-staging"
$PortableZipPath = Join-Path $DistDir "NetPulse-Portable-$Version-win-x64.zip"
$IssPath = Join-Path $RepoRoot "installer\NetPulse.iss"

# Locate dotnet CLI
$DotnetExe = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if (-not (Test-Path $DotnetExe)) {
    $Cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($Cmd) {
        $DotnetExe = $Cmd.Source
    } else {
        throw "Could not find dotnet.exe at '$DotnetExe' or on PATH."
    }
}
Write-Host "Using dotnet: $DotnetExe" -ForegroundColor Cyan

# Avoid first-time sentinel writes under ~/.dotnet when running in restricted environments
if (-not $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE) { $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1" }
if (-not $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH) { $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = "false" }

# Locate Inno Setup 6 compiler (ISCC.exe)
$IsccCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)
$IsccExe = $IsccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $IsccExe) {
    throw "Could not find Inno Setup 6 ISCC.exe in standard locations."
}
Write-Host "Using ISCC:   $IsccExe" -ForegroundColor Cyan

$CommonBuildArgs = @("-c", "Release")
if ($NoRestore) { $CommonBuildArgs += "--no-restore" }
if ($DisableBuildServers) { $CommonBuildArgs += @("--disable-build-servers", "-m:1") }

# Step 1: Run tests in Release mode
if (-not $SkipTests) {
    Write-Host "`n[1/4] Running tests (Release)..." -ForegroundColor Yellow
    & $DotnetExe test $SolutionPath @CommonBuildArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test failed with exit code $LASTEXITCODE."
    }
} else {
    Write-Host "`n[1/4] Skipping tests (-SkipTests specified)." -ForegroundColor DarkYellow
}

# Step 2: Publish win-x64 Release build
Write-Host "`n[2/4] Publishing NetPulse.App (Release, win-x64, framework-dependent)..." -ForegroundColor Yellow
if (Test-Path $PublishDir) {
    Remove-Item -Path $PublishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null

& $DotnetExe publish $AppProjectPath `
    @CommonBuildArgs `
    -r win-x64 `
    --self-contained false `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

# Step 3: Create Portable ZIP with portable.flag
Write-Host "`n[3/4] Creating portable archive..." -ForegroundColor Yellow
if (-not (Test-Path $DistDir)) {
    New-Item -ItemType Directory -Path $DistDir -Force | Out-Null
}
if (Test-Path $PortableStagingDir) {
    Remove-Item -Path $PortableStagingDir -Recurse -Force
}
New-Item -ItemType Directory -Path $PortableStagingDir -Force | Out-Null
Copy-Item -Path (Join-Path $PublishDir "*") -Destination $PortableStagingDir -Recurse -Force
Set-Content -Path (Join-Path $PortableStagingDir "portable.flag") -Value "portable" -Encoding UTF8

if (Test-Path $PortableZipPath) {
    Remove-Item -Path $PortableZipPath -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $PortableStagingDir,
    $PortableZipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)
Remove-Item -Path $PortableStagingDir -Recurse -Force
Write-Host "Created portable package: $PortableZipPath" -ForegroundColor Green

# Step 4: Compile Inno Setup installer
Write-Host "`n[4/4] Compiling Windows Installer..." -ForegroundColor Yellow
& $IsccExe "/DMyAppVersion=$Version" $IssPath
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE."
}

$InstallerPath = Join-Path $DistDir "NetPulseSetup-$Version.exe"
Write-Host "`nBuild complete!" -ForegroundColor Green
Write-Host "  Installer: $InstallerPath"
Write-Host "  Portable:  $PortableZipPath"
