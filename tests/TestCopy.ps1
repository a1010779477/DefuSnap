#requires -Version 5.1
<#
.SYNOPSIS
    为一得截图工具的 MSI 安装、升级、卸载回归测试生成独立副本。
.DESCRIPTION
    只处理本项目生成的可信、未签名安装包。脚本仅编辑副本的数据库，不执行安装。
    输出目录是脚本旁的 lab 文件夹。若脚本本身已在 lab 内，则直接使用此目录。
    请将同一次试验的副本放在同一个 lab 内，使用独立的 Windows 测试账户或虚拟机。
    测试标识跨目录保持一致，同一账户每次仅使用一个实验目录。

    升级关系按架构隔离，ProductCode 随版本变化，修复同一版本时沿用 ProductCode。
    每次生成新的 PackageCode。原包内的 EXE 保持原状，运行它仍会读写应用数据。
    副本包含本地绝对路径，不可分发。请先卸载测试产品，再删除实验目录。
.PARAMETER SourcePath
    原始 MSI 的路径。
.PARAMETER OutputPath
    lab 下尚不存在的 .msi 文件名及路径。文件名仅使用字母、数字、点、下划线、短横线。
.PARAMETER Platform
    x64 或 x86，必须与原包相符。
.EXAMPLE
    .\TestCopy.ps1 -SourcePath ..\dist\DefuSnap-1.1.1-x64.msi -OutputPath .\lab\copy-x64.msi -Platform x64
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory,Position=0)][ValidateNotNullOrEmpty()][string]$SourcePath,
    [Parameter(Mandatory,Position=1)][ValidateNotNullOrEmpty()][string]$OutputPath,
    [Parameter(Mandatory,Position=2)][ValidateSet('x64','x86')][string]$Platform,
    [switch]$Preview,
    [switch]$Preview210
)
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$Platform = $Platform.ToLowerInvariant()
if($Preview -and $Preview210){throw '请只选择一个试用版。'}

function Assert-LabCondition([bool]$Pass, [string]$Reason) {
    if (!$Pass) { throw "无法生成测试副本。$Reason" }
}

# 拒绝联网目录、重解析点和意外的文件。检查现有父级，避免借由链接越出 lab。
function Assert-LabDirectory([string]$Path) {
    Assert-LabCondition ($Path -match '^[A-Za-z]:\\' -and $Path -notmatch '[\[\]]') "目录必须是本地普通路径。$Path"
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($Path))
    Assert-LabCondition ($drive.DriveType -eq [IO.DriveType]::Fixed) '请使用本地固定磁盘。'
    $node = [IO.DirectoryInfo]::new($Path)
    while ($null -ne $node) {
        if (Test-Path -LiteralPath $node.FullName) {
            $item = Get-Item -LiteralPath $node.FullName -Force
            Assert-LabCondition ($item.PSIsContainer -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) "实验目录存在文件或链接。$node"
        }
        $node = $node.Parent
    }
}

$lab = $PSScriptRoot
if ([IO.Path]::GetFileName($lab) -ine 'lab') { $lab = Join-Path $lab 'lab' }
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$output = [IO.Path]::GetFullPath($output)
$leaf = [IO.Path]::GetFileName($output)
Assert-LabCondition ([IO.Path]::GetDirectoryName($output) -ieq $lab) "输出文件必须直接位于 $lab"
Assert-LabCondition ($leaf -match '^[\p{L}\d][\p{L}\d._-]*\.msi\z' -and
    $leaf -notmatch '^(COM\d|LPT\d|AUX|CON|NUL|PRN)\.') '请使用有效的 .msi 文件名。'
$root = Join-Path $lab "box-$Platform"
foreach ($folder in 'App','Desk','Menu') { Assert-LabDirectory (Join-Path $root $folder) }
Assert-LabCondition (!(Test-Path -LiteralPath $output)) '输出文件已存在，请选择新文件名。'
$source = Get-Item -LiteralPath $SourcePath -Force
Assert-LabCondition ($source -is [IO.FileInfo] -and $source.Extension -ieq '.msi') '源文件必须是本项目的 MSI。'

# 标识算法固定，保证旧版和修复版能测试小更新，不与发布版共用任何产品标识。
function Get-LabGuid([string]$Key) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $seed = "Defu.Isolated.665FE27E.20261218/$Platform/$Key"
        if ($Preview) { $seed += '/preview140' }
        if ($Preview210) { $seed += '/preview210' }
        $data = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($seed))
    } finally { $sha.Dispose() }
    $data[7] = ($data[7] -band 15) -bor 80
    $data[8] = ($data[8] -band 63) -bor 128
    ([Guid]::new([byte[]]$data[0..15])).ToString('B').ToUpperInvariant()
}

$upgrade = Get-LabGuid 'upgrade'
$component = Get-LabGuid 'component'
$package = [Guid]::NewGuid().ToString('B').ToUpperInvariant()
$suffix = $upgrade.Substring(1,8)
$runName = "DFLab_$($suffix)_$Platform"
$regKey = "Software\DFLab_$suffix\$Platform"
if ($Platform -eq 'x64') {
    $sourceUpgrade = '{6B5C281C-0D03-4FE8-8EA2-66BA6D7713D4}'
    $systemFolder = 'System64Folder'
    $componentFlags = 260
    $locatorType = 18
} else {
    $sourceUpgrade = '{4A5695BE-4D16-4BEF-BA72-19AF4CE25DFF}'
    $systemFolder = 'SystemFolder'
    $componentFlags = 4
    $locatorType = 2
}

$family='Software\DefuSnap\Installer'
$startupName='DefuSnap'
if ($Preview) {
    $family+='Preview140'
    $startupName='DefuSnapPreview140'
    $sourceUpgrade=if ($Platform -eq 'x64') { '{2120A8C0-873B-47D3-BB4F-8C9C449BAC30}' } else { '{8588E1D4-2D6E-46A0-BD0D-4CC9CCEBBE9C}' }
}
if ($Preview210) {
    $family+='Preview210'
    $startupName='DefuSnapPreview210'
    $sourceUpgrade=if ($Platform -eq 'x64') { '{8764BA15-E185-4AE1-878C-5222C632429B}' } else { '{E2B53C83-5B7D-4BD6-A574-42ED215B635C}' }
}
if ($Platform -eq 'x86') { $family+='-x86' }

function Close-LabComObject($Object) {
    if ($null -ne $Object -and [Runtime.InteropServices.Marshal]::IsComObject($Object)) {
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($Object)
    }
}

# SQL 中用 @ 表示标识符引号。文件路径、GUID 和其他数据都通过 MSI Record 参数传入。
function Invoke-LabSql([string]$Sql, [object[]]$Values = @()) {
    $view = $record = $null
    try {
        $view = $db.OpenView($Sql.Replace('@',[char]96))
        if ($Values.Count) {
            $record = $installer.CreateRecord($Values.Count)
            for ($i = 0; $i -lt $Values.Count; $i++) {
                $value = $Values[$i]
                if ([string]::IsNullOrEmpty([string]$value)) { continue }
                $fieldType = if ($value -is [int]) { 'IntegerData' } else { 'StringData' }
                [void]$record.GetType().InvokeMember($fieldType,'SetProperty',$null,$record,@(($i+1),$value))
            }
            [void]$view.Execute($record)
        } else { [void]$view.Execute() }
        [void]$view.Close()
    } catch { throw "$Sql — $($_.Exception.Message)" }
    finally { Close-LabComObject $record; Close-LabComObject $view }
}

function Set-LabField([string]$Table,[string]$Column,[string]$Value,[string]$Key,[string]$Id) {
    Invoke-LabSql "UPDATE @$Table@ SET @$Column@=? WHERE @$Key@=?" @($Value,$Id)
}

# 项目表的标量字段可按制表符分隔。保留空字段，避免重建 Upgrade 时丢失空的版本边界。
function Read-LabTable([string]$Table) {
    $view = $null
    try {
        # Binary 只读取 Name，避免把辅助程序的 Data 流当作字符串。
        $projection = if ($Table -eq 'Binary') { [char]96 + 'Name' + [char]96 } else { '*' }
        $view = $db.OpenView('SELECT ' + $projection + ' FROM ' + [char]96 + $Table + [char]96)
        [void]$view.Execute()
        while ($record = $view.Fetch()) {
            try {
                $count = [int]$record.GetType().InvokeMember('FieldCount','GetProperty',$null,$record,$null)
                $fields = @()
                for ($i = 1; $i -le $count; $i++) {
                    $field = [string]$record.GetType().InvokeMember('StringData','GetProperty',$null,$record,@($i))
                    Assert-LabCondition (!$field.Contains([char]9)) "表 $Table 含有意外的制表符。"
                    $fields += $field
                }
                $fields -join [char]9
            } finally { Close-LabComObject $record }
        }
        [void]$view.Close()
    } finally { Close-LabComObject $view }
}

function Get-LabProperties {
    $map = @{}
    foreach ($row in (Read-LabTable Property)) {
        $parts = $row.Split([char]9)
        $map[$parts[0]] = $parts[1]
    }
    $map
}

function Assert-LabRows([string]$Table, [string[]]$Expected) {
    $rows = @(Read-LabTable $Table | Sort-Object -CaseSensitive)
    $want = @($Expected | Sort-Object -CaseSensitive)
    Assert-LabCondition ($want.Count -eq $rows.Count) "$Table 行数与预期不符。"
    for ($i = 0; $i -lt $want.Count; $i++) {
        Assert-LabCondition ($rows[$i] -ceq $want[$i]) "$Table 行内容与预期不符。"
    }
}

$installer = $db = $summary = $null
$stage = Join-Path $lab ('stage-' + [Guid]::NewGuid().ToString('N') + '.msi')
$ownsStage = $false
try {
    [void][IO.Directory]::CreateDirectory($lab)
    Assert-LabDirectory $lab
    [IO.File]::Copy($source.FullName,$stage,$false)
    $ownsStage = $true
    [IO.File]::SetAttributes($stage,[IO.FileAttributes]::Normal)
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $db = $installer.OpenDatabase($stage,1) # 事务模式

    $props = Get-LabProperties
    $version = $props.ProductVersion
    Assert-LabCondition ($version -match '^\d+\.\d+\.\d+$' -and $props.UpgradeCode -ceq $sourceUpgrade) '原包产品、版本或架构不符。'
    foreach ($key in 'ROOTLAB','APPDIR','LabDesk','LabMenu','ALLUSERS','OLDERPRODUCTS','NEWERPRODUCTS') {
        Assert-LabCondition (!$props.ContainsKey($key)) "已预设属性 $key，无法保证隔离。"
    }
    $product = Get-LabGuid "product/$version"
    $label = "DFLab-$Platform-$version"

    # 如果发布脚本增加了新的写入位置或自定义操作，先审查隔离范围，再扩展这里的白名单。
    $columns = @('Property','Directory','Component','Registry','Shortcut','Upgrade','CustomAction')
    $preserved = @('Feature','FeatureComponents','File','Media','RemoveFile','LaunchCondition',
        'InstallExecuteSequence','TextStyle','Dialog','Control','ControlEvent','EventMapping','InstallUISequence')
    $tables = @(Read-LabTable '_Tables' | ForEach-Object { $_.Trim() })
    $embeddedCleanup = $tables -ccontains 'Binary'
    $customLocation = $embeddedCleanup -and ($tables -ccontains 'AppSearch')
    if ($embeddedCleanup) {
        $preserved += 'Binary'
        if ($customLocation) {
            $columns += 'RegLocator'
            $preserved += @('AppSearch','Signature')
        }
    } else {
        $columns += 'RegLocator'
        $preserved += 'AppSearch'
        if ($tables -ccontains 'Signature') { $preserved += 'Signature' }
    }
    foreach ($table in ($columns + $preserved + 'Icon')) {
        Assert-LabCondition ($tables -ccontains $table) "缺少必要表 $table。"
    }
    foreach ($table in $tables) {
        Assert-LabCondition ($table -cin ($columns + $preserved + 'Icon')) "遇到未审查的表 $table。"
    }
    $snapshot = @{}
    foreach ($table in $preserved) { $snapshot[$table] = @(Read-LabTable $table) }

    if ($embeddedCleanup) {
        Assert-LabRows Binary @('StartupCleanup')
        $command = '"[APPDIR]DefuSnap.exe" "' + $startupName + '"'
        $labCommand = '"[APPDIR]DefuSnap.exe" "' + $runName + '"'
        $cleanupRow = @('CleanupStartup',1602,'StartupCleanup',$command,'') -join [char]9
        $approved=@($cleanupRow)
        $expectedActions = @($cleanupRow.Replace($command,$labCommand))
        if ($customLocation) {
            Assert-LabRows RegLocator @(('InstalledFolder',1,$family,'InstallPath',$locatorType -join [char]9))
            Assert-LabRows AppSearch @(('SAVEDINSTALLDIR','InstalledFolder' -join [char]9))
            Assert-LabCondition ($snapshot.Signature.Count -eq 0) 'Signature 应为空表。'
            $redirect=@('UseSavedFolder',51,'APPDIR','[SAVEDINSTALLDIR]','') -join [char]9
            $expectedActions+=$redirect
            $approved+=$redirect
        }
        Assert-LabRows CustomAction $approved
    } else {
        $runPath = 'Software\Microsoft\Windows\CurrentVersion\Run'
        $command = '"[' + $systemFolder + ']reg.exe" delete "HKCU\' + $runPath + '" /v "DefuSnap" /f'
        $labCommand = $command.Replace('"DefuSnap"','"' + $runName + '"')
        $matchRow = @('MatchStartup',51,'ExpectedStartup','"[APPDIR]DefuSnap.exe" --tray','') -join [char]9
        $cleanupRow = @('CleanupStartup',1122,$systemFolder,$command,'') -join [char]9
        $locatorRow = @('StartupValue',1,$runPath,'DefuSnap',$locatorType) -join [char]9
        Assert-LabRows CustomAction @($matchRow,$cleanupRow)
        Assert-LabRows RegLocator @($locatorRow)
        Assert-LabRows AppSearch @(('DEFUSNAP_STARTUP','StartupValue' -join [char]9))
        $expectedActions = @($matchRow,$cleanupRow.Replace($command,$labCommand))
    }
    Assert-LabRows RemoveFile @(('EmptyFolder','MainFiles','','APPDIR',2 -join [char]9))
    Assert-LabCondition ($snapshot.File.Count -eq 1 -and $snapshot.File[0].StartsWith(
        ('DefuSnap.exe','MainFiles','DefuSnap.exe','' -join [char]9))) '程序文件或组件与预期不符。'

    # 主键包含 UpgradeCode，整表重建。版本边界、动作及筛选条件全部沿用原包。
    $oldRows = @(Read-LabTable Upgrade)
    Assert-LabCondition ($oldRows.Count -eq 2) '升级规则条数与预期不符。'
    $newRows = @()
    Invoke-LabSql 'DELETE FROM @Upgrade@'
    foreach ($row in $oldRows) {
        $x = $row.Split([char]9)
        Assert-LabCondition ($x.Count -eq 7 -and $x[0] -ceq $sourceUpgrade -and
            $x[6] -cin ('OLDERPRODUCTS','NEWERPRODUCTS')) '升级规则引用了其他产品。'
        $x[0] = $upgrade
        $newRows += ($x -join [char]9)
        $sql = 'INSERT INTO @Upgrade@ (@UpgradeCode@,@VersionMin@,@VersionMax@,@Language@,@Attributes@,@Remove@,@ActionProperty@) VALUES (?,?,?,?,?,?,?)'
        Invoke-LabSql $sql @($upgrade,$x[1],$x[2],$x[3],[int]$x[4],$x[5],$x[6])
    }
    Set-LabField Property Value $label Property ProductName
    Set-LabField Property Value $product Property ProductCode
    Set-LabField Property Value $upgrade Property UpgradeCode
    Set-LabField Component ComponentId $component Component MainFiles
    Set-LabField Registry Key $regKey Registry UserInstall
    if (!$embeddedCleanup) { Set-LabField RegLocator Name $runName Signature_ StartupValue }
    if ($customLocation) { Set-LabField RegLocator Key $regKey Signature_ InstalledFolder }
    Set-LabField CustomAction Target $labCommand Action CleanupStartup

    # 旧包使用系统目录调用 reg.exe。程序、两个快捷方式均在 ROOTLAB 下。
    Invoke-LabSql 'INSERT INTO @Property@ (@Property@,@Value@) VALUES (?,?)' @('ROOTLAB',($root+'\'))
    $directories = @('TARGETDIR||SourceDir',"$systemFolder|TARGETDIR|.",'ROOTLAB|TARGETDIR|DFLAB111',
        'APPDIR|ROOTLAB|App','LabDesk|ROOTLAB|Desk','LabMenu|ROOTLAB|Menu')
    Invoke-LabSql 'DELETE FROM @Directory@'
    foreach ($row in $directories) {
        Invoke-LabSql 'INSERT INTO @Directory@ (@Directory@,@Directory_Parent@,@DefaultDir@) VALUES (?,?,?)' ($row.Split('|'))
    }
    $links = @{LinkDesktopFolder='LabDesk'; LinkProgramMenuFolder='LabMenu'}
    $expectedLinks = @()
    foreach ($row in @(Read-LabTable Shortcut)) {
        $fields = $row.Split([char]9)
        Assert-LabCondition ($links.ContainsKey($fields[0]) -and $fields[3] -ceq 'MainFiles' -and
            $fields[4] -ceq '[#DefuSnap.exe]' -and $fields[11] -ceq 'APPDIR') '出现未知快捷方式。'
        $fields[1] = $links[$fields[0]]
        $expectedLinks += ($fields -join [char]9)
        Set-LabField Shortcut Directory_ $fields[1] Shortcut $fields[0]
    }
    Assert-LabCondition ($expectedLinks.Count -eq 2) '快捷方式数量与预期不符。'

    $summary = $db.SummaryInformation(20)
    [void]$summary.GetType().InvokeMember('Property','SetProperty',$null,$summary,@(9,$package))
    [void]$summary.GetType().InvokeMember('Property','SetProperty',$null,$summary,@(3,$label))
    [void]$summary.Persist()
    Close-LabComObject $summary
    $summary = $null
    [void]$db.Commit()
    Close-LabComObject $db
    $db = $null

    # 重新只读打开，核验写入结果。AppSearch 缺表等历史缺陷也须原样保留。
    $db = $installer.OpenDatabase($stage,0)
    $props = Get-LabProperties
    Assert-LabCondition ($props.ProductCode -ceq $product -and $props.ProductName -ceq $label -and
        $props.ProductVersion -ceq $version -and $props.UpgradeCode -ceq $upgrade -and
        $props.ROOTLAB -ceq ($root+'\')) '标识或测试路径写入异常。'
    $actualTables = @(Read-LabTable '_Tables' | ForEach-Object { $_.Trim() })
    Assert-LabCondition (!(Compare-Object $tables $actualTables -CaseSensitive)) '原始表集合发生了变化。'
    foreach ($table in $preserved) { Assert-LabRows $table $snapshot[$table] }
    Assert-LabRows Component @(('MainFiles',$component,'APPDIR',$componentFlags,'','UserInstall' -join [char]9))
    Assert-LabRows Registry @(('UserInstall',1,$regKey,'InstallPath','[APPDIR]','MainFiles' -join [char]9))
    Assert-LabRows Directory @($directories | ForEach-Object { $_.Replace('|',[char]9) })
    Assert-LabRows Shortcut $expectedLinks
    Assert-LabRows Upgrade $newRows
    if (!$embeddedCleanup) {
        Assert-LabRows RegLocator @(('StartupValue',1,$runPath,$runName,$locatorType -join [char]9))
    }
    if ($customLocation) { Assert-LabRows RegLocator @(('InstalledFolder',1,$regKey,'InstallPath',$locatorType -join [char]9)) }
    Assert-LabRows CustomAction $expectedActions
    Close-LabComObject $db
    $db = $null

    Assert-LabDirectory $lab
    [IO.File]::Move($stage,$output)
    $ownsStage = $false
    [pscustomobject]@{
        File = $output
        Version = $version
        Platform = $Platform
        ProductCode = $product
        UpgradeCode = $upgrade
        ComponentId = $component
        PackageCode = $package
        RootLab = $root
        RegistryKey = $regKey
        RunValue = $runName
    }
} finally {
    Close-LabComObject $summary
    Close-LabComObject $db
    Close-LabComObject $installer
    if ($ownsStage -and [IO.File]::Exists($stage)) { [IO.File]::Delete($stage) }
}
