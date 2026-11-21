using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ArtkTools.Services;

/// <summary>
/// 关闭 VBS（基于虚拟化的安全）：管理员 PowerShell 先 <c>Set-ExecutionPolicy RemoteSigned</c>，
/// 再执行随包分发的 <c>DG_Readiness_Tool_v3.6.ps1 -Disable</c>。
/// <para>
/// 命令写进临时 .ps1 再提权运行，避免一层层转义引号；输出重定向到日志文件，回来读给界面显示。
/// 关闭后要重启，开机时会出现蓝色提示界面，需要连按 3 次 F3。
/// </para>
/// </summary>
public static class VbsControl
{
    private const string ToolFileName = "DG_Readiness_Tool_v3.6.ps1";

    /// <summary>工具脚本路径：随程序输出到 Assets\DeviceGuard。</summary>
    public static string ToolPath => Path.Combine(AppContext.BaseDirectory, "Assets", "DeviceGuard", ToolFileName);

    public static bool IsAvailable => File.Exists(ToolPath);

    /// <summary>
    /// 跑一遍「Set-ExecutionPolicy RemoteSigned + DG_Readiness_Tool -Disable」。
    /// 返回是否已成功写好禁用配置，<paramref name="report"/> 是脚本输出（失败时给界面看）。
    /// </summary>
    public static bool Disable(out string report)
    {
        report = string.Empty;

        if (!IsAvailable)
        {
            report = "缺少工具脚本：" + ToolPath;
            return false;
        }

        string id = Guid.NewGuid().ToString("N");
        string scriptPath = Path.Combine(Path.GetTempPath(), "nova-vbs-" + id + ".ps1");
        string logPath = Path.Combine(Path.GetTempPath(), "nova-vbs-" + id + ".log");

        try
        {
            File.WriteAllText(scriptPath, BuildScript(logPath), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var startInfo = new ProcessStartInfo("powershell.exe")
            {
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                report = "无法启动管理员 PowerShell";
                return false;
            }

            process.WaitForExit();

            report = ReadLog(logPath);

            // 脚本结尾会打印 "Please reboot the machine, for settings to be applied."
            return report.Contains("Please reboot the machine", StringComparison.OrdinalIgnoreCase);
        }
        catch (Win32Exception)
        {
            // 用户在 UAC 上点了「否」
            report = "已取消提权";
            return false;
        }
        catch (Exception ex)
        {
            report = ex.Message;
            return false;
        }
        finally
        {
            TryDelete(scriptPath);
            TryDelete(logPath);
        }
    }

    /// <summary>拼出给管理员 PowerShell 的脚本：先改执行策略，再调 DG 工具关闭 VBS。</summary>
    internal static string BuildScript(string logPath)
    {
        var builder = new StringBuilder();

        builder.AppendLine("$ErrorActionPreference = 'Continue'");
        builder.AppendLine("$log = '" + logPath.Replace("'", "''") + "'");
        builder.AppendLine("'== Artk Tools 关闭 VBS ==' | Out-File -FilePath $log -Encoding UTF8");
        builder.AppendLine("try {");
        builder.AppendLine("  Set-ExecutionPolicy RemoteSigned -Force -ErrorAction Stop");
        builder.AppendLine("  ('Set-ExecutionPolicy RemoteSigned 完成，当前策略：' + (Get-ExecutionPolicy)) | Out-File -Append -FilePath $log -Encoding UTF8");
        builder.AppendLine("} catch {");
        builder.AppendLine("  ('Set-ExecutionPolicy 失败：' + $_.Exception.Message) | Out-File -Append -FilePath $log -Encoding UTF8");
        builder.AppendLine("}");
        builder.AppendLine("& '" + ToolPath.Replace("'", "''") + "' -Disable *>&1 | Out-File -Append -FilePath $log -Encoding UTF8");
        builder.AppendLine("exit 0");

        return builder.ToString();
    }

    private static string ReadLog(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8).Trim() : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 临时文件删不掉就算了
        }
    }
}
