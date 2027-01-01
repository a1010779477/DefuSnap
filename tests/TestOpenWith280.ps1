#requires -Version 5.1
# Check the actual MSI without installing, launching or writing to HKCU.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Msi)
Set-StrictMode -Version 2
$ErrorActionPreference='Stop'
$path=(Resolve-Path -LiteralPath $Msi).Path
. "$PSScriptRoot\..\installer\Setup.ps1"
$info=Get-DefuPackageInfo $path
$arch=switch($info.Template.Split(';')[0]){'Intel'{'x86'} 'x64'{'x64'} default{throw 'unexpected architecture'}}
if($info.ProductVersion -ne '2.8.0' -or $info.SecureCustomProperties.Split(';') -cnotcontains 'EXISTINGIMAGEHANDLER'){throw 'unexpected package metadata'}
$expectedFamily=if($arch -eq 'x86'){'{4A5695BE-4D16-4BEF-BA72-19AF4CE25DFF}'}else{'{6B5C281C-0D03-4FE8-8EA2-66BA6D7713D4}'}
$expectedTitle=if($arch -eq 'x86'){'一得截图工具 (32 位)'}else{'一得截图工具'}
if($info.UpgradeCode -ne $expectedFamily -or $info.ProductName -cne $expectedTitle){throw 'wrong installer family or product name'}
$installKey=if($arch -eq 'x86'){'Software\DefuSnap\Installer-x86'}else{'Software\DefuSnap\Installer'}
$progId="DefuSnap.$arch.Image"
$installer=$database=$null
function Confirm-DefuTableRow([string]$Table,[string]$Column,[string]$Key,[hashtable]$Expected){
    $view=$row=$null
    $fields=@($Expected.Keys)
    $sql=('SELECT %'+($fields -join '%, %')+'% FROM %'+$Table+'% WHERE %'+$Column+"% = '$Key'").Replace([char]'%',[char]96)
    try{
        $view=$database.OpenView($sql)
        [void]$view.Execute()
        $row=$view.Fetch()
        if(!$row){throw "missing $Table/$Key"}
        for($i=0;$i -lt $fields.Count;$i++){
            $field=$fields[$i]
            $actual=$row.StringData($i+1)
            if($actual -cne $Expected[$field]){throw "$Table/$Key/$field incorrect: $actual"}
        }
    }finally{
        if($view){[void]$view.Close()}
        foreach($obj in $row,$view){if($obj){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)}}
    }
}
try{
    $installer=New-Object -ComObject WindowsInstaller.Installer
    $database=$installer.OpenDatabase($path,0)
    $app='Software\Classes\Applications\DefuSnap.exe'
    $command='"[#DefuSnap.exe]" --open-with "%1"'
    Confirm-DefuTableRow Registry Registry UserInstall @{Root='1';Key=$installKey;Name='InstallPath';Value='[APPDIR]';Component_='MainFiles'}
    Confirm-DefuTableRow CustomAction Action CleanupStartup @{Target='"[APPDIR]DefuSnap.exe" "DefuSnap"'}
    Confirm-DefuTableRow Registry Registry ImageMulti @{Root='1';Key="Software\Classes\$progId\shell\open";Name='MultiSelectModel';Value='Player'}
    Confirm-DefuTableRow File File 'DefuSnap.exe' @{FileName='DefuSnap.exe';Version='2.8.0.0'}
    Confirm-DefuTableRow AppSearch Property EXISTINGIMAGEHANDLER @{Signature_='ExistingImageCommand'}
    Confirm-DefuTableRow RegLocator Signature_ ExistingImageCommand @{Key="$app\shell\open\command";Root='1';Name=''}
    Confirm-DefuTableRow Component Component ImageHandler @{Condition='NOT EXISTINGIMAGEHANDLER';KeyPath='OpenCommand'}
    Confirm-DefuTableRow Registry Registry OpenCommand @{Root='1';Key="$app\shell\open\command";Name='';Value=$command;Component_='ImageHandler'}
    Confirm-DefuTableRow Registry Registry ImageOpen @{Root='1';Key="Software\Classes\$progId\shell\open\command";Name='';Value=$command;Component_='MainFiles'}
    foreach($ext in 'png','jpg','jpeg','bmp','gif','tif','tiff'){
        $menu="Software\Classes\SystemFileAssociations\.$ext\shell\$progId"
        Confirm-DefuTableRow Registry Registry "Menu_$ext" @{Root='1';Key=$menu;Name='MUIVerb';Value=("用"+$info.ProductName+"打开")}
        Confirm-DefuTableRow Registry Registry "MenuMulti_$ext" @{Root='1';Key=$menu;Name='MultiSelectModel';Value='Player'}
        Confirm-DefuTableRow Registry Registry "MenuOpen_$ext" @{Root='1';Key="$menu\command";Name='';Value=$command;Component_='MainFiles'}
        Confirm-DefuTableRow Registry Registry "Supports_$ext" @{Root='1';Key="$app\SupportedTypes";Name=".$ext";Component_='ImageHandler'}
        Confirm-DefuTableRow Registry Registry "Offer_$ext" @{Root='1';Key="Software\Classes\.$ext\OpenWithProgids";Name=$progId;Component_='MainFiles'}
    }
    Write-Output "PASS $arch Open With: commands, existing registration guard, 7 SupportedTypes and 7 OpenWithProgids and 7 multi-select verbs"
}finally{
    foreach($obj in $database,$installer){if($obj){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)}}
}
