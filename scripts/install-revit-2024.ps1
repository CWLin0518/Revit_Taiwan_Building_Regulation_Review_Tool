# 相容舊指令：轉呼叫 install-revit.ps1 部署到 Revit 2024。其他版本用 install-revit.ps1 -RevitVersion <版本>。
& (Join-Path $PSScriptRoot 'install-revit.ps1') -RevitVersion 2024 @args
exit $LASTEXITCODE
