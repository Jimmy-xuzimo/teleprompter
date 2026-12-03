[CmdletBinding()]
param(
    [string]$Dotnet = "dotnet",
    [string]$InnoCompiler,
    [string]$WebView2OfflineInstaller,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot "artifacts"),
    [switch]$NoRestore
)
$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = "false"

function Invoke-Tool([string]$Binary, [string[]]$Arguments) {
    & $Binary @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Binary exited with code $LASTEXITCODE." }
}

Push-Location $PSScriptRoot
try {
    $app = Join-Path $PSScriptRoot "App\Teleprompter.csproj"
    $tests = Join-Path $PSScriptRoot "Tests\Tests.csproj"
    $target = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
    $stage = Join-Path $PSScriptRoot ("artifacts\stage-" + [guid]::NewGuid().ToString("N"))
    $publish = (New-Item -ItemType Directory -Force (Join-Path $stage "program")).FullName
    $version = ([xml](Get-Content -LiteralPath $app -Raw)).Project.PropertyGroup.Version
    $stem = "Teleprompter-$version-win-x64"
    $packageCache = $env:NUGET_PACKAGES
    if (!$packageCache) { $packageCache = (Invoke-Tool $Dotnet @("nuget", "locals", "global-packages", "--list") -split ": ", 2)[1].Trim() }

    if (!$NoRestore) {
        Invoke-Tool $Dotnet @("restore", $app, "-r", "win-x64", "--locked-mode")
        Invoke-Tool $Dotnet @("restore", $tests, "-r", "win-x64", "--locked-mode")
    }
    $testOutput = Join-Path $stage "tests"
    Invoke-Tool $Dotnet @("build", $tests, "-c", "Release", "-r", "win-x64", "--no-restore", "--disable-build-servers", "-o", $testOutput)
    $testAssembly = Join-Path $testOutput "Tests.dll"
    Invoke-Tool $Dotnet @($testAssembly)
    Invoke-Tool $Dotnet @("publish", $app, "-c", "Release", "-r", "win-x64", "--self-contained", "--no-restore", "--disable-build-servers", "-o", $publish, "-p:DebugType=None", "-p:DebugSymbols=false")
    foreach ($document in "LICENSE", "README.md", "THIRD-PARTY.md") {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $document) -Destination $publish
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "Licenses") -Destination $publish -Recurse
    $licenseDir = Join-Path $publish "Licenses"
    Copy-Item -LiteralPath (Join-Path $packageCache "microsoft.web.webview2\1.0.4370.26\LICENSE.txt") -Destination (Join-Path $licenseDir "WebView2-SDK.txt")
    foreach ($runtime in @(
        @{Name = "microsoft.netcore.app.runtime.win-x64"; Label = "DotNet"},
        @{Name = "microsoft.windowsdesktop.app.runtime.win-x64"; Label = "WindowsDesktop"}
    )) {
        $assetsFile = Join-Path $PSScriptRoot "App\obj\project.assets.json"
        $assets = Get-Content -LiteralPath $assetsFile -Raw | ConvertFrom-Json -AsHashtable
        $runtimePackage = $assets.project.frameworks.Values | ForEach-Object { $_.downloadDependencies } |
            Where-Object { $_.name -eq $runtime.Name } | Select-Object -First 1
        if ($runtimePackage) {
            $runtimeVersion = [regex]::Match($runtimePackage.version, '\d+\.\d+\.\d+').Value
            $runtimePath = Join-Path $packageCache ($runtime.Name + "\" + $runtimeVersion)
        } else {
            $runtimePath = Get-ChildItem -LiteralPath (Join-Path $packageCache $runtime.Name) -Directory |
                Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
        }
        Get-ChildItem -LiteralPath $runtimePath -File | Where-Object { $_.Name -match '^(license|third[-_ ]*party[-_ ]*notices)' } |
            ForEach-Object {
                $name = $runtime.Label + "-" + $_.BaseName + ".txt"
                Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $licenseDir $name)
            }
    }

    if ($InnoCompiler) {
        Invoke-Tool $InnoCompiler @("/Qp", "/DVersionLabel=$version", "/DPublishDir=$publish", "/DDestination=$target", (Join-Path $PSScriptRoot "Packaging\Teleprompter.iss"))
    }
    $portable = Join-Path $target "$stem-portable.zip"
    New-Item -ItemType File -Path (Join-Path $publish "portable.flag") | Out-Null
    Invoke-Tool "tar.exe" @("-a", "-cf", $portable, "-C", $publish, ".")
    if ($WebView2OfflineInstaller) {
        $sig = Get-AuthenticodeSignature -LiteralPath $WebView2OfflineInstaller
        if ($sig.Status -ne "Valid" -or $sig.SignerCertificate.Subject -notmatch "Microsoft Corporation") {
            throw "The WebView2 offline installer must carry a valid Microsoft signature."
        }
        Copy-Item -LiteralPath $WebView2OfflineInstaller -Destination (Join-Path $target "MicrosoftEdgeWebView2RuntimeInstallerX64.exe")
    }
    $source = Join-Path $target "Teleprompter-$version-source.zip"
    Invoke-Tool "tar.exe" @("-a", "-cf", $source, "--exclude=bin", "--exclude=obj", "--exclude=.vs", "-C", $PSScriptRoot,
        "App", "Tests", "Packaging", "Licenses", ".gitignore", "global.json", "README.md", "THIRD-PARTY.md", "LICENSE", "Build.ps1")
    Get-ChildItem -LiteralPath $target -File | Where-Object { $_.Name -eq "MicrosoftEdgeWebView2RuntimeInstallerX64.exe" -or $_.Name -like "Teleprompter-$version-*" } |
        Sort-Object Name | ForEach-Object { "{0}  {1}" -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name } |
        Set-Content -LiteralPath (Join-Path $target "SHA256SUMS.txt") -Encoding ascii
}
finally { Pop-Location }
