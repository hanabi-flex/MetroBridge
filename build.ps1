param([string]$Dotnet = 'dotnet')

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

# HIDMaestro is not on NuGet, so its official release is unpacked into dist.
$dependency = 'dist\hidmaestro'
$version = 'v2.4.2'
$archive = Join-Path $dependency "HIDMaestro-$version.zip"
$archiveHash = '3AD70C8E93A8984EB340FAAB3CBC72549432971CB8677B9C5EAE5FAA51A15F36'
if (!(Test-Path (Join-Path $dependency 'HIDMaestro.Core.dll'))) {
    New-Item -ItemType Directory -Force $dependency | Out-Null
    if (!(Test-Path $archive) -or (Get-FileHash $archive -Algorithm SHA256).Hash -ne $archiveHash) {
        Invoke-WebRequest "https://github.com/hifihedgehog/HIDMaestro/releases/download/$version/HIDMaestro-$version.zip" -OutFile $archive -UseBasicParsing
    }
    if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne $archiveHash) { throw "$archive does not match the expected SHA-256." }
    Expand-Archive -LiteralPath $archive -DestinationPath $dependency -Force
}

# The app carries .NET and the Windows App SDK. The test and diagnostic tool needs the .NET 10 runtime.
& $Dotnet publish src\MetroBridge.App\MetroBridge.App.csproj -c Release -o dist\MetroBridge
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
& $Dotnet publish tests\MetroBridge.Tests\MetroBridge.Tests.csproj -c Release -o dist\tools
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }

# The GUI smoke test uses simulated hardware, so it can run beside the automated tests.
$smoke = Start-Process dist\MetroBridge\MetroBridge.exe -ArgumentList '--smoke' -PassThru
$null = $smoke.Handle # Keeps the exit code readable after the process ends.
& dist\tools\MetroBridge.Tests.exe
$testsFailed = $LASTEXITCODE -ne 0
$smoke.WaitForExit()
if ($testsFailed) { throw 'Tests failed.' }
if ($smoke.ExitCode -ne 0) { throw 'GUI smoke test failed.' }
Write-Host 'Built dist\MetroBridge\MetroBridge.exe'
