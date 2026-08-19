$ErrorActionPreference = 'Stop'

$sourceRoot = Join-Path $PSScriptRoot 'src'
$outputRoot = Join-Path $PSScriptRoot 'dist'
$output = Join-Path $outputRoot 'MortalShell2-TimeSaver.exe'
$manifest = Join-Path $sourceRoot 'trainer.manifest'
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "Built-in 64-bit C# compiler not found: $compiler"
}

New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null

& $compiler /nologo /target:winexe /platform:x64 /optimize+ `
    /win32manifest:$manifest `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    /out:$output `
    (Join-Path $sourceRoot 'MortalShell2Trainer.cs') `
    (Join-Path $sourceRoot 'MovementHook.cs') `
    (Join-Path $sourceRoot 'PlayerStatsController.cs') `
    (Join-Path $sourceRoot 'InventoryController.cs') `
    (Join-Path $sourceRoot 'GameFunctionController.cs') `
    (Join-Path $sourceRoot 'TarstoneController.cs')

if ($LASTEXITCODE -ne 0) {
    throw "C# compiler exited with code $LASTEXITCODE"
}

Get-Item -LiteralPath $output | Select-Object FullName, Length, LastWriteTime
Get-FileHash -LiteralPath $output -Algorithm SHA256
