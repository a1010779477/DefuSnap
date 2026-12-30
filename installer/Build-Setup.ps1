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
# Fail before downloading any legacy payload if the input is from the wrong channel.
$current=Get-DefuPackageInfo $msi
$builtVersion=$current.ProductVersion
$family=if ($Platform -eq 'x86') { '{4A5695BE-4D16-4BEF-BA72-19AF4CE25DFF}' } else { '{6B5C281C-0D03-4FE8-8EA2-66BA6D7713D4}' }
$trialFamily=if ($Platform -eq 'x86') { '{E2B53C83-5B7D-4BD6-A574-42ED215B635C}' } else { '{8764BA15-E185-4AE1-878C-5222C632429B}' }
$preview=$current.UpgradeCode -eq $trialFamily -and $builtVersion -eq '2.1.0'
if ($builtVersion -eq '2.7.0') {
    $trialFamily=if ($Platform -eq 'x86') { '{11643BC5-CDEB-4724-A3E4-9DEB28C9E427}' } else { '{B4D71661-47D2-45AE-B6F9-88208F93E6A5}' }
    $preview=$current.UpgradeCode -eq $trialFamily
} elseif ($builtVersion -eq '2.6.0') {
    $trialFamily=if ($Platform -eq 'x86') { '{01CC2F1D-A48E-4409-B35E-46FD72789097}' } else { '{209620C1-2DBA-4AA5-93CF-5E86443130A3}' }
    $preview=$current.UpgradeCode -eq $trialFamily
} elseif ($builtVersion -eq '2.5.0') {
    $trialFamily=if ($Platform -eq 'x86') { '{E184AB08-7231-4B53-9540-52B3FEC72B59}' } else { '{B625CAA1-812B-4FF3-B181-4DA3EFED6657}' }
    $preview=$current.UpgradeCode -eq $trialFamily
} elseif ($builtVersion -in '2.3.0','2.4.0') {
    $trialFamily=if ($Platform -eq 'x86') { '{CD50AAA6-CD4E-409B-8C73-41760D851306}' } else { '{546E39E0-1993-4434-B397-992F87A592DA}' }
    $preview=$current.UpgradeCode -eq $trialFamily
}
if (!$preview -and ($current.UpgradeCode -ne $family -or [version]$builtVersion -lt [version]'2.0.0')) {
    throw "请选择与 $Platform 匹配的 MSI。"
}
$guide=Get-Item -LiteralPath "$PSScriptRoot\..\src\Guide.txt"
$notes=Get-Item -LiteralPath "$PSScriptRoot\..\docs\一得截图工具-$builtVersion-更新内容介绍.txt"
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
        if ($preview) { break }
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
    # Copy both documents verbatim, including their encoding and line endings.
    $folder=Split-Path -Parent $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    Copy-Item -LiteralPath $guide.FullName -Destination (Join-Path $folder "一得截图工具-$builtVersion-使用说明书.txt") -Force
    $dest=Join-Path $folder $notes.Name
    if ($notes.FullName -ne $dest) { Copy-Item -LiteralPath $notes.FullName -Destination $dest -Force }
} finally {
    if (Test-Path -LiteralPath $cache) {
        $dir=Get-Item -LiteralPath $cache
        if ($dir.Parent.FullName -eq [IO.Path]::GetDirectoryName($cache) -and $dir.Name -match '^DefuBuild-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $dir.FullName -Recurse -Force
        }
    }
}
