[CmdletBinding()]
param(
    [ValidateSet('x64','x86')][string]$Platform='x64',
    [string]$MsiPath,
    [string]$LegacyDirectory,
    [string]$OutputPath
)
Set-StrictMode -Version 2
$ErrorActionPreference='Stop'
. "$PSScriptRoot\Legacy.ps1"
. "$PSScriptRoot\Setup.ps1"
$Platform=$Platform.ToLowerInvariant()
if (!$MsiPath) {
    $app=if ($Platform -eq 'x86') { 'DefuSnap-x86.exe' } else { 'DefuSnap.exe' }
    $v=(Get-Item -LiteralPath "$PSScriptRoot\..\dist\$app").VersionInfo
    $MsiPath="$PSScriptRoot\..\dist\DefuSnap-$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)-$Platform.msi"
}
$msi=(Get-Item -LiteralPath $MsiPath).FullName
if (!$OutputPath) { $OutputPath=Join-Path ([IO.Path]::GetDirectoryName($msi)) ([IO.Path]::GetFileNameWithoutExtension($msi)+'-Setup.exe') }
$published=[ordered]@{
    'DefuSnap-1.0.1-x64.msi'='143FA9E59BB404176C6EB34C68DC9D6C7BDDF2408B8DB8C2B8329AAE2A65268A'
    'DefuSnap-1.1.0-x64.msi'='2DE020675C3C5EE58E20E6094B717CE152369AEFB2863651C55A8C5B080B1939'
    'DefuSnap-1.1.0-x86.msi'='7F8318DC300E001D26E810A1F2CFE20EB0075897E091C4EC5CEE6835E5EE6F5B'
}
$cache=Join-Path ([IO.Path]::GetTempPath()) ('DefuBuild-'+[Guid]::NewGuid().ToString('N'))
try {
    $legacy=@()
    foreach ($name in $published.Keys) {
        if (!$name.EndsWith("-$Platform.msi")) { continue }
        if ($LegacyDirectory) {
            $path=(Get-Item -LiteralPath (Join-Path $LegacyDirectory $name)).FullName
        } else {
            [void][IO.Directory]::CreateDirectory($cache)
            $path=Join-Path $cache $name
            $version=$name.Split('-')[1]
            Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/a1010779477/DefuSnap/releases/download/v$version/$name" -OutFile $path
        }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $published[$name]) { throw "Checksum mismatch for $name" }
        $legacy+=$path
    }
    New-DefuSetup $Platform $msi $legacy $OutputPath
} finally {
    if (Test-Path -LiteralPath $cache) { Remove-Item -LiteralPath $cache -Recurse -Force }
}
