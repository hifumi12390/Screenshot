using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;

internal static class PaintBridge {
    internal static void Open(Bitmap bitmap) {
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (String.IsNullOrWhiteSpace(local)) throw new IOException("ローカル データ フォルダーを取得できません。");
        // Invoke the registered Windows Paint execution alias, never an executable from PATH.
        string paint=Path.Combine(local,"Microsoft","WindowsApps","mspaint.exe");
        if (!File.Exists(paint)||(File.GetAttributes(paint)&FileAttributes.ReparsePoint)==0)
            throw new IOException("Windows のペイント実行エイリアスが見つかりません。");
        // Paint may finish reading asynchronously and may save edits back to this working copy.
        // Keep it separate from both the captured original and the open document.
        string path=CaptureCore.SavePng(bitmap,Path.Combine(local,"Screenshot","Paint"));
        try {
            using(var process=Process.Start(new ProcessStartInfo{FileName=paint,Arguments="\""+path+"\"",UseShellExecute=true})) { }
        } catch { CaptureCore.RequireUnlinked(path);File.Delete(path);throw; }
    }
}
