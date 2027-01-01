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
# Publishing keeps old files, so the previous folder is removed. Renaming it first fails as a whole while the app is running.
$old = 'dist\MetroBridge.old'
if (Test-Path $old) { Remove-Item $old -Recurse -Force }
if (Test-Path dist\MetroBridge) {
    try { Rename-Item dist\MetroBridge MetroBridge.old } catch { throw "dist\MetroBridge is in use. Close MetroBridge and try again. $_" }
    Remove-Item $old -Recurse -Force
}
& $Dotnet publish src\MetroBridge.App\MetroBridge.App.csproj -c Release -o dist\MetroBridge
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
# The program folder is what users receive, so it needs the licences of the packages in it.
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$libraries = (Get-Content dist\MetroBridge\bin\MetroBridge.deps.json -Raw | ConvertFrom-Json).libraries.PSObject.Properties.Name
foreach ($library in $libraries -replace '^runtimepack\.', '') {
    $folder = Join-Path $packages $library.ToLowerInvariant()
    if (!(Test-Path $folder)) { continue }
    $prefix = Join-Path dist\MetroBridge\licenses ($library.Split('/')[0] + '-')
    $files = @(Get-ChildItem $folder -File | Where-Object Name -Match '^(license|notice|third-?party-?notices)(\.(txt|rtf|md))?$')
    foreach ($file in $files) { Copy-Item $file.FullName ($prefix + $file.BaseName + $(if ($file.Extension) { $file.Extension } else { '.txt' })) }
    if ($files.BaseName -contains 'license') { continue }
    # Some packages only name their licence in the package description.
    $package = ([xml](Get-Content (Join-Path $folder *.nuspec) -Raw -Encoding UTF8)).package.metadata
    $text = if ($package.license.InnerText -eq 'MIT') { (Get-Content LICENSE -Raw -Encoding UTF8) -replace 'Copyright[^\r\n]*', $package.copyright }
        elseif ($package.licenseUrl) { "$($package.copyright)`r`n`r`nLicense terms: $($package.licenseUrl)`r`n" }
        else { throw "$library does not say how it is licensed." }
    Set-Content ($prefix + 'LICENSE.txt') "$($library.Replace('/', ' '))`r`n$($package.projectUrl)`r`n`r`n$text" -Encoding UTF8 -NoNewline
}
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
