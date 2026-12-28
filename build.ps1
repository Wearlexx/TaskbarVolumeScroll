$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $scriptDir

$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    Write-Error "Не найден компилятор csc.exe по пути: $csc"
    exit 1
}

$refs = @(
    "System.Windows.Forms.dll",
    "System.Drawing.dll"
)

$refArgs = $refs | ForEach-Object { "/reference:$_" }
$sources = Get-ChildItem -Path $scriptDir -Filter "*.cs" | ForEach-Object { $_.FullName }

Write-Host "Компиляция TaskbarVolumeScroll.exe..."
& $csc /nologo /target:winexe /optimize+ /platform:x64 /out:"$scriptDir\TaskbarVolumeScroll.exe" $refArgs $sources

if ($LASTEXITCODE -ne 0) {
    Write-Error "Ошибка компиляции (код $LASTEXITCODE)."
    exit $LASTEXITCODE
}

Write-Host "Готово: $scriptDir\TaskbarVolumeScroll.exe"
