# Build from the x64 SDK already on this PC. No NuGet runtime pack is required.
[CmdletBinding()]
param([string]$EngineDirectory = (Join-Path $PSScriptRoot 'nano-engine'))
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'

$engine = (Resolve-Path -LiteralPath $EngineDirectory).Path
$weights = @('cohere-transcribe-2-nano.int8.onnx')
$required = $weights + @('Apache-2.0.txt','native-LICENSE.txt','managed-LICENSE.txt','tensors-LICENSE.txt','native-ThirdPartyNotices.txt','managed-ThirdPartyNotices.txt','SHA256SUMS.txt','NOTICES.txt')
foreach ($name in $required) {
    $file = Join-Path $engine $name
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or !(Get-Item -LiteralPath $file).Length) {
        throw "Missing offline component: $file. Prepare the Cohere engine before packaging."
    }
}
$hashes = @{}
foreach ($line in [IO.File]::ReadAllLines("$engine\SHA256SUMS.txt")) {
    if ($line -match '^([0-9a-fA-F]{64})  ([A-Za-z0-9_+.-]+)$') {
        $hashes.Add($Matches[2], $Matches[1])
    } elseif ($line.Trim()) { throw 'Invalid engine checksum list.' }
}
foreach ($name in $weights) {
    if (!$hashes.ContainsKey($name)) { throw "Missing checksum for $name." }
    if ($hashes[$name] -ne "74a9968c0c22901cf722f6ed9db641baa3e9023f4b00e04a88fee9fb99823524") {throw "Unexpected model"}
}
$dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
if (!$dotnet) { throw 'Install the Microsoft .NET 10 SDK for Windows x64, then reopen the terminal.' }
$root = Split-Path -Parent $dotnet.Source
$desktop = Join-Path $root 'shared\Microsoft.WindowsDesktop.App'
$versions = Get-ChildItem -LiteralPath $desktop -Directory |
    Where-Object { $_.Name -match '^10\.0\.\d+$' } | Sort-Object { [version]$_.Name } -Descending
$version = $versions | Where-Object {
    (Test-Path -LiteralPath "$root\shared\Microsoft.NETCore.App\$($_.Name)\Microsoft.DiaSymReader.Native.amd64.dll") -and
    (Test-Path -LiteralPath "$root\host\fxr\$($_.Name)\hostfxr.dll")
} | Select-Object -First 1 -ExpandProperty Name
if (!$version) { throw 'Install the .NET 10 SDK and matching Windows Desktop Runtime for Windows x64.' }

$dist = Join-Path $PSScriptRoot 'dist'
$stage = Join-Path $PSScriptRoot ('obj\package-' + [Guid]::NewGuid().ToString('N'))
$bundle = Join-Path $stage 'Scribe'
$runtime = Join-Path $bundle 'runtime'
$archive = 'Scribe-Windows-x64.zip'
$project = Join-Path $PSScriptRoot 'Scribe.csproj'
$null = New-Item -Path $dist, $bundle -ItemType Directory -Force
& $dotnet.Source publish $project -c Release -r win-x64 --self-contained false -o $bundle -p:NuGetAudit=false -p:DebugType=None -p:DebugSymbols=false -p:Copyright="Copyright (c) Scribe contributors"
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath "$bundle\Scribe.exe")) { throw 'Scribe did not publish successfully.' }

Write-Host "Bundling the .NET $version Windows x64 runtime..."
foreach ($component in 'host\fxr', 'shared\Microsoft.NETCore.App', 'shared\Microsoft.WindowsDesktop.App') {
    $target = New-Item -ItemType Directory -Force -Path "$runtime\$component"
    Copy-Item -LiteralPath "$root\$component\$version" -Destination $target.FullName -Recurse -Force
}
Copy-Item -LiteralPath "$root\LICENSE.txt", "$root\ThirdPartyNotices.txt" -Destination $runtime
$mit = Get-ChildItem "$root\sdk\*\Sdks\Microsoft.NET.Sdk.WindowsDesktop\LICENSE.TXT" |
    Sort-Object FullName -Descending | Select-Object -First 1
if (!$mit) { throw 'The Windows Desktop SDK license is missing.' }
Copy-Item -LiteralPath $mit.FullName -Destination "$runtime\MIT.txt"
@"
Scribe
Copyright (c) Scribe contributors

The bundled .NET runtime includes software under the terms in runtime\LICENSE.txt,
runtime\MIT.txt, and runtime\ThirdPartyNotices.txt. By using or distributing the
Microsoft components you agree to the applicable terms, including the Windows
SDK terms for D3DCompiler_47_cor3.dll. See https://aka.ms/dotnet-license and
https://learn.microsoft.com/legal/windows-sdk/license.

See engine\NOTICES.txt and translator-engine\NOTICES.txt for the included model licenses.

"@ | Set-Content -LiteralPath "$bundle\NOTICES.txt" -Encoding UTF8
if (Test-Path -LiteralPath "$PSScriptRoot\README.md") {
    Copy-Item -LiteralPath "$PSScriptRoot\README.md" -Destination $bundle
}
foreach($name in $required){
    if ($name -notin $weights) {Copy-Item -LiteralPath "$engine\$name" -Destination "$bundle\engine"}
}
foreach ($name in $hashes.Keys) {
    $stream = [IO.File]::OpenRead("$bundle\engine\$name")
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')
        if ($actual -ne $hashes[$name]) { throw "Incorrect offline component checksum: $name." }
    } finally { $stream.Dispose(); $sha.Dispose() }
}
& "$PSScriptRoot\Installer\Sign.ps1" -Path "$bundle\Scribe.exe"
# Compress the clean stage, never the user's sessions, logs or older builds.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($bundle, "$stage\$archive", [IO.Compression.CompressionLevel]::NoCompression, $true)
$destination = Join-Path $dist 'Scribe'
if (Test-Path -LiteralPath $destination) {
    # Keep the prior build intact in obj in case the user added local files.
    $old = Get-Item -LiteralPath $destination
    if ($old.FullName -ne $destination -or !$old.PSIsContainer -or
        (($old.Attributes -bor $old.Parent.Attributes) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected dist\Scribe to be a local build directory.'
    }
    Move-Item -LiteralPath $destination -Destination "$stage\previous"
    Write-Host "Previous build preserved in $stage\previous"
}
Move-Item -LiteralPath $bundle -Destination $destination
& "$PSScriptRoot\Installer\Build.ps1" -Payload "$stage\$archive"
Write-Host "Windows installer: $dist\ScribeSetup.exe"
