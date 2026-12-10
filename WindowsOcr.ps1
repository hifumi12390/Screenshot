# Developer test runner only. The application calls Windows OCR directly;
# do not package or invoke this script at runtime.
$ErrorActionPreference = 'Stop'
$csc = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('Screenshot-OcrTests-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    $env:TEMP = $scratch
    $env:TMP = $scratch
    $exe = Join-Path $scratch 'OcrTests.exe'
    . (Join-Path $PSScriptRoot 'ocr-test-build.ps1')
    Build-OcrTest $csc $exe
    & $exe
    exit $LASTEXITCODE
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
