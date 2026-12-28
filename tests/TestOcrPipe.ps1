#requires -Version 5.1
# Compile the actual production transport with a deterministic synthetic worker.
[CmdletBinding()]
param([ValidateSet('all','x86','x64')][string]$Platform='all')
Set-StrictMode -Version 2
$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$files='OcrWorker','OcrTrace','OcrLayout','Diagnostics','HealthMonitor','StoragePaths','IdleMemory','LogStorage' |
    ForEach-Object { Join-Path $src "$_.cs" }
$test=Join-Path $PSScriptRoot 'TestOcrPipe.cs'
$targets=if($Platform -ne 'all'){$Platform}elseif([Environment]::Is64BitOperatingSystem){'x64','x86'}else{'x86'}
foreach($arch in $targets){
    $framework=if($arch -eq 'x64'){'Framework64'}else{'Framework'}
    $compiler=Join-Path $env:windir "Microsoft.NET\$framework\v4.0.30319\csc.exe"
    $stage=Join-Path $PSScriptRoot ('pipe-'+[Guid]::NewGuid().ToString('N'))
    $oldTemp=$env:TEMP
    $oldTmp=$env:TMP
    New-Item -ItemType Directory -Path $stage | Out-Null
    try{
        $env:TEMP=$env:TMP=$stage
        $exe=Join-Path $stage 'OcrPipeTest.exe'
        & $compiler /nologo /codepage:65001 /optimize+ /target:exe "/platform:$arch" "/out:$exe" $files $test
        if($LASTEXITCODE){throw "$arch compile failed"}
        & $exe
        if($LASTEXITCODE){throw "$arch OCR test failure"}
        # Wait for inherited handles to close after the last parent exits.
        for($i=0;$i -lt 40;$i++){
            $busy=Get-Process -Name OcrPipeTest -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $exe}
            if(!$busy){break}
            Start-Sleep -Milliseconds 50
        }
    } finally{
        $env:TEMP=$oldTemp
        $env:TMP=$oldTmp
        $resolved=(Resolve-Path -LiteralPath $stage).Path
        if($resolved -ne $stage -or (Split-Path -Parent $resolved) -ne $PSScriptRoot -or
            ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            @(Get-ChildItem -LiteralPath $resolved -Force -Recurse -Attributes ReparsePoint).Count){
            throw "Unexpected test directory $stage"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
