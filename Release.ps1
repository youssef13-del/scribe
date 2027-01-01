# Developer-only build. Never called by the installed app or installer.
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& .\PrepareEngine.ps1
& .\PrepareTranslator.ps1
& .\Package.ps1
$test=Join-Path $PSScriptRoot ('obj\verify-'+[guid]::NewGuid().ToString('N'))
$app=Join-Path $test 'app'
$exerciseUpgrade=$env:GITHUB_ACTIONS -eq 'true' -and $env:SCRIBE_HOSTED_CHECK -eq 'github-hosted'
if ($exerciseUpgrade) {
    $app=Join-Path $env:LOCALAPPDATA 'Programs\Scribe'
    if (Test-Path -LiteralPath $app) { throw 'Expected a clean Windows runner.' }
}
$checks=New-Item -ItemType Directory -Force "$test\checks"
Set-Content -LiteralPath "$checks\require-engine" -Value 'Check the packaged runtime and model.'
$p=Start-Process .\dist\ScribeSetup.exe -ArgumentList ('--test-extract "'+$app+'"') -WindowStyle Hidden -Wait -PassThru
if ($p.ExitCode) {throw 'Installer extraction failed.'}
if ($exerciseUpgrade) {
    $p=Start-Process .\dist\ScribeSetup.exe -ArgumentList '--update' -WindowStyle Hidden -Wait -PassThru
    if ($p.ExitCode) {throw "Windows upgrade failed: $($p.ExitCode)"}
    $registration=Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ScribeRecorder_6356EE49'
    if ($registration.InstallLocation -ne $app -or $registration.DisplayVersion -ne '1.1.5') {throw 'Scribe registration mismatch.'}
    Write-Host 'PASS Windows in-place upgrade and registration'
}
if($env:SCRIBE_TEST_WAV){Copy-Item -LiteralPath $env:SCRIBE_TEST_WAV -Destination "$checks\test-speech.wav"}
$p=Start-Process "$app\Scribe.exe" -ArgumentList ('--self-test "'+$checks+'"') -WindowStyle Hidden -Wait -PassThru
Get-Content "$checks\tests.log"
if ($p.ExitCode) {
    Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$p.StartTime} -ErrorAction SilentlyContinue |
        Where-Object {$_.Message -match 'Scribe.exe'} | Select-Object -First 3 -ExpandProperty Message
    throw "Application checks failed with exit code $($p.ExitCode)."
}
if (!(Select-String -LiteralPath "$checks\tests.log" -SimpleMatch 'PASS local model inference')) {throw 'Model initialization did not complete.'}
Copy-Item .\dist\ScribeSetup.exe .\dist\Scribe-1.1.5-Offline-Setup.exe
Write-Host 'Verified installer in dist\Scribe-1.1.5-Offline-Setup.exe'
