param([Parameter(Mandatory=$true)][string]$Payload)
$ErrorActionPreference='Stop'
$bundle=Resolve-Path -LiteralPath $Payload
$root=Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $stage=New-Item -ItemType Directory -Force (Join-Path $root ('obj\setup-'+[guid]::NewGuid().ToString('N')))
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead($bundle)
    try {
        $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $files=@($zip.Entries | Where-Object {$_.Name} | ForEach-Object {
            $path=$_.FullName.Replace('/','\')
            if (!$path.StartsWith('Scribe\',[StringComparison]::Ordinal)) {throw "Unexpected package root: $path"}
            $relative=$path.Substring(7)
            if ($relative -match '(^|\\)\.{1,2}(\\|$)|[:\r\n]|^\\|\\\\' -or
                $relative -in 'Uninstall.exe','.scribe-6356ee49' -or !$seen.Add($relative)) {
                throw "Unsafe or duplicate installer entry: $relative"
            }
            $relative
        })
        foreach ($name in 'cohere-transcribe-2-nano.int8.onnx','Apache-2.0.txt','NOTICES.txt','SHA256SUMS.txt') {
            if ($files -notcontains "engine\$name") { throw "Missing engine\$name" }
        }
        foreach ($name in 'encoder.onnx','decoder.onnx','tokenizer.json','SHA256SUMS.txt','NOTICES.txt','Apache-2.0.txt') {
            if ($files -notcontains "translator-engine\$name") { throw "Missing translator-engine\$name" }
        }
        foreach ($lib in "Scribe.exe","Scribe.dll","Scribe.deps.json","Scribe.runtimeconfig.json",
            "Microsoft.ML.OnnxRuntime.dll","onnxruntime.dll","System.Numerics.Tensors.dll",
            "NAudio.Wasapi.dll","NAudio.Core.dll","Recognition\refine.py","docs\NAudio.txt","docs\Studio.md"){
            if ($files -notcontains $lib){throw "Missing $lib"}
        }
        [IO.File]::WriteAllLines("$stage\files.txt",[string[]]$files)
    } finally { $zip.Dispose() }
    $flags=@('/nologo','/optimize+','/codepage:65001','/target:winexe','/platform:x64','/win32icon:Scribe.ico','/win32manifest:app.manifest',
        '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.IO.Compression.dll','/r:Microsoft.CSharp.dll',"/resource:$stage\files.txt,files")
    & $compiler @flags /define:UNINSTALL "/out:$stage\Uninstall.exe" Installer\Setup.cs
    if ($LASTEXITCODE) {throw 'Uninstaller compilation failed.'}
    & "$PSScriptRoot\Sign.ps1" -Path "$stage\Uninstall.exe"
    # Keep the large archive out of csc's managed resources. A fixed offset also
    # permits signing after assembly without including the signature in the ZIP.
    $payloadOffset = 4MB
    $inputStream = [IO.File]::OpenRead($bundle)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        [IO.File]::WriteAllLines("$stage\payload.txt",[string[]]@(
            "$payloadOffset", "$($inputStream.Length)", [Convert]::ToBase64String($sha.ComputeHash($inputStream))
        ))
    } finally { $inputStream.Dispose(); $sha.Dispose() }
    $setup = Join-Path $stage 'ScribeSetup.exe'
    & $compiler @flags "/resource:$stage\payload.txt,payload" "/resource:$stage\Uninstall.exe,remove" "/out:$setup" Installer\Setup.cs
    if ($LASTEXITCODE) {throw 'Installer compilation failed.'}
    $outputStream = [IO.File]::OpenWrite($setup)
    try {
        if ($outputStream.Length -gt $payloadOffset) { throw 'Installer stub exceeds the archive offset.' }
        $outputStream.Position = $payloadOffset
        $inputStream = [IO.File]::OpenRead($bundle)
        try { $inputStream.CopyTo($outputStream) } finally { $inputStream.Dispose() }
    } finally { $outputStream.Dispose() }
    & "$PSScriptRoot\Sign.ps1" -Path $setup
    $destination = Join-Path $root 'dist\ScribeSetup.exe'
    if ([IO.File]::Exists($destination)) {
        [IO.File]::Replace($setup, $destination, "$stage\previous-$([guid]::NewGuid()).exe")
    } else { [IO.File]::Move($setup, $destination) }
    Get-Item dist\ScribeSetup.exe | Select-Object FullName,Length
} finally { Pop-Location }
