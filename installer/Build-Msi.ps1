[CmdletBinding()]
param(
    [string]$AppPath,
    [string]$OutputPath,
    [ValidateSet('x64','x86')][string]$Platform = 'x64'
)

# Windows PowerShell 5.1 or PowerShell 7. Requires only built-in Windows tools.
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$Platform = $Platform.ToLowerInvariant()
$isX86 = $Platform -eq 'x86'
$exeName = if ($isX86) { 'DefuSnap-x86.exe' } else { 'DefuSnap.exe' }
if (!$AppPath) { $AppPath = Join-Path $PSScriptRoot "..\dist\$exeName" }
$app = Get-Item -LiteralPath $AppPath
$versionInfo = $app.VersionInfo
$version = '{0}.{1}.{2}' -f $versionInfo.FileMajorPart,$versionInfo.FileMinorPart,$versionInfo.FileBuildPart
# Only an exact preview identity may select the independent test family.
$preview = $version -in '2.1.0','2.3.0','2.4.0','2.5.0','2.6.0','2.7.0' -and $versionInfo.ProductVersion -eq "$version-preview"
if ([version]$version -lt [version]'2.0.0' -or $versionInfo.ProductName -ne '一得截图工具' -or
    (!$preview -and ($versionInfo.IsPreRelease -or $versionInfo.ProductVersion -ne $version))) {
    throw '请选择已编译的一得截图工具正式版或支持的试用版。'
}
if (!$OutputPath) { $OutputPath = Join-Path $PSScriptRoot "..\dist\DefuSnap-$version-$Platform.msi" }

# Check the PE header even under PowerShell 7 where ProcessorArchitecture is not reliable.
$reader = [IO.BinaryReader]::new($app.OpenRead())
try {
    $reader.BaseStream.Position = 0x3c
    $reader.BaseStream.Position = $reader.ReadUInt32()
    if ($reader.ReadUInt32() -ne 0x4550) { throw '无效的 PE 程序。' }
    $machine = $reader.ReadUInt16()
    $expected = if ($isX86) { 0x14c } else { 0x8664 }
    if ($machine -ne $expected) { throw "程序与安装包的目标平台 $Platform 不一致，请重新编译。" }
} finally { $reader.Dispose() }

# Keep separate component identities, installation paths and shortcuts for each platform.
if ($isX86) {
    $title = '一得截图工具 (32 位)'
    $upgrade = '{4A5695BE-4D16-4BEF-BA72-19AF4CE25DFF}'
    $component = '{B590DEC1-D2D2-4C49-8868-1987F6FEC169}'
    $componentFlags = 4
    $summaryPlatform = 'Intel'
    $systemDirectory = 'SystemFolder'

    $registryKey = 'Software\DefuSnap\Installer-x86'
    $appDirectory = 'DefuX86|DefuSnap-x86'
    $shortcut = 'DefuX86'
} else {
    $title = '一得截图工具'
    $upgrade = '{6B5C281C-0D03-4FE8-8EA2-66BA6D7713D4}'
    $component = '{9522B936-9B4F-40BC-8A22-BE304F1F57EB}'
    $componentFlags = 260
    $summaryPlatform = 'x64'
    $systemDirectory = 'System64Folder'

    $registryKey = 'Software\DefuSnap\Installer'
    $appDirectory = 'DefuSnap'
    $shortcut = 'DefuSnap'
}
$startupName = 'DefuSnap'
if ($preview -and $version -eq '2.7.0') {
    $startupName = 'DefuSnapPreview270'
    $title += " $version 测试版"
    $registryKey = 'Software\DefuSnap\InstallerPreview270'
    if ($isX86) {
        $upgrade = '{11643BC5-CDEB-4724-A3E4-9DEB28C9E427}'
        $component = '{13706322-659F-4D0B-9D69-CDEBDB484DC6}'
        $registryKey += '-x86'
        $shortcut = 'DF27X86'
        $appDirectory = 'DF27X86|DefuSnapPreview270-x86'
    } else {
        $upgrade = '{B4D71661-47D2-45AE-B6F9-88208F93E6A5}'
        $component = '{F3902D2B-2C83-43B0-AFB9-8B21D38CC749}'
        $shortcut = 'DF27X64'
        $appDirectory = 'DF27X64|DefuSnapPreview270'
    }
} elseif ($preview -and $version -eq '2.6.0') {
    $startupName = 'DefuSnapPreview260'
    $title += " $version 试用版"
    $registryKey = 'Software\DefuSnap\InstallerPreview260'
    if ($isX86) {
        $upgrade = '{01CC2F1D-A48E-4409-B35E-46FD72789097}'
        $component = '{49627E42-1EB1-4C34-884D-8DAA242DA9EE}'
        $registryKey += '-x86'
        $shortcut = 'DF26X86'
        $appDirectory = 'DF26X86|DefuSnapPreview260-x86'
    } else {
        $upgrade = '{209620C1-2DBA-4AA5-93CF-5E86443130A3}'
        $component = '{52A8326D-AF7F-419B-8317-F743F4644416}'
        $shortcut = 'DF26X64'
        $appDirectory = 'DF26X64|DefuSnapPreview260'
    }
} elseif ($preview -and $version -eq '2.5.0') {
    $startupName = 'DefuSnapPreview250'
    $title += " $version 测试版"
    $registryKey = 'Software\DefuSnap\InstallerPreview250'
    if ($isX86) {
        $upgrade = '{E184AB08-7231-4B53-9540-52B3FEC72B59}'
        $component = '{B9143A7D-EA93-44FE-9210-B548062D580C}'
        $registryKey += '-x86'
        $shortcut = 'DF25X86'
        $appDirectory = 'DF25X86|DefuSnapPreview250-x86'
    } else {
        $upgrade = '{B625CAA1-812B-4FF3-B181-4DA3EFED6657}'
        $component = '{94778F43-4FC6-4D1A-9667-DDE165CA051E}'
        $shortcut = 'DF25X64'
        $appDirectory = 'DF25X64|DefuSnapPreview250'
    }
} elseif ($preview -and $version -in '2.3.0','2.4.0') {
    $startupName = 'DefuSnapPreview230'
    $title = $title + " $version 试用版"
    $registryKey = 'Software\DefuSnap\InstallerPreview230'
    if ($isX86) {
        $upgrade = '{CD50AAA6-CD4E-409B-8C73-41760D851306}'
        $component = '{24A193E9-7366-46EA-8B63-C7F90FD65808}'
        $registryKey += '-x86'
        $shortcut = 'DF23X86'
        $appDirectory = 'DF23X86|DefuSnapPreview230-x86'
    } else {
        $upgrade = '{546E39E0-1993-4434-B397-992F87A592DA}'
        $component = '{AB6A8D24-18FA-4A13-859B-B7E127F72314}'
        $shortcut = 'DF23X64'
        $appDirectory = 'DF23X64|DefuSnapPreview230'
    }
} elseif ($preview) {
    $startupName = 'DefuSnapPreview210'
    $title = $title + ' 试用版'
    $registryKey = 'Software\DefuSnap\InstallerPreview210'
    if ($isX86) {
        $upgrade = '{E2B53C83-5B7D-4BD6-A574-42ED215B635C}'
        $component = '{DB125724-E8A9-4601-9083-016FBD160EA9}'
        $registryKey += '-x86'
        $shortcut = 'DF21X86'
        $appDirectory = 'DF21X86|DefuSnapPreview210-x86'
    } else {
        $upgrade = '{8764BA15-E185-4AE1-878C-5222C632429B}'
        $component = '{E0A6E106-22C5-4930-B996-235B98903D5C}'
        $shortcut = 'DF21X64'
        $appDirectory = 'DF21X64|DefuSnapPreview210'
    }
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ([IO.Path]::GetExtension($output) -ine '.msi') { throw 'OutputPath 必须指向 .msi 文件。' }
$destination = Split-Path -Parent $output
[void][IO.Directory]::CreateDirectory($destination)
$stage = Join-Path $destination ('msi-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)
$msi = Join-Path $stage 'DefuSnap.msi'
$cab = Join-Path $stage 'payload.cab'
$installer = $db = $info = $null
$tables = @{}

function Close-MsiObject($obj) {
    if ($null -ne $obj -and [Runtime.InteropServices.Marshal]::IsComObject($obj)) {
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)
    }
}
function Invoke-MsiSql([string]$sql, $record = $null) {
    $view = $null
    try {
        $view = $db.OpenView($sql)
        if ($null -eq $record) { $view.Execute() } else { $view.Execute($record) }
        $view.Close()
    } catch { throw "$sql — $($_.Exception.Message)" }
    finally { Close-MsiObject $view }
}
# Field specifier: name:type followed by ! for required or * for a primary key.
# Integers are i / j, binary streams b, localizable strings lNN, other strings NN.
function New-MsiTable([string]$name, [string]$schema) {
    $cols = @(); $decl = @(); $keys = @()
    $quote = [char]96
    foreach ($field in ($schema -split ' +')) {
        $parts = $field.Split(':')
        $col = "$quote$($parts[0])$quote"
        $kind = $parts[1].TrimEnd('*','!','?')
        $type = switch -Regex ($kind) {
            '^i$' { 'SHORT' }
            '^j$' { 'LONG' }
            '^b$' { 'OBJECT' }
            '^l?[0-9]+$' { 'CHAR(' + $kind.TrimStart('l') + ')' }
            default { throw $field }
        }
        if ($field.EndsWith('*') -or $field.EndsWith('?')) { $keys += $col }
        if ($field.EndsWith('*') -or $field.EndsWith('!')) { $type += ' NOT NULL' }
        if ($kind.StartsWith('l')) { $type += ' LOCALIZABLE' }
        $cols += $col
        $decl += "$col $type"
    }
    Invoke-MsiSql "CREATE TABLE $quote$name$quote ($($decl -join ', ') PRIMARY KEY $($keys -join ', '))"
    $tables[$name] = $cols
}
function Add-MsiRow([string]$name, [object[]]$values) {
    $cols = $tables[$name]; $count = $cols.Count
    if ($values.Count -ne $count) { throw "$name requires $count fields, got $($values.Count)." }
    $rec = $installer.CreateRecord($count)
    try {
        for ($idx=0; $idx -lt $count; $idx++) {
            $val = $values[$idx]; $field = $idx+1
            if ($null -eq $val) { continue }
            if ($val -is [IO.FileInfo]) { $rec.SetStream($field,$val.FullName); continue }
            if ($val -is [int] -or $val -is [long]) { $property='IntegerData'; $val=[int]$val }
            else { $property='StringData'; $val=[string]$val }
            [void]$rec.GetType().InvokeMember($property, 'SetProperty', $null, $rec, @($field,$val))
        }
        $quote = [char]96
        Invoke-MsiSql "INSERT INTO $quote$name$quote ($($cols -join ', ')) VALUES ($((@('?')*$count) -join ','))" $rec
    } finally { Close-MsiObject $rec }
}
function Set-MsiSummary([int]$id,$value) {
    [void]$info.GetType().InvokeMember('Property','SetProperty',$null,$info,@($id,$value))
}
function Add-MsiSequence([string]$name,[object[]]$entries) {
    New-MsiTable $name 'Action:72* Condition:255 Sequence:i'
    foreach ($entry in $entries) {
        $words = $entry.Split('|')
        $cond = if ($words.Count -gt 2) { $words[2] } else { $null }
        Add-MsiRow $name @($words[0],$cond,[int]$words[1])
    }
}

try {
    Copy-Item -LiteralPath $app.FullName -Destination (Join-Path $stage 'DefuSnap.exe')
    Push-Location -LiteralPath $stage
    try {
        & "$env:SystemRoot\System32\makecab.exe" /D CompressionType=MSZIP DefuSnap.exe payload.cab | Out-Null
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $cab)) { throw '无法生成安装包数据。' }
    } finally { Pop-Location }
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $db = $installer.OpenDatabase($msi,3)
    $crlf = [Environment]::NewLine
    [IO.File]::WriteAllText((Join-Path $stage 'codepage.idt'), ($crlf+$crlf+'936'+[char]9+'_ForceCodepage'+$crlf),[Text.Encoding]::ASCII)
    $db.Import($stage,'codepage.idt')
    $fileVersion = "$version.$($versionInfo.FilePrivatePart)"
    # Product codes are stable for a given family, platform and MSI version.
    $hash = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $hash.ComputeHash([Text.Encoding]::UTF8.GetBytes("$upgrade/$Platform/$version")) }
    finally { $hash.Dispose() }
    $bytes[7] = ($bytes[7] -band 15) -bor 80
    $bytes[8] = ($bytes[8] -band 63) -bor 128
    $product = ([Guid]::new([byte[]]$bytes[0..15])).ToString('B').ToUpperInvariant()
    $info = $db.SummaryInformation(20)
    Set-MsiSummary 1 ([int16]936)
    Set-MsiSummary 2 '安装程序'
    Set-MsiSummary 3 "$title $version"
    Set-MsiSummary 4 $title
    Set-MsiSummary 5 '截图, 长截图, Windows'
    Set-MsiSummary 6 '仅安装到当前用户账户。'
    Set-MsiSummary 7 "$summaryPlatform;2052"
    Set-MsiSummary 9 ([Guid]::NewGuid().ToString('B').ToUpperInvariant())
    Set-MsiSummary 14 500
    # Long names, embedded cabinet, unprivileged per-user installation.
    Set-MsiSummary 15 10
    Set-MsiSummary 18 'Windows Installer'
    Set-MsiSummary 19 2
    $info.Persist()
    Close-MsiObject $info; $info=$null

    New-MsiTable Property 'Property:72* Value:l0!'
    $properties = [ordered]@{
        ProductCode=$product; UpgradeCode=$upgrade; ProductName=$title; ProductLanguage='2052'
        ProductVersion=$version; Manufacturer=$title; INSTALLLEVEL='1'; ARPNOMODIFY='1'
        ARPPRODUCTICON='DefuSnap.ico'; ARPCOMMENTS='截图、标注和长图拼接'
        SecureCustomProperties='OLDERPRODUCTS;NEWERPRODUCTS;APPDIR;SAVEDINSTALLDIR'
        DefaultUIFont='NormalText'
    }
    if ($version -eq '2.8.0') { $properties.SecureCustomProperties+=';EXISTINGIMAGEHANDLER' }
    foreach ($p in $properties.GetEnumerator()) { Add-MsiRow Property @($p.Key,$p.Value) }
    New-MsiTable Directory 'Directory:72* Directory_Parent:72 DefaultDir:l255!'
    Add-MsiRow Directory @('TARGETDIR',$null,'SourceDir')
    foreach ($d in @('LocalAppDataFolder','ProgramMenuFolder','DesktopFolder',$systemDirectory)) {
        Add-MsiRow Directory @($d,'TARGETDIR','.')
    }
    Add-MsiRow Directory @('UserPrograms','LocalAppDataFolder','Programs')
    Add-MsiRow Directory @('APPDIR','UserPrograms',$appDirectory)

    New-MsiTable Component 'Component:72* ComponentId:38 Directory_:72! Attributes:i! Condition:255 KeyPath:72'
    Add-MsiRow Component @('MainFiles',$component,'APPDIR',$componentFlags,$null,'UserInstall')
    New-MsiTable Feature 'Feature:38* Feature_Parent:38 Title:l64 Description:l255 Display:i Level:i! Directory_:72 Attributes:i!'
    Add-MsiRow Feature @('Main',$null,$title,'程序及快捷方式',1,1,'APPDIR',0)
    New-MsiTable FeatureComponents 'Feature_:38* Component_:72*'
    Add-MsiRow FeatureComponents @('Main','MainFiles')
    New-MsiTable Registry 'Registry:72* Root:i! Key:l255! Name:l255 Value:l0 Component_:72!'
    Add-MsiRow Registry @('UserInstall',1,$registryKey,'InstallPath','[APPDIR]','MainFiles')
    # Maintenance from Windows Settings must resolve a non-default path even
    # without the EXE bootstrapper. RegLocator reads the raw REG_SZ. Keep the
    # Signature table present but empty for directory/value searches (MSI 2228).
    New-MsiTable Signature 'Signature:72* FileName:255! MinVersion:20 MaxVersion:20 MinSize:j MaxSize:j MinDate:j MaxDate:j Languages:255'
    New-MsiTable RegLocator 'Signature_:72* Root:i! Key:255! Name:255 Type:i'
    $locatorType=if ($isX86) { 2 } else { 18 }
    Add-MsiRow RegLocator @('InstalledFolder',1,$registryKey,'InstallPath',$locatorType)
    New-MsiTable AppSearch 'Property:72* Signature_:72*'
    Add-MsiRow AppSearch @('SAVEDINSTALLDIR','InstalledFolder')
    if ($version -eq '2.8.0') {
        # Keep each edition's Open With entry independent. Neither association
        # changes the extension default or Windows' protected UserChoice.
        $classes='Software\Classes'
        $progId="$startupName.$Platform.Image"
        $application="$classes\Applications\DefuSnap.exe"
        $command='"[#DefuSnap.exe]" --open-with "%1"'
        $icon='"[#DefuSnap.exe]",0'
        $verb='shell\open\command'
        Add-MsiRow Registry @('ImageType',1,"$classes\$progId",$null,'一得截图工具图片','MainFiles')
        Add-MsiRow Registry @('ImageName',1,"$classes\$progId\Application",'ApplicationName',$title,'MainFiles')
        Add-MsiRow Registry @('ImageIcon',1,"$classes\$progId\DefaultIcon",$null,$icon,'MainFiles')
        Add-MsiRow Registry @('ImageMulti',1,"$classes\$progId\shell\open",'MultiSelectModel','Player','MainFiles')
        Add-MsiRow Registry @('ImageOpen',1,"$classes\$progId\$verb",$null,$command,'MainFiles')

        # The EXE name is shared across architectures. If the user has already
        # registered it, leave that command alone and use only our own ProgID.
        $openComponent=if($isX86){'{EFED43EC-1A7A-4E70-9D84-C9C1629B6683}'}else{'{A194A9F7-B6AB-485F-BBC4-3A6BF9D2319F}'}
        Add-MsiRow RegLocator @('ExistingImageCommand',1,"$application\$verb",$null,$locatorType)
        Add-MsiRow AppSearch @('EXISTINGIMAGEHANDLER','ExistingImageCommand')
        Add-MsiRow Component @('ImageHandler',$openComponent,'APPDIR',$componentFlags,'NOT EXISTINGIMAGEHANDLER','OpenCommand')
        Add-MsiRow FeatureComponents @('Main','ImageHandler')
        Add-MsiRow Registry @('OpenMulti',1,"$application\shell\open",'MultiSelectModel','Player','ImageHandler')
        Add-MsiRow Registry @('OpenCommand',1,"$application\$verb",$null,$command,'ImageHandler')
        Add-MsiRow Registry @('OpenName',1,$application,'FriendlyAppName',$title,'ImageHandler')
        Add-MsiRow Registry @('OpenIcon',1,"$application\DefaultIcon",$null,$icon,'ImageHandler')
        foreach($type in 'png','jpg','jpeg','bmp','gif','tif','tiff') {
            # Explorer may hide Open With for a multi-selection. This independent
            # verb is shared across the supported extensions and owned by this MSI.
            $menu="$classes\SystemFileAssociations\.$type\shell\$progId"
            Add-MsiRow Registry @("Menu_$type",1,$menu,'MUIVerb',"用${title}打开",'MainFiles')
            Add-MsiRow Registry @("MenuIcon_$type",1,$menu,'Icon',$icon,'MainFiles')
            Add-MsiRow Registry @("MenuMulti_$type",1,$menu,'MultiSelectModel','Player','MainFiles')
            Add-MsiRow Registry @("MenuOpen_$type",1,"$menu\command",$null,$command,'MainFiles')
            # An undefined private property formats to an empty REG_SZ.
            Add-MsiRow Registry @("Supports_$type",1,"$application\SupportedTypes",".$type",'[DefuEmpty]','ImageHandler')
            Add-MsiRow Registry @("Offer_$type",1,"$classes\.$type\OpenWithProgids",$progId,'[DefuEmpty]','MainFiles')
        }
    }
    New-MsiTable File 'File:72* Component_:72! FileName:l255! FileSize:j! Version:72 Language:20 Attributes:i Sequence:i!'
    Add-MsiRow File @('DefuSnap.exe','MainFiles','DefuSnap.exe',$app.Length,$fileVersion,$null,512,1)
    New-MsiTable Media 'DiskId:i* LastSequence:i! DiskPrompt:l64 Cabinet:255 VolumeLabel:32 Source:72'
    Add-MsiRow Media @(1,1,$null,'#payload.cab',$null,$null)
    $tables['_Streams'] = @( ([char]96+'Name'+[char]96), ([char]96+'Data'+[char]96) )
    Add-MsiRow '_Streams' @('payload.cab',(Get-Item -LiteralPath $cab))
    New-MsiTable Icon 'Name:72* Data:b!'
    # A separate multi-size icon keeps the OCR models out of the MSI icon cache.
    $icon = Join-Path $PSScriptRoot '..\src\Brand.ico'
    Add-MsiRow Icon @('DefuSnap.ico',(Get-Item -LiteralPath $icon))
    New-MsiTable Shortcut 'Shortcut:72* Directory_:72! Name:l128! Component_:72! Target:72! Arguments:255 Description:l255 Hotkey:i Icon_:72 IconIndex:i ShowCmd:i WkDir:72 DisplayResourceDLL:255 DisplayResourceId:i DescriptionResourceDLL:255 DescriptionResourceId:i'
    foreach ($d in @('ProgramMenuFolder','DesktopFolder')) {
        Add-MsiRow Shortcut @("Link$d",$d,"$shortcut|$title",'MainFiles','[#DefuSnap.exe]',$null,"打开${title}",$null,'DefuSnap.ico',0,1,'APPDIR',$null,$null,$null,$null)
    }
    New-MsiTable RemoveFile 'FileKey:72* Component_:72! FileName:l255 DirProperty:72! InstallMode:i!'
    Add-MsiRow RemoveFile @('EmptyFolder','MainFiles',$null,'APPDIR',2)

    New-MsiTable Upgrade 'UpgradeCode:38* VersionMin:20? VersionMax:20? Language:255? Attributes:j* Remove:255 ActionProperty:72!'
    # Remove every feature of earlier releases (including 1.0.0) before installing
    # the new shortcuts. Windows Installer removes only the previous package's
    # own links. No wildcard cleanup of the Desktop or Start menu is needed.
    Add-MsiRow Upgrade @($upgrade,'0.0.0',$version,$null,256,'ALL','OLDERPRODUCTS')
    Add-MsiRow Upgrade @($upgrade,$version,$null,$null,2,$null,'NEWERPRODUCTS')
    New-MsiTable LaunchCondition 'Condition:255* Description:l255!'
    Add-MsiRow LaunchCondition @('Installed OR NOT NEWERPRODUCTS','已安装更高版本，请直接使用已安装的一得截图工具。')
    Add-MsiRow LaunchCondition @('Installed OR NOT ALLUSERS','本安装包仅支持当前用户安装。')
    if ($isX86) {
        Add-MsiRow LaunchCondition @('Installed OR VersionNT >= 603','此安装包需要更新的 Windows 版本。')
    } else {
        Add-MsiRow LaunchCondition @('Installed OR VersionNT64 >= 603','此安装包需要 64 位 Windows。')
    }

    # Commit only after a successful full uninstall. The helper checks the
    # exact Run command and never starts the app or reads its user data.
    $cleanup = Join-Path $stage 'StartupCleanup.exe'
    $csc = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    & $csc /nologo /codepage:65001 /optimize+ /target:winexe "/platform:$Platform" "/out:$cleanup" "$PSScriptRoot\StartupCleanup.cs"
    if ($LASTEXITCODE) { throw 'Startup cleanup build failed' }
    New-MsiTable Binary 'Name:72* Data:b!'
    Add-MsiRow Binary @('StartupCleanup',(Get-Item -LiteralPath $cleanup))
    New-MsiTable CustomAction 'Action:72* Type:i! Source:72 Target:l0 ExtendedType:j'
    # Binary EXE (2), non-fatal (64), commit (512), in script (1024).
    Add-MsiRow CustomAction @('CleanupStartup',1602,'StartupCleanup',('"[APPDIR]DefuSnap.exe" "' + $startupName + '"'),$null)
    Add-MsiRow CustomAction @('UseSavedFolder',51,'APPDIR','[SAVEDINSTALLDIR]',$null)
    Add-MsiSequence InstallExecuteSequence @(
        'FindRelatedProducts|25','AppSearch|50','UseSavedFolder|75|SAVEDINSTALLDIR AND (Installed OR NOT APPDIR)','LaunchConditions|100',
        'CostInitialize|800','FileCost|900','CostFinalize|1000',
        'InstallValidate|1400','InstallInitialize|1500','RemoveExistingProducts|1501|OLDERPRODUCTS',
        'ProcessComponents|1600','UnpublishFeatures|1800','RemoveShortcuts|3200',
        'RemoveRegistryValues|3300','RemoveFiles|3500','InstallFiles|4000','CreateShortcuts|4500',
        'WriteRegistryValues|5000','RegisterUser|6000','RegisterProduct|6100','PublishFeatures|6300',
        'PublishProduct|6400','CleanupStartup|6500|Installed AND REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE',
        'InstallFinalize|6600'
    )

    New-MsiTable TextStyle 'TextStyle:72* FaceName:l32! Size:i! Color:j StyleBits:i'
    # Windows Installer uses COLORREF (BGR) for the app's #101724 and #005ABA.
    Add-MsiRow TextStyle @('NormalText','Microsoft YaHei UI',9,0x241710,0)
    Add-MsiRow TextStyle @('Heading','Microsoft YaHei UI',15,0xBA5A00,1)
    New-MsiTable Dialog 'Dialog:72* HCentering:i! VCentering:i! Width:i! Height:i! Attributes:j Title:l128 Control_First:50! Control_Default:50 Control_Cancel:50'
    New-MsiTable Control 'Dialog_:72* Control:50* Type:20! X:i! Y:i! Width:i! Height:i! Attributes:j Property:72 Text:l0 Control_Next:50 Help:l50'
    New-MsiTable ControlEvent 'Dialog_:72* Control_:50* Event:50* Argument:255* Condition:255? Ordering:i'
    New-MsiTable EventMapping 'Dialog_:72* Control_:50* Event:50* Attribute:50!'
    function Add-MsiDialog($id,$heading,$detail,$first,$cancel) {
        $attr=if ($id -eq 'ProgressDlg') { 1 } else { 3 }
        Add-MsiRow Dialog @($id,50,50,352,177,$attr,'[ProductName] · 安装程序',$first,$first,$cancel)
        Add-MsiRow Control @($id,'Heading','Text',20,16,318,29,3,$null,("{\Heading}"+$heading),$null,$null)
        Add-MsiRow Control @($id,'Description','Text',21,54,312,68,3,$null,$detail,$null,$null)
        Add-MsiRow Control @($id,'Border','Line',0,125,352,1,1,$null,$null,$null,$null)
    }
    function Add-MsiButton($id,$control,$caption,$x,$next,$outcome) {
        Add-MsiRow Control @($id,$control,'PushButton',$x,139,70,22,3,$null,$caption,$next,$null)
        Add-MsiRow ControlEvent @($id,$control,'EndDialog',$outcome,'1',3)
    }
    Add-MsiDialog 'InstallDlg' "安装$title" "版本 $version    ·    Windows $Platform    ·    仅当前用户`r`n安装位置  [APPDIR]`r`n如需选择其他文件夹，请取消并打开 EXE 安装程序。" 'Install' 'Cancel'
    Add-MsiButton InstallDlg Install '安装' 183 Cancel Return
    Add-MsiButton InstallDlg Cancel '取消' 261 Install Exit
    Add-MsiDialog 'MaintainDlg' "管理$title" '可修复程序和快捷方式，也可以卸载一得截图工具。卸载前请从系统托盘退出程序。已保存的历史截图、自定义贴画和个人设置将保留在本机。' 'Repair' 'Cancel'
    Add-MsiButton MaintainDlg Repair '修复' 105 Remove Return
    Add-MsiButton MaintainDlg Remove '卸载' 183 Cancel Return
    Add-MsiButton MaintainDlg Cancel '取消' 261 Repair Exit
    Add-MsiRow ControlEvent @('MaintainDlg','Repair','[REINSTALL]','ALL','1',1)
    Add-MsiRow ControlEvent @('MaintainDlg','Remove','[REMOVE]','ALL','1',1)
    Add-MsiDialog 'ProgressDlg' '正在处理一得截图工具' 'Windows 正在更新程序和快捷方式，请稍候。' 'Heading' $null
    Add-MsiRow Control @('ProgressDlg','Bar','ProgressBar',21,137,310,14,1,$null,$null,$null,$null)
    Add-MsiRow EventMapping @('ProgressDlg','Bar','SetProgress','Progress')
    Add-MsiDialog 'FinishDlg' "${title}已就绪" "从桌面或开始菜单打开「$title」。首次使用可按 Ctrl + Alt + F8 截图，升级后沿用已保存的快捷键。可在设置中更改快捷键或开启自动启动。" 'Finish' 'Finish'
    Add-MsiButton FinishDlg Finish '完成' 261 Finish Return
    Add-MsiSequence InstallUISequence @(
        'FindRelatedProducts|25','AppSearch|50','UseSavedFolder|75|SAVEDINSTALLDIR AND (Installed OR NOT APPDIR)','LaunchConditions|100','CostInitialize|800','FileCost|900','CostFinalize|1000',
        'InstallDlg|1200|NOT Installed AND NOT REMOVE AND NOT YIDESELECTED','MaintainDlg|1210|Installed AND NOT REMOVE AND NOT REINSTALL',
        'ProgressDlg|1280','ExecuteAction|1300','FinishDlg|-1|NOT REMOVE'
    )

    $db.Commit()
    Close-MsiObject $db; $db=$null
    [IO.File]::Copy($msi,$output,$true)
    Write-Output $output
} finally {
    Close-MsiObject $info; Close-MsiObject $db; Close-MsiObject $installer
    if ((Split-Path -Parent (Resolve-Path -LiteralPath $stage).Path) -eq $destination -and (Split-Path -Leaf $stage) -match '^msi-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
