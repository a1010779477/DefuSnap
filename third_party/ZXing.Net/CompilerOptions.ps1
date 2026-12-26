# ZXing.Net 0.16.11, lib/net48. Use the same embedded decoder in the app and regressions.
$dll=Join-Path $PSScriptRoot 'zxing.dll'
if((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne '52F00A43F9574A411009899A6236F3EFB5B597FBAE0F3163DFEC9CBB0C1F4D38'){
    throw 'Unexpected ZXing.Net binary'
}
"/reference:$dll"
"/resource:$dll,Defu.zxing.dll"
"/resource:$PSScriptRoot\NOTICE.txt,Defu.ZXing.NOTICE.txt"
"/resource:$PSScriptRoot\LICENSE.txt,Defu.ZXing.LICENSE.txt"
