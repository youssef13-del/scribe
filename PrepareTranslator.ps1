# Build-time only. Scribe never downloads a language pack at runtime.
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot 'translator-engine'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$repo = 'https://huggingface.co/PEWTER/small100-onnx-int8/resolve/4bdedf1a5538fb66be850fd1e0f35cdee8ab60b8'
$hashes = [ordered]@{
    'encoder.onnx'   = 'F6894B88890BB324E34BDCA0D0064F3B7A85C72E50C374F33AAD582B1A7FABCD'
    'decoder.onnx'   = '4FCD300EA22E51DF57413952CFDDA64F0CB9461227082240BC225F568554D02D'
    'tokenizer.json' = '03D9E111731C2D71F39A2C2A88499743E4C251385D07F0384B4349A23BA54363'
}
function Get-TranslationDigest($path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
$checksums = foreach ($name in $hashes.Keys) {
    $path = Join-Path $dir $name
    $hash = $hashes[$name]
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-TranslationDigest $path) -ne $hash) {
        $part = "$path.part"
        & curl.exe -fsSL --retry 2 --proto '=https' --proto-redir '=https' -o $part "$repo/$name"
        if ($LASTEXITCODE -or (Get-TranslationDigest $part) -ne $hash) {
            throw "Cannot verify the offline translation component $name."
        }
        Move-Item -Force -LiteralPath $part -Destination $path
    }
    "$hash  $name"
}
Set-Content -LiteralPath "$dir\SHA256SUMS.txt" -Value $checksums -Encoding Ascii
Copy-Item -LiteralPath "$PSScriptRoot\nano-engine\Apache-2.0.txt" -Destination "$dir\Apache-2.0.txt" -Force
@"
SMaLL-100 multilingual machine translation
Original model: https://huggingface.co/alirezamsh/small100 (MIT)
Tokenizer based on https://huggingface.co/facebook/m2m100_418M (MIT)
INT8 ONNX export by PEWTER, supplied unchanged under Apache 2.0:
$repo
See Apache-2.0.txt for the conversion license.

MIT License
Copyright (c) Alireza Mohammadshahi and the SMaLL-100 contributors
Copyright (c) Facebook, Inc. and its affiliates

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
"@ | Set-Content -LiteralPath "$dir\NOTICES.txt" -Encoding UTF8
