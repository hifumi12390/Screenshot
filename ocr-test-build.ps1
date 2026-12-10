# Kept in one place so the standalone and full build compile the same test.
function Build-OcrTest([string]$Compiler,[string]$OutputExe) {
    $sources = 'OcrTests.cs','LocalOcr.cs','PaddleOcr.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
    & $Compiler /nologo /langversion:5 /codepage:65001 /warnaserror /optimize+ /platform:x64 /target:exe "/out:$OutputExe" @sources
    if($LASTEXITCODE){throw "OcrTests compilation failed: $LASTEXITCODE"}
}
