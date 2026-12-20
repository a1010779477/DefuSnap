[CmdletBinding()]
param(
    [string]$Destination,
    [ValidateSet('x64','x86')][string]$Platform = 'x64'
)
$ErrorActionPreference = 'Stop'
$Platform = $Platform.ToLowerInvariant()
if (!$Destination) {
    $name = if ($Platform -eq 'x86') { 'DefuSnap-x86.exe' } else { 'DefuSnap.exe' }
    $Destination = Join-Path $PSScriptRoot "..\dist\$name"
}
$Destination = [System.IO.Path]::GetFullPath($Destination)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Destination)) | Out-Null
$framework = if ($Platform -eq 'x86' -or ![Environment]::Is64BitOperatingSystem) { 'Framework' } else { 'Framework64' }
$csc = Join-Path $env:windir "Microsoft.NET\$framework\v4.0.30319\csc.exe"
$wpf=Join-Path (Split-Path -Parent $csc) 'WPF'
$uia=@('UIAutomationClient','UIAutomationTypes','WindowsBase') | ForEach-Object { "/reference:$wpf\$_.dll" }
$outDir = [IO.Path]::GetDirectoryName($Destination)
$temp = Join-Path $outDir ('build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $icon = Join-Path $temp 'camera.ico'
    $gen = Join-Path $temp 'brand.exe'
    & $csc /nologo /codepage:65001 /define:ICONBUILD "/out:$gen" (Join-Path $PSScriptRoot 'Brand.cs')
    if ($LASTEXITCODE) {throw "Icon build failed"}
    & $gen $icon
    if ($LASTEXITCODE) {throw "Icon generation failed"}
    $sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File).FullName
    $manifest = Join-Path $PSScriptRoot 'DefuSnap.manifest'
    # Share the models. Pack only the selected architecture's native runtime
    # and legal notices. Official runtime builds are pinned by DLL checksum.
    $models = Join-Path $PSScriptRoot '..\ocr'
    $native = $models
    if ($Platform -eq 'x86') {
        $native = Join-Path $models 'x86'
        $identity = 'processorArchitecture="amd64"'
        $xml = [IO.File]::ReadAllText($manifest)
        if (!$xml.Contains($identity)) { throw 'Unexpected Win32 manifest identity' }
        $manifest = Join-Path $temp 'DefuSnap-x86.manifest'
        [IO.File]::WriteAllText($manifest, $xml.Replace($identity,'processorArchitecture="x86"'), [Text.UTF8Encoding]::new($false))
        # Microsoft.ML.OnnxRuntime 1.22.1, runtimes/win-x86/native.
        $expected = @{
            'onnxruntime.dll'='9BCA9F2FA4204438E2D7105A9B13FF4EDFB9293BDE3066867001BA3B27B73491'
            'onnxruntime_providers_shared.dll'='AA5930D41C07B407D5C65EE2CDDED89AC15DEE98E014AFCD548D64A4E1C08C7F'
        }
    } else {
        # PyPI onnxruntime 1.32.0 cp312-cp312-win_amd64, onnxruntime/capi.
        $expected = @{
            'onnxruntime.dll'='443C0065FCDBA17618DDEF05050308F4B471893C5C7DA0337D6957C9073AD8A7'
            'onnxruntime_providers_shared.dll'='B7CE00A1246473401B9B7FED2816852C1F9ECD70F2E68A136761C40D6523B712'
        }
    }
    $bundle=@()
    $index=@()
    foreach ($name in @('onnxruntime.dll','onnxruntime_providers_shared.dll','det.onnx','rec.onnx','keys.txt','NOTICE.txt','license-paddle.txt','license-ort.txt','ThirdPartyNotices.txt')) {
        $folder=if ($expected.ContainsKey($name) -or $name -in 'license-ort.txt','ThirdPartyNotices.txt') { $native } else { $models }
        $source=Join-Path $folder $name
        $sum=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
        if ($expected.ContainsKey($name) -and $expected[$name] -ne $sum) { throw "Unexpected $Platform OCR binary: $name" }
        $index+=($name+'|'+$sum)
        $packed=Join-Path $temp "$name.bin"
        $inputStream=[IO.File]::OpenRead($source)
        try {
            $outputStream=[IO.File]::Create($packed)
            try {
                $zip=[IO.Compression.DeflateStream]::new($outputStream,[IO.Compression.CompressionLevel]::Optimal)
                try { $inputStream.CopyTo($zip) } finally { $zip.Dispose() }
            } finally { $outputStream.Dispose() }
        } finally { $inputStream.Dispose() }
        $bundle+="/resource:$packed,Defu.$name"
    }
    [IO.File]::WriteAllLines("$temp\models.txt",[string[]]$index,[Text.Encoding]::ASCII)
    $author = Join-Path $PSScriptRoot 'Author.jpg'
    & $csc @uia /nologo /codepage:65001 "/resource:$author,Defu.Author.jpg" "/resource:$temp\models.txt,Defu.models" @bundle /optimize+ /unsafe+ /reference:System.Security.dll "/platform:$Platform" /target:winexe "/win32manifest:$manifest" "/win32icon:$icon" "/out:$Destination" $sources
    if ($LASTEXITCODE) {throw "Build failed"}
} finally {
    if ((Split-Path -Parent (Resolve-Path -LiteralPath $temp).Path) -eq $outDir -and [IO.Path]::GetFileName($temp) -match '^build-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $temp -Force -Recurse
    }
}
