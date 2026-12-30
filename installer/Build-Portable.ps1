#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('x64','x86')][string]$Platform='x64',
    [string]$AppPath,
    [string]$OutputDirectory
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stem=if($Platform -eq 'x86'){'DefuSnap-x86'}else{'DefuSnap'}
if(!$AppPath){$AppPath=Join-Path $PSScriptRoot "..\dist\$stem.exe"}
$app=Get-Item -LiteralPath $AppPath
$info=$app.VersionInfo
$version='{0}.{1}.{2}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart
if($info.ProductName -ne '一得截图工具' -or [version]$version -lt [version]'2.1.0'){throw '请选择支持移动历史路径的程序。'}
$channel=if($info.ProductVersion -in '2.5.0-preview','2.7.0-preview'){'测试版'}
    elseif($info.ProductVersion -eq "$version-preview"){'试用版'}
    elseif($info.ProductVersion -eq $version -and !$info.IsPreRelease){'正式版'}
    else{throw '程序版本信息不一致。'}
$pe=[IO.BinaryReader]::new($app.OpenRead())
try{
    $pe.BaseStream.Position=0x3c
    $pe.BaseStream.Position=$pe.ReadUInt32()
    $machine=if($Platform -eq 'x86'){0x14c}else{0x8664}
    if($pe.ReadUInt32() -ne 0x4550 -or $pe.ReadUInt16() -ne $machine){throw "程序与 $Platform 不匹配。"}
}finally{$pe.Dispose()}
if(!$OutputDirectory){$OutputDirectory=$app.DirectoryName}
$dir=[IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
$target=Join-Path $dir "$stem.zip"
$temp=Join-Path $dir ([guid]::NewGuid().ToString('N')+'.zip')
$guide=Get-Item -LiteralPath "$PSScriptRoot\..\src\Guide.txt"
$notes=Get-Item -LiteralPath "$PSScriptRoot\..\docs\一得截图工具-$version-更新内容介绍.txt"
foreach($text in $guide,$notes){
    $heading=Get-Content -LiteralPath $text.FullName -Encoding UTF8 -TotalCount 1
    if(!$heading -or !$heading.Contains("$version $channel")){throw '程序和说明文档版本不一致。'}
}
try{
    # Explicit files only. A previous extraction can contain private history and settings.
    $zip=[IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
    try{
        $folder="$stem/"
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$app.FullName,$folder+"$stem.exe")
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$guide.FullName,$folder+"一得截图工具-$version-使用说明书.txt")
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$notes.FullName,$folder+$notes.Name)
        [void]$zip.CreateEntry($folder+"DefuSnap.portable")
    }finally{$zip.Dispose()}
    if([IO.File]::Exists($target)){[IO.File]::Replace($temp,$target,[System.Management.Automation.Language.NullString]::Value)}
    else{[IO.File]::Move($temp,$target)}
    Write-Output $target
}finally{if([IO.File]::Exists($temp)){[IO.File]::Delete($temp)}}
