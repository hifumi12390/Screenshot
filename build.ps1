param([string]$OutputDir=(Join-Path $PSScriptRoot 'bin\build'),[switch]$RunUiTests,[switch]$RunCaptureWorkflow,[switch]$RunHdrTests)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
 $out=[IO.Path]::GetFullPath($OutputDir)
 if($out.TrimEnd('\') -eq $PSScriptRoot.TrimEnd('\')){throw 'Choose a separate output directory, such as bin/build.'}
 [void][IO.Directory]::CreateDirectory($out)
 $env:TEMP=$out; $env:TMP=$out
 $c=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
 $flags=@('/nologo','/codepage:65001','/warnaserror','/optimize+','/platform:x64')
 $wpf=Join-Path (Split-Path $c) 'WPF'
 $imageRefs=@('/reference:System.Xaml.dll','/reference:System.Web.Extensions.dll',"/reference:$(Join-Path $wpf 'WindowsBase.dll')","/reference:$(Join-Path $wpf 'PresentationCore.dll')")
 $appIcons=@('/win32icon:assets\Screenshot.ico','/resource:assets\Screenshot.ico,Screenshot.ico')
 & $c @flags /target:exe "/out:$out\GeometryTests.exe" GeometryTests.cs Selection.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}; & "$out\GeometryTests.exe"
 if($LASTEXITCODE){exit $LASTEXITCODE}
 & $c @flags @imageRefs /target:exe "/out:$out\CoreTests.exe" CoreTests.cs Core.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}; & "$out\CoreTests.exe"
 if($LASTEXITCODE){exit $LASTEXITCODE}
 & $c @flags /target:exe "/out:$out\ClipboardTest.exe" ClipboardTest.cs Clip.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}
 & $c @flags /target:exe /win32manifest:app.manifest "/out:$out\Fixture.exe" Fixture.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}
 & $c @flags /target:winexe "/out:$out\PasteReceiver.exe" PasteReceiver.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}
 & $c @flags /target:exe "/out:$out\EditorTests.exe" EditorTests.cs EditorDocument.cs EmojiGlyphs.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}; & "$out\EditorTests.exe"
 if($LASTEXITCODE){exit $LASTEXITCODE}
 $appSources=@('App.cs','AppUpdates.cs','CaptureHotkeys.cs','HomeUi.cs','FluentUi.cs','SettingsPane.cs','NativeFolderDialog.cs','Selection.cs','Core.cs','Clip.cs','EditorPane.cs','EditorDocument.cs','EmojiGlyphs.cs','ShapePalette.cs','LocalOcr.cs','PaddleOcr.cs','PaintBridge.cs','ShareBridge.cs','HdrCapture.cs')
 & $c @flags @imageRefs @appIcons /target:exe /main:EditorUiTests /win32manifest:app.manifest "/out:$out\EditorUiTests.exe" EditorUiTests.cs @appSources
 if($LASTEXITCODE){exit $LASTEXITCODE}
 & $c @flags @imageRefs @appIcons /target:exe /main:EditorSafetyTests /win32manifest:app.manifest "/out:$out\EditorSafetyTests.exe" EditorSafetyTests.cs @appSources
 if($LASTEXITCODE){exit $LASTEXITCODE}; & "$out\EditorSafetyTests.exe"
 if($LASTEXITCODE){exit $LASTEXITCODE}
 if($RunUiTests){& "$out\EditorUiTests.exe"; if($LASTEXITCODE){exit $LASTEXITCODE}}
 if($RunCaptureWorkflow){
  $safeSources=@($appSources | Where-Object {$_ -ne 'HdrCapture.cs'})
  & $c @flags @imageRefs @appIcons /define:CAPTURE_WORKFLOW_TEST /target:exe /main:CaptureWorkflowTests /win32manifest:app.manifest "/out:$out\CaptureWorkflowTests.exe" CaptureWorkflowTests.cs @safeSources
  if($LASTEXITCODE){exit $LASTEXITCODE}; & "$out\CaptureWorkflowTests.exe"
  if($LASTEXITCODE){exit $LASTEXITCODE}
 }

 if($RunHdrTests){
  & $c @flags @imageRefs /target:winexe /win32manifest:app.manifest "/out:$out\HdrCaptureTests.exe" HdrCaptureTests.cs HdrCapture.cs Core.cs
  if($LASTEXITCODE){exit $LASTEXITCODE}
  & "$out\HdrCaptureTests.exe" | Out-Host
  if($LASTEXITCODE){exit $LASTEXITCODE}
 }
 & $c @flags @imageRefs /target:exe "/out:$out\UpdateTests.exe" UpdateTests.cs AppUpdates.cs Core.cs installer\ReleaseVersion.cs
 if($LASTEXITCODE){exit $LASTEXITCODE}; & "$out\UpdateTests.exe"
 if($LASTEXITCODE){exit $LASTEXITCODE}
 . (Join-Path $PSScriptRoot 'ocr-test-build.ps1')
 Build-OcrTest $c "$out\OcrTests.exe"
 & $c @flags @imageRefs @appIcons /target:winexe /win32manifest:app.manifest "/out:$out\Screenshot.exe" installer\ReleaseVersion.cs @appSources
 exit $LASTEXITCODE
} finally {Pop-Location}
