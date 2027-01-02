# Without a certificate the installer is built but not signed, and Windows does not install it.
param([string]$Dotnet = 'dotnet', [string]$CertificateThumbprint, [string]$TimestampUrl)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($CertificateThumbprint -and !$TimestampUrl) { throw 'Signing needs -TimestampUrl. Without a time stamp nobody can install it after the certificate expires.' }

[xml]$properties = Get-Content Directory.Build.props -Raw
$programVersion = ([string]$properties.Project.PropertyGroup.Version).Trim()
[xml]$packageManifest = Get-Content src\MetroBridge.App\Package.appxmanifest -Raw
if ($packageManifest.Package.Identity.Version -ne "$programVersion.0") { throw "Package.appxmanifest must have version $programVersion.0 like Directory.Build.props." }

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
& $Dotnet publish src\MetroBridge.App\MetroBridge.App.csproj -c Release -p:TestUsbId=false -o dist\MetroBridge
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
    $text = if ($package.license.InnerText -eq 'MIT') { (Get-Content LICENSE -Raw -Encoding UTF8) -creplace 'Copyright \(c\)[^\r\n]*', $package.copyright }
        elseif ($package.licenseUrl) { "$($package.copyright)`r`n`r`nLicense terms: $($package.licenseUrl)`r`n" }
        else { throw "$library does not say how it is licensed." }
    Set-Content ($prefix + 'LICENSE.txt') "$($library.Replace('/', ' '))`r`n$($package.projectUrl)`r`n`r`n$text" -Encoding UTF8 -NoNewline
}
& $Dotnet publish tests\MetroBridge.Tests\MetroBridge.Tests.csproj -c Release -p:TestUsbId=false -o dist\tools
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }

# The GUI smoke test uses simulated hardware, so it can run beside the automated tests.
$smokeErrors = 'dist\smoke-errors.txt'
$smoke = Start-Process dist\MetroBridge\MetroBridge.exe -ArgumentList '--smoke' -RedirectStandardError $smokeErrors -PassThru
$null = $smoke.Handle # Keeps the exit code readable after the process ends.
& dist\tools\MetroBridge.Tests.exe
$testsFailed = $LASTEXITCODE -ne 0
if (!$smoke.WaitForExit(300000)) {
    $smoke.Kill()
    throw 'GUI smoke test did not finish within five minutes.'
}
if ($testsFailed) { throw 'Tests failed.' }
if ($smoke.ExitCode -ne 0) { throw "GUI smoke test failed with exit code $($smoke.ExitCode). $(Get-Content $smokeErrors -Raw -Encoding UTF8)" }

# The installer takes the licences collected above, so it is built after the portable folder.
if (Test-Path dist\msix) { Remove-Item dist\msix -Recurse -Force }
& $Dotnet build src\MetroBridge.App\MetroBridge.App.csproj -c Release -p:Msix=true -p:TestUsbId=false
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
$built = @(Get-ChildItem dist\msix -Recurse -Filter *.msix)
if ($built.Count -ne 1) { throw "Expected one installer, found $($built.Count)." }
$installer = "dist\MetroBridge-v$programVersion-win-x64.msix"
Copy-Item $built[0].FullName $installer -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
$content = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $installer))
try {
    $names = $content.Entries.FullName
    foreach ($required in 'MetroBridge.exe', 'resources.pri', 'lang/ko-KR.json', 'lang/en-US.json', 'lang/ja-JP.json', 'licenses/MetroBridge-LICENSE.txt', 'licenses/HIDMaestro-LICENSE.txt') {
        if ($names -notcontains $required) { throw "The installer does not contain $required." }
    }
    # The portable executable looks for the Windows App SDK in bin, which the installer does not have.
    $reader = New-Object IO.StreamReader($content.GetEntry('MetroBridge.exe').Open(), [Text.Encoding]::ASCII)
    if ($reader.ReadToEnd().Contains('MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY')) { throw 'The installer contains the portable executable.' }
    $reader.Dispose()
} finally { $content.Dispose() }

if ($CertificateThumbprint) {
    $signtool = @(Get-ChildItem (Join-Path $packages 'microsoft.windows.sdk.buildtools\*\bin\*\x64\signtool.exe') | Sort-Object FullName)[-1].FullName
    & $signtool sign /fd SHA256 /sha1 $CertificateThumbprint /tr $TimestampUrl /td SHA256 $installer
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
    # Users must import a self-signed certificate before Windows accepts the installer. This is the public part only.
    $certificate = Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint"
    if ($certificate.Subject -eq $certificate.Issuer) { [IO.File]::WriteAllBytes((Join-Path $PWD 'dist\MetroBridge.cer'), $certificate.RawData) }
} else { Write-Warning "$installer is not signed, so Windows does not install it." }

# The portable ZIP also carries the documents.
$staging = 'dist\portable'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
Copy-Item dist\MetroBridge $staging -Recurse
Copy-Item README*.md, CHANGELOG*.md, LICENSE, docs, measurements $staging -Recurse
$portable = "dist\MetroBridge-v$programVersion-win-x64.zip"
if (Test-Path $portable) { Remove-Item $portable }
# CreateFromDirectory writes backslashes in Windows PowerShell, which other programs do not read as folders.
$root = (Resolve-Path $staging).Path
$archive = [IO.Compression.ZipFile]::Open((Join-Path $PWD $portable), 'Create')
try {
    foreach ($file in Get-ChildItem $root -Recurse -File) {
        $name = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, 'Optimal')
    }
} finally { $archive.Dispose() }
Remove-Item $staging -Recurse -Force
foreach ($file in $portable, $installer) {
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $PWD "$file.sha256"), "$hash  $(Split-Path $file -Leaf)`n")
    Write-Host "Built $file"
}
