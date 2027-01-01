#requires -Version 5.1
<#
.SYNOPSIS
    用 .NET Framework 编译并运行核心回归测试。默认测试本机可运行的所有架构。
.DESCRIPTION
    使用合成图片和独立的临时设置文件，不启动截图程序，不访问桌面或剪贴板。
    需要 Windows、.NET Framework 4.8，以及 tests 目录的写入权限。
.EXAMPLE
    .\tests\TestCore.ps1
.EXAMPLE
    .\tests\TestCore.ps1 -Platform x86
#>
[CmdletBinding()]
param([ValidateSet('all','x64','x86')][string]$Platform='all')

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$barcode = & "$PSScriptRoot\..\third_party\ZXing.Net\CompilerOptions.ps1"
$platforms = if ($Platform -ne 'all') {
    if ($Platform -eq 'x64' -and ![Environment]::Is64BitOperatingSystem) { throw '需要 64 位 Windows 才能运行 x64 测试。' }
    $Platform.ToLowerInvariant()
} elseif ([Environment]::Is64BitOperatingSystem) { 'x64','x86' } else { 'x86' }

$src = Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$sources = (Get-ChildItem -LiteralPath $src -Filter '*.cs' -File).FullName
$test = @('TestCore.cs','TestEditor.cs','TestToolPreferences.cs','TestHistory.cs','TestV140.cs','TestPinStack.cs','TestClipboardPin.cs','TestGlobalHotkeys.cs','TestLayout.cs',
    'TestEditor210.cs','TestLong210.cs','TestAutoPan.cs','TestWordPan.cs','TestFastPan.cs','TestPins210.cs','TestHistory210.cs','TestLens220.cs','TestLong220.cs','TestTheme220.cs','TestPreferences220.cs','TestTimeWatermark.cs','TestWatermarkCapture.cs','TestCustomWatermark.cs','TestWatermarkImages.cs','TestOtherWatermark.cs',
    'TestCapture230.cs','TestHotkeys230.cs','TestPins230.cs','TestTransforms230.cs','TestMarkDialog230.cs',
    'TestQuickSetting240.cs','TestQuickCapture240.cs','TestHotkeyUi250.cs','TestRack250.cs','TestRepair250.cs','TestTextRepair250.cs',
    'TestArrow250.cs','TestArrowHistory250.cs','TestNumber250.cs','TestNumberHistory250.cs',
    'TestCodeDots250.cs','TestDistanceArrow250.cs','TestFineRotate250.cs','TestHotGestures250.cs','TestBall260.cs','TestOcr260.cs','TestEditor260.cs',
    'TestRepairZoom260.cs','TestRepairLasso260.cs','TestTextRepair260.cs','TestEditor270.cs','TestMosaic270.cs','TestRepair270.cs','TestBarcode270.cs',
    'TestOpen280.cs','TestShelfOcr280.cs','TestHighlighter280.cs','TestCollageEdit280.cs','TestWindowImageDrop280.cs','TestTaskbarDrop280.cs','TestTrayCollage280.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$manifest = [IO.File]::ReadAllText((Join-Path $src 'DefuSnap.manifest'))
if (!$manifest.Contains('processorArchitecture="amd64"')) { throw '应用清单架构不符合预期。' }

foreach ($arch in $platforms) {
    $framework = if ($arch -eq 'x64') { 'Framework64' } else { 'Framework' }
    $runtime = Join-Path $env:windir "Microsoft.NET\$framework\v4.0.30319"
    $compiler = Join-Path $runtime 'csc.exe'
    $refs = 'UIAutomationClient','UIAutomationTypes','WindowsBase' | ForEach-Object {
        "/reference:$runtime\WPF\$_.dll"
    }
    $name = 'core-' + [Guid]::NewGuid().ToString('N')
    $stage = Join-Path $PSScriptRoot $name
    $oldTemp = $env:TEMP
    $oldTmp = $env:TMP
    New-Item -Path $stage -ItemType Directory | Out-Null
    try {
        $env:TEMP = $env:TMP = $stage
        # Keep default paths used by UI tests inside the disposable test directory.
        [IO.File]::WriteAllText((Join-Path $stage 'DefuSnap.portable'),'')
        [void][IO.Directory]::CreateDirectory((Join-Path $stage 'Data'))
        $xml = if ($arch -eq 'x86') {
            $manifest.Replace('processorArchitecture="amd64"','processorArchitecture="x86"')
        } else { $manifest }
        $exe = Join-Path $stage 'TestCore.exe'
        $appManifest = Join-Path $stage 'TestCore.manifest'
        [IO.File]::WriteAllText($appManifest,$xml,[Text.UTF8Encoding]::new($false))
        & $compiler /nologo /codepage:65001 /define:TEST_LAYOUT /unsafe+ /optimize+ /target:exe /main:DefuSnap.TestCore "/platform:$arch" "/out:$exe" "/win32manifest:$appManifest" "/resource:$src\Brand.png,Defu.Brand.png" "/resource:$src\Author.jpg,Defu.Author.jpg" "/resource:$src\Group.jpg,Defu.Group.jpg" "/resource:$src\Guide.txt,Defu.Guide.txt" /reference:System.Security.dll @barcode @refs $sources @test
        if ($LASTEXITCODE) { throw "$arch 编译失败。" }
        # Keep the private desktop test separate from previous UI and COM threads.
        & $exe $arch --tray-collage
        if ($LASTEXITCODE) { throw "$arch 任务栏多图窗口测试失败。" }
        & $exe $arch
        if ($LASTEXITCODE) { throw "$arch 测试失败。" }
    } finally {
        $env:TEMP = $oldTemp
        $env:TMP = $oldTmp
        $resolved = (Resolve-Path -LiteralPath $stage).Path
        if ($resolved -ne $stage -or (Split-Path -Parent $resolved) -ne $PSScriptRoot -or
            ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            @(Get-ChildItem -LiteralPath $resolved -Force -Recurse -Attributes ReparsePoint).Count) {
            throw "临时目录路径异常，已跳过清理。$stage"
        }
        Remove-Item -LiteralPath $resolved -Force -Recurse
    }
}
