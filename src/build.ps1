param([string]$Destination = (Join-Path $PSScriptRoot '..\dist\DefuSnap.exe'))
$ErrorActionPreference = 'Stop'
$Destination = [System.IO.Path]::GetFullPath($Destination)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Destination)) | Out-Null
$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$temp = Join-Path $PSScriptRoot ('build-' + [guid]::NewGuid().ToString('N'))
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
    & $csc /nologo /codepage:65001 /optimize+ /unsafe+ /platform:x64 /target:winexe "/win32manifest:$manifest" "/win32icon:$icon" "/out:$Destination" $sources
    if ($LASTEXITCODE) {throw "Build failed"}
} finally {
    if ((Split-Path -Parent (Resolve-Path -LiteralPath $temp).Path) -eq $PSScriptRoot) {
        Remove-Item -LiteralPath $temp -Force -Recurse
    }
}
