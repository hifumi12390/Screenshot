# インストールとデータ移行

最新版の入手方法と動作環境は、[Screenshotの利用ガイド](../README.md#インストール)をご覧ください。インストール先は `%LOCALAPPDATA%\Programs\Screenshot` です。通常は管理者権限なしでインストールできます。

## ポータブル版から移行する

ポータブル版の設定や保存画像を引き継ぐ場合は、両方のScreenshotを終了してください。MSIでインストールしたあと、初回起動の前にPowerShellで次のコマンドを実行します。最後のパスは、ポータブル版の `Screenshot.exe` があるフォルダーに置き換えてください。

```powershell
$app = Join-Path $env:LOCALAPPDATA 'Programs\Screenshot'
& "$app\ocr-runtime\python.exe" -I -B "$app\migrate-portable.py" 'C:\My portable Screenshot'
```

この操作では設定と、`Captures` フォルダー直下の画像をコピーします。元のデータや、移行先にある同名のファイルは変更しません。保存先を別フォルダーに設定していた場合は、その設定を引き継ぎます。別フォルダーの画像自体はコピーしません。

## コマンドでインストールする

無人インストールの前に、[同梱されるMicrosoftコードの利用条件](MICROSOFT-CODE-TERMS.txt)を確認してください。同意する場合は、次のコマンドを使います。

```powershell
msiexec /i .\Screenshot-1.0.3-x64.msi /qn /norestart SCREENSHOT_ACCEPT_MS_CODE=1
```

[ソースからのビルド手順](BUILD.md)
