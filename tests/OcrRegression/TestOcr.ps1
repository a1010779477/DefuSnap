#requires -Version 5.1
# Run the real CPU reader on synthetic cells. No snapshots, user profile or clipboard.
[CmdletBinding()]
param([ValidateSet('all','x64','x86')][string]$Platform='all')

$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$archs=if($Platform -ne 'all'){$Platform}elseif([Environment]::Is64BitOperatingSystem){'x64','x86'}else{'x86'}
$sources='LocalOrt.cs','TextEngine.cs','OcrCells.cs','OcrSymbols.cs','OcrLayout.cs','IdleMemory.cs' | ForEach-Object {Join-Path $root "src\$_"}
foreach($arch in $archs){
    $stage=Join-Path $PSScriptRoot ('ocr-run-'+[guid]::NewGuid().ToString('N'))
    $framework=if($arch -eq 'x86'){'Framework'}else{'Framework64'}
    $compiler=Join-Path $env:windir "Microsoft.NET\$framework\v4.0.30319\csc.exe"
    $models=Join-Path $root 'ocr'
    $native=if($arch -eq 'x86'){Join-Path $models 'x86'}else{$models}
    $exe=Join-Path $stage 'TestOcr.exe'
    New-Item -ItemType Directory -Path $stage | Out-Null
    try{
        foreach($name in 'det.onnx','rec.onnx','keys.txt'){
            Copy-Item -LiteralPath (Join-Path $models $name) -Destination $stage
        }
        foreach($name in 'onnxruntime.dll','onnxruntime_providers_shared.dll'){
            Copy-Item -LiteralPath (Join-Path $native $name) -Destination $stage
        }
        & $compiler /nologo /codepage:65001 /unsafe+ /optimize+ /target:exe "/platform:$arch" "/out:$exe" $sources "$PSScriptRoot\TestOcr.cs"
        if($LASTEXITCODE){throw "OCR $arch compile failed"}
        & $exe
        if($LASTEXITCODE){throw "OCR $arch checks failed"}
    }finally{
        $path=(Resolve-Path -LiteralPath $stage).Path
        if ($path -cne $stage -or (Split-Path -Parent $path) -cne $PSScriptRoot -or
            ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            @(Get-ChildItem -LiteralPath $path -Recurse -Force -Attributes ReparsePoint).Count) {
            throw "Unexpected location. Scratch folder kept at $stage"
        }
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
