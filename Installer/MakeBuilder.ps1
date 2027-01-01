$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$root=Split-Path $PSScriptRoot
Set-Location $root
Add-Type -AssemblyName System.IO.Compression.FileSystem
$build=Join-Path $root ('obj\builder-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -Type Directory -Force "$build\src\Installer","$root\dist"
Copy-Item *.cs,*.csproj,*.xaml,*.ico,Angel.tones,PrepareTranslator.ps1,app.manifest,README.md,PrepareEngine.ps1,Package.ps1,Release.ps1 -Destination "$build\src"
Copy-Item Artwork,Capture,Gallery,Library,Recognition,Studio,Tests,docs -Recurse -Destination "$build\src"
Copy-Item Installer\Build.ps1,Installer\Setup.cs,Installer\Sign.ps1 -Destination "$build\src\Installer"
[IO.Compression.ZipFile]::CreateFromDirectory("$build\src","$build\source.zip")
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /optimize+ /win32icon:Scribe.ico /r:System.IO.Compression.dll "/resource:$build\source.zip,source" /out:dist\Scribe-Local-Builder.exe Installer\LocalBuild.cs
if($LASTEXITCODE){throw 'Builder compilation failed.'}
& .\dist\Scribe-Local-Builder.exe --check
if($LASTEXITCODE){throw 'Builder extraction failed.'}
