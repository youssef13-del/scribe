# Developer-only build. Never called by the installed app or installer.
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& .\PrepareEngine.ps1
& .\PrepareTranslator.ps1
& .\Package.ps1
$test=Join-Path $PSScriptRoot ('obj\verify-'+[guid]::NewGuid().ToString('N'))
$app=Join-Path $test 'app'
$checks=New-Item -ItemType Directory -Force "$test\checks"
Set-Content -LiteralPath "$checks\require-engine" -Value 'Check the packaged runtime and model.'
$p=Start-Process .\dist\ScribeSetup.exe -ArgumentList ('--test-extract "'+$app+'"') -WindowStyle Hidden -Wait -PassThru
if ($p.ExitCode) {throw 'Installer extraction failed.'}
if($env:SCRIBE_TEST_WAV){Copy-Item -LiteralPath $env:SCRIBE_TEST_WAV -Destination "$checks\test-speech.wav"}
$p=Start-Process "$app\Scribe.exe" -ArgumentList ('--self-test "'+$checks+'"') -WindowStyle Hidden -Wait -PassThru
Get-Content "$checks\tests.log"
if ($p.ExitCode) {
    Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$p.StartTime} -ErrorAction SilentlyContinue |
        Where-Object {$_.Message -match 'Scribe.exe'} | Select-Object -First 3 -ExpandProperty Message
    throw "Application checks failed with exit code $($p.ExitCode)."
}
if (!(Select-String -LiteralPath "$checks\tests.log" -SimpleMatch 'PASS local model inference')) {throw 'Model initialization did not complete.'}
Copy-Item .\dist\ScribeSetup.exe .\dist\Scribe-1.1.1-Offline-Setup.exe
Write-Host 'Verified installer in dist\Scribe-1.1.1-Offline-Setup.exe'
