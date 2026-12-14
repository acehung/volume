[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$InnoCompiler,

    [Parameter(Mandatory)]
    [string]$VCRedistDirectory,

    [string]$Version = '1.0.0',

    [string]$WebViewInstaller
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'VolumeControlApp'
$artifacts = Join-Path $repo 'artifacts'
$release = Join-Path $artifacts 'release'
$build = Join-Path $artifacts ([guid]::NewGuid().ToString('N'))
$publish = Join-Path $build 'publish'
$framework = 'net10.0-windows10.0.19041.0'
$InnoCompiler = (Resolve-Path -LiteralPath $InnoCompiler).Path
$VCRedistDirectory = (Resolve-Path -LiteralPath $VCRedistDirectory).Path

New-Item -ItemType Directory -Path $artifacts, $release -Force | Out-Null
if (!$WebViewInstaller) {
    $WebViewInstaller = Join-Path $artifacts 'MicrosoftEdgeWebView2RuntimeInstallerX64.exe'
    Invoke-WebRequest -UseBasicParsing 'https://go.microsoft.com/fwlink/?linkid=2124701' -OutFile $WebViewInstaller
}
$WebViewInstaller = (Resolve-Path -LiteralPath $WebViewInstaller).Path
$signature = Get-AuthenticodeSignature -LiteralPath $WebViewInstaller
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|,\s*)CN=Microsoft Corporation(,|$)') {
    throw 'The WebView2 installer must carry a valid Microsoft signature.'
}

& dotnet publish (Join-Path $project 'VolumeControlApp.csproj') -f $framework -c Release `
    -p:WindowsOnly=true -p:RuntimeIdentifierOverride=win-x64 -p:WindowsAppSDKSelfContained=true `
    -p:SelfContained=true -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true `
    --artifacts-path (Join-Path $build 'dotnet') -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

foreach ($dependency in @('VolumeControlApp.exe', 'coreclr.dll', 'Microsoft.UI.Xaml.dll', 'knob3d.html', 'virtual_volume_knob.glb', 'sample.wav')) {
    if (!(Test-Path -LiteralPath (Join-Path $publish $dependency) -PathType Leaf)) {
        throw "Missing publish output $dependency."
    }
}

foreach ($dependency in @('msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $VCRedistDirectory $dependency) -PathType Leaf)) {
        throw "Missing Visual C++ redistributable file $dependency."
    }
}

& $InnoCompiler "/DAppVersion=$Version" "/DPublishDir=$publish" `
    "/DExtensionDir=$(Join-Path $project 'BrowserExtension')" "/DWebViewInstaller=$WebViewInstaller" `
    "/DVCRedistDirectory=$VCRedistDirectory" `
    "/O$release" (Join-Path $PSScriptRoot 'VolumeControlApp.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed ($LASTEXITCODE)." }

$installer = Join-Path $release 'VolumeControlApp-Setup-win-x64.exe'
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path -Leaf $installer)" | Set-Content -LiteralPath "$installer.sha256" -Encoding Ascii
Get-Item -LiteralPath $installer, "$installer.sha256"
