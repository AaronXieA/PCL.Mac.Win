using System.Diagnostics;
using System.IO;
using System.Text;

namespace Pcl.Windows.App;

internal static class UpdateInstaller
{
    // Run outside the application directory so Windows can replace the running files after exit.
    public static void Start(string stage)
    {
        string install = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string exe = Path.Combine(install, "PCL.Windows.exe");
        if (!File.Exists(exe) || Path.GetPathRoot(install) == install)
            throw new IOException("请从独立的启动器目录运行更新。");
        string script = """
            $ErrorActionPreference = 'Stop'
            $stage = $env:PCL_UPDATE_STAGE
            $install = $env:PCL_UPDATE_INSTALL
            $backup = Join-Path (Split-Path $stage -Parent) 'backup'
            $log = Join-Path (Split-Path $stage -Parent) 'update.log'
            $done = [System.Collections.Generic.List[object]]::new()
            try {
                Get-Process -Id ([int]$env:PCL_UPDATE_PID) -ErrorAction SilentlyContinue | Wait-Process
                New-Item -ItemType Directory -Path $backup -Force | Out-Null
                foreach ($file in Get-ChildItem -LiteralPath $stage -Recurse -File) {
                    $relative = $file.FullName.Substring($stage.Length).TrimStart('\')
                    $target = Join-Path $install $relative
                    $saved = Join-Path $backup $relative
                    $exists = Test-Path -LiteralPath $target
                    if ($exists) {
                        New-Item -ItemType Directory -Path (Split-Path $saved -Parent) -Force | Out-Null
                        Copy-Item -LiteralPath $target -Destination $saved -Force
                    }
                    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
                    $done.Add(@{ Target = $target; Saved = $saved; Existed = $exists })
                    Copy-Item -LiteralPath $file.FullName -Destination $target -Force
                }
                Start-Process -FilePath (Join-Path $install 'PCL.Windows.exe') -WorkingDirectory $install
                'Update completed' | Set-Content -LiteralPath $log
            } catch {
                $_ | Out-String | Set-Content -LiteralPath $log
                for ($i = $done.Count - 1; $i -ge 0; $i--) {
                    $item = $done[$i]
                    try {
                        if ($item.Existed) { Copy-Item -LiteralPath $item.Saved -Destination $item.Target -Force }
                        elseif (Test-Path -LiteralPath $item.Target) { Remove-Item -LiteralPath $item.Target -Force }
                    } catch { $_ | Out-String | Add-Content -LiteralPath $log }
                }
                Add-Type -AssemblyName PresentationFramework
                [System.Windows.MessageBox]::Show("更新失败。日志：$log", 'PCL.Mac.Win') | Out-Null
            }
            """;
        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath() };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }) info.ArgumentList.Add(arg);
        info.Environment["PCL_UPDATE_STAGE"] = Path.GetFullPath(stage);
        info.Environment["PCL_UPDATE_INSTALL"] = install;
        info.Environment["PCL_UPDATE_PID"] = Environment.ProcessId.ToString();
        Process.Start(info)?.Dispose();
    }
}
