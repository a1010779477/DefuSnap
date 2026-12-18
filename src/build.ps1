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
    if ($Platform -eq 'x86') {
        # Match the main Win32 identity with the PE, keeping dependency wildcards.
        $identity = 'processorArchitecture="amd64"'
        $xml = [IO.File]::ReadAllText($manifest)
        if (!$xml.Contains($identity)) { throw 'Unexpected manifest identity' }
        $manifest = Join-Path $temp 'DefuSnap-x86.manifest'
        [IO.File]::WriteAllText($manifest, $xml.Replace($identity,'processorArchitecture="x86"'), [Text.UTF8Encoding]::new($false))
    }
    & $csc /nologo /codepage:65001 /optimize+ /unsafe+ "/platform:$Platform" /target:winexe "/win32manifest:$manifest" "/win32icon:$icon" "/out:$Destination" $sources
    if ($LASTEXITCODE) {throw "Build failed"}
} finally {
    if ((Split-Path -Parent (Resolve-Path -LiteralPath $temp).Path) -eq $PSScriptRoot) {
        Remove-Item -LiteralPath $temp -Force -Recurse
    }
}
