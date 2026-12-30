# Build-time helpers only. All MSI files are embedded, so setup works offline.
function Get-DefuPackageInfo([string]$Path) {
    $installer=$db=$view=$row=$summary=$null
    try {
        $installer=New-Object -ComObject WindowsInstaller.Installer
        $db=$installer.OpenDatabase($Path,0)
        $summary=$db.SummaryInformation(0)
        $result=@{Template=$summary.Property(7)}
        $view=$db.OpenView('SELECT %Property%, %Value% FROM %Property%'.Replace([char]'%',[char]96))
        [void]$view.Execute()
        while ($null -ne ($row=$view.Fetch())) {
            $result[$row.StringData(1)]=$row.StringData(2)
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($row)
            $row=$null
        }
        [void]$view.Close()
        $result
    } finally {
        foreach ($item in @($row,$view,$summary,$db,$installer)) {
            if ($null -ne $item) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($item) }
        }
    }
}

function New-DefuSetup {
    param([string]$Platform,[string]$Msi,[string[]]$Legacy,[string]$OutputPath)
    $src=Join-Path $PSScriptRoot '..\src'
    $target=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    if ([IO.Path]::GetExtension($target) -ine '.exe') { throw 'Expected an .exe destination' }
    $parent=[IO.Path]::GetDirectoryName($target)
    $stage=Join-Path $parent ('setup-'+[Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    try {
        $arch=if ($Platform -eq 'x86') { 'Intel' } else { 'x64' }
        $current=Get-DefuPackageInfo $Msi
        $version=$current.ProductVersion
        if ($version -notmatch '^\d+\.\d+\.\d+$' -or [version]$version -lt [version]'1.1.1') { throw 'Invalid setup version' }
        $resources=@()
        $lines=@()
        foreach ($file in (@($Msi)+$Legacy)) {
            $info=Get-DefuPackageInfo $file
            if ($info.Template.Split(';')[0] -ne $arch -or $info.UpgradeCode -ne $current.UpgradeCode) { throw 'Wrong MSI architecture or family' }
            $key='package'+$lines.Count
            if ($lines.Count) {
                if ([version]$info.ProductVersion -ge [version]$version) { throw 'Invalid legacy package version' }
                $fixed=Join-Path $stage "$key.msi"
                New-DefuMaintenancePackage $file $fixed
                $file=$fixed
            }
            $lines+=(@($info.ProductCode,$info.ProductVersion,$Platform,$key) -join '|')
            $packed=Join-Path $stage "$key.bin"
            $inputFile=$outputFile=$zip=$null
            try {
                $inputFile=[IO.File]::OpenRead($file)
                $outputFile=[IO.File]::Create($packed)
                $zip=[IO.Compression.DeflateStream]::new($outputFile,[IO.Compression.CompressionLevel]::Optimal)
                $inputFile.CopyTo($zip)
            } finally {
                if ($zip) { $zip.Dispose() }
                if ($outputFile) { $outputFile.Dispose() }
                if ($inputFile) { $inputFile.Dispose() }
            }
            $resources+="/resource:$packed,$key"
        }
        [IO.File]::WriteAllLines("$stage\list.txt",[string[]]$lines,[Text.Encoding]::ASCII)
        $csc=Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
        $manifest=[IO.File]::ReadAllText("$src\DefuSnap.manifest").Replace('name="DefuSnap"','name="DefuSnap.Setup"')
        $manifest=$manifest -replace '<assemblyIdentity version="[0-9.]+"',('<assemblyIdentity version="'+$version+'.0"')
        if ($Platform -eq 'x86') { $manifest=$manifest.Replace('processorArchitecture="amd64"','processorArchitecture="x86"') }
        [IO.File]::WriteAllText("$stage\Setup.manifest",$manifest)
        $trial=$current.UpgradeCode -in '{E2B53C83-5B7D-4BD6-A574-42ED215B635C}','{8764BA15-E185-4AE1-878C-5222C632429B}'
        $suffix=if($trial){'Preview210'}else{''}
        $label=if($trial){' 试用版'}else{''}
        if($current.UpgradeCode -in '{CD50AAA6-CD4E-409B-8C73-41760D851306}','{546E39E0-1993-4434-B397-992F87A592DA}'){
            $trial=$true
            $suffix='Preview230'
            $label=" $version 试用版"
        }
        if($current.UpgradeCode -in '{E184AB08-7231-4B53-9540-52B3FEC72B59}','{B625CAA1-812B-4FF3-B181-4DA3EFED6657}'){
            $trial=$true
            $suffix='Preview250'
            $label=" $version 测试版"
        }
        if($current.UpgradeCode -in '{01CC2F1D-A48E-4409-B35E-46FD72789097}','{209620C1-2DBA-4AA5-93CF-5E86443130A3}'){
            $trial=$true
            $suffix='Preview260'
            $label=" $version 试用版"
        }
        if($current.UpgradeCode -in '{11643BC5-CDEB-4724-A3E4-9DEB28C9E427}','{B4D71661-47D2-45AE-B6F9-88208F93E6A5}'){
            $trial=$true
            $suffix='Preview270'
            $label=" $version 测试版"
        }
        $metadata='[assembly:System.Reflection.AssemblyVersion("'+$version+'.0")]'
        $metadata+='[assembly:System.Reflection.AssemblyFileVersion("'+$version+'.0")]'
        $displayVersion=if($trial){$version+'-preview'}else{$version}
        $metadata+='[assembly:System.Reflection.AssemblyInformationalVersion("'+$displayVersion+'")]'
        $metadata+='internal static class SetupChannel { internal const string Suffix="'+$suffix+'", Label="'+$label+'"; }'
        [IO.File]::WriteAllText("$stage\Version.cs",$metadata)
        & $csc /nologo /codepage:65001 /optimize+ /target:winexe "/platform:$Platform" "/win32manifest:$stage\Setup.manifest" "/win32icon:$src\Brand.ico" "/resource:$src\Brand.png,Defu.Brand.png" "/out:$stage\Setup.exe" "/resource:$stage\list.txt,packages" @resources "$src\Brand.cs" "$stage\Version.cs" "$PSScriptRoot\Setup.cs" "$PSScriptRoot\InstallLocation.cs"
        if ($LASTEXITCODE) { throw 'Setup build failed' }
        [IO.File]::Copy("$stage\Setup.exe",$target,$true)
        $target
    } finally {
        if ([IO.Path]::GetDirectoryName($stage) -eq $parent -and [IO.Path]::GetFileName($stage) -match '^setup-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $stage -Force -Recurse
        }
    }
}
