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
        & $csc /nologo /codepage:65001 /define:ICONBUILD "/out:$stage\brand.exe" "$src\Brand.cs"
        if ($LASTEXITCODE) { throw 'Icon build failed' }
        & "$stage\brand.exe" "$stage\app.ico"
        if ($LASTEXITCODE) { throw 'Icon generation failed' }
        $manifest=[IO.File]::ReadAllText("$src\DefuSnap.manifest").Replace('name="DefuSnap"','name="DefuSnap.Setup"')
        if ($Platform -eq 'x86') { $manifest=$manifest.Replace('processorArchitecture="amd64"','processorArchitecture="x86"') }
        [IO.File]::WriteAllText("$stage\Setup.manifest",$manifest)
        [IO.File]::WriteAllText("$stage\Version.cs",('[assembly:System.Reflection.AssemblyVersion("'+$version+'.0")]'))
        & $csc /nologo /codepage:65001 /optimize+ /target:winexe "/platform:$Platform" "/win32manifest:$stage\Setup.manifest" "/win32icon:$stage\app.ico" "/out:$stage\Setup.exe" "/resource:$stage\list.txt,packages" @resources "$stage\Version.cs" "$PSScriptRoot\Setup.cs"
        if ($LASTEXITCODE) { throw 'Setup build failed' }
        [IO.File]::Copy("$stage\Setup.exe",$target,$true)
        $target
    } finally {
        if ([IO.Path]::GetDirectoryName($stage) -eq $parent -and [IO.Path]::GetFileName($stage) -match '^setup-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $stage -Force -Recurse
        }
    }
}
