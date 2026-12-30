param([Parameter(Mandatory=$true)][string]$Path)
$ErrorActionPreference='Stop'
if(!$env:SCRIBE_SIGNING_THUMBPRINT){return}
if($env:SCRIBE_SIGNING_THUMBPRINT -notmatch '^[a-fA-F0-9]{40}$'){throw 'Invalid signing certificate thumbprint.'}
$tool=Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1
if(!$tool){throw 'Install Windows SDK signing tools.'}
& $tool.FullName sign /sha1 $env:SCRIBE_SIGNING_THUMBPRINT /fd SHA256 $Path
if($LASTEXITCODE){throw 'Signature failed.'}
& $tool.FullName verify /pa $Path
if($LASTEXITCODE){throw 'Signature verification failed.'}
