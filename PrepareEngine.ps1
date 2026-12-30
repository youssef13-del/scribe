# Build-time only. Use verified local files when rebuilding without a network.
$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot 'nano-engine'
New-Item $dir -ItemType Directory -Force | Out-Null
function Get-AssetHash($path) {
    $sha=[Security.Cryptography.SHA256]::Create()
    $stream=[IO.File]::OpenRead($path)
    try {return @{Hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}}
    finally {$sha.Dispose();$stream.Dispose()}
}
function Get-VerifiedAsset($name,$url,$hash) {
    $path=Join-Path $dir $name
    if(!(Test-Path $path)){
        $local=Join-Path "$env:USERPROFILE\Downloads" $name
        if((Test-Path -LiteralPath $local -PathType Leaf) -and (Get-AssetHash $local).Hash -eq $hash){Copy-Item -LiteralPath $local -Destination $path}
        else {
            & curl.exe -fsSL --retry 2 --proto '=https' -o "$path.part" $url
            if($LASTEXITCODE -or (Get-AssetHash "$path.part").Hash -ne $hash){throw "Cannot verify $name"}
            Move-Item "$path.part" $path
        }
    }
    if((Get-AssetHash $path).Hash -ne $hash){throw "Incorrect checksum for $name"}
}
$model='cohere-transcribe-2-nano.int8.onnx'
$repo='https://huggingface.co/gn64/cohere-transcribe-2-nano-onnx-int8/resolve/d8df1420ce818b73c4c422eed4074c93d58f7c46'
Get-VerifiedAsset $model "$repo/$model" '74a9968c0c22901cf722f6ed9db641baa3e9023f4b00e04a88fee9fb99823524'
$base='https://www.nuget.org/api/v2/package/Microsoft.ML.OnnxRuntime'
Get-VerifiedAsset 'microsoft.ml.onnxruntime.1.24.4.nupkg' "$base/1.24.4" '4B978D5065B85E7004B6C6F60CA494BD978FBE6836CBF0A0B52D82B61AB99638'
Get-VerifiedAsset 'microsoft.ml.onnxruntime.managed.1.24.4.nupkg' "$base.Managed/1.24.4" '95CC5D366E876BCC9C39E87AF277278AA3DF56108FB572C884BF21F6B9E22182'
Get-VerifiedAsset 'system.numerics.tensors.9.0.0.nupkg' 'https://www.nuget.org/api/v2/package/System.Numerics.Tensors/9.0.0' 'B750243C36002A62B28B1AC5D3FBC284AD340BA1494CC36ACA110611A0B1F959'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead("$dir\system.numerics.tensors.9.0.0.nupkg")
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('lib/net9.0/System.Numerics.Tensors.dll'),"$dir\System.Numerics.Tensors.dll",$true)
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('LICENSE.TXT'),"$dir\tensors-LICENSE.txt",$true)
} finally {$zip.Dispose()}
foreach($kind in 'native','managed'){
    $suffix=if($kind -eq 'native'){''}else{'.managed'}
    $zip=[IO.Compression.ZipFile]::OpenRead("$dir\microsoft.ml.onnxruntime$suffix.1.24.4.nupkg")
    try {
        foreach($entry in $zip.Entries){
            $name=switch -Regex ($entry.FullName) {
                '^runtimes/win-x64/native/onnxruntime(_providers_shared)?\.dll$|^lib/net8.0/Microsoft.ML.OnnxRuntime.dll$' {$entry.Name}
                '^LICENSE(\.txt)?$' {"$kind-LICENSE.txt"}
                '^ThirdPartyNotices.txt$' {"$kind-ThirdPartyNotices.txt"}
            }
            if($name){[IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$dir\$name",$true)}
        }
    }finally{$zip.Dispose()}
}
$apache=[IO.File]::ReadAllLines("$dir\native-ThirdPartyNotices.txt")[212..412]
if($apache[0].Trim() -ne 'Apache License' -or $apache[-1].Trim() -ne 'limitations under the License.'){throw 'Missing Apache license'}
[IO.File]::WriteAllLines("$dir\Apache-2.0.txt",$apache)
@"
Cohere Labs Transcribe 2 Nano, Apache License 2.0
https://huggingface.co/CohereLabs/cohere-transcribe-2.0-nano
INT8 quantized ONNX conversion by gn64, supplied unchanged.
$repo
Microsoft ONNX Runtime 1.24.4 CPU. See accompanying license and third-party notices.
"@ | Set-Content "$dir\NOTICES.txt"
"$( (Get-AssetHash "$dir\$model").Hash )  $model" | Set-Content "$dir\SHA256SUMS.txt" -Encoding ascii
