# Compare plain-text exports of the same clip against a hand-checked transcript.
param([string]$Reference,[string]$Before,[string]$After,[switch]$SelfTest)
$ErrorActionPreference='Stop'
function Select-Transcript([string]$title) {
    Add-Type -AssemblyName System.Windows.Forms
    $dialog=New-Object System.Windows.Forms.OpenFileDialog
    try {
        $dialog.Title=$title
        $dialog.Filter='Plain text (*.txt)|*.txt'
        if ($dialog.ShowDialog() -ne 'OK') {throw 'Comparison cancelled.'}
        return $dialog.FileName
    } finally { $dialog.Dispose() }
}
function Read-TranscriptText([string]$path) {
    return [IO.File]::ReadAllText((Resolve-Path -LiteralPath $path).Path)
}
Add-Type -TypeDefinition @"
using System;
using System.Text.RegularExpressions;
public static class ScribeWordScore {
    static string[] Words(string text) {
        return Regex.Replace(text.Normalize().ToLowerInvariant().Replace("\u2019","").Replace("'",""),
            @"[^\p{L}\p{M}\p{N}]+"," ").Split(new char[]{' '},StringSplitOptions.RemoveEmptyEntries);
    }
    public static double ErrorRate(string reference,string transcript) {
        string[] a=Words(reference), b=Words(transcript);
        if(a.Length==0) throw new ArgumentException("The reference needs at least one word.");
        int[] row=new int[b.Length+1];
        for(int j=0;j<=b.Length;j++) row[j]=j;
        for(int i=1;i<=a.Length;i++) {
            int diagonal=row[0]; row[0]=i;
            for(int j=1;j<=b.Length;j++) {
                int up=row[j];
                row[j]=Math.Min(diagonal+(a[i-1]==b[j-1]?0:1),1+Math.Min(up,row[j-1]));
                diagonal=up;
            }
        }
        return 100.0*row[b.Length]/a.Length;
    }
}
"@
if($SelfTest) {
    if([ScribeWordScore]::ErrorRate('One two three four','one three four') -ne 25 -or
       [ScribeWordScore]::ErrorRate('One two','One three') -ne 50 -or
       [ScribeWordScore]::ErrorRate('One two','One two three') -ne 50 -or
       [ScribeWordScore]::ErrorRate('Hello, World!','hello world') -ne 0){throw 'Score check failed.'}
    'Word error rate checks passed.'
    return
}
if(!$Reference){$Reference=Select-Transcript 'Choose the corrected reference transcript'}
if(!$Before){$Before=Select-Transcript 'Choose the Baseline TXT export'}
if(!$After){$After=Select-Transcript 'Choose the Candidate TXT export'}
$truth=Read-TranscriptText $Reference
$a=[ScribeWordScore]::ErrorRate($truth,(Read-TranscriptText $Before))
$b=[ScribeWordScore]::ErrorRate($truth,(Read-TranscriptText $After))
$result="Word error rate (lower is better)"+[Environment]::NewLine+('Baseline    {0:F2}%' -f $a)+[Environment]::NewLine+('Candidate    {0:F2}%' -f $b)
$result
if(!$PSBoundParameters.ContainsKey('Reference')){
    [void][System.Windows.Forms.MessageBox]::Show($result,'Scribe comparison')
}
