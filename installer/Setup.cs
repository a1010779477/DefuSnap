using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("一得截图工具安装程序")]
[assembly: AssemblyProduct("一得截图工具")]

internal static class Setup
{
    private const string Title = InstallLocation.Product+" · 安装程序";
    private static string requested;
    private static bool quiet;
    private static readonly Assembly Self = typeof(Setup).Assembly;

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiQueryProductState(string product);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiGetProductInfo(string product, string property, StringBuilder value, ref int length);

    private static string Info(string product, string name)
    {
        int size = 512;
        var text = new StringBuilder(size);
        if (MsiGetProductInfo(product, name, text, ref size) != 0)
            throw new InvalidOperationException("无法读取旧版的安装信息，请检查 Windows Installer 服务。");
        return text.ToString();
    }

    private static void Notify(string message, bool error)
    {
        if (!quiet) MessageBox.Show(message, Title, MessageBoxButtons.OK,
            error ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private static string Extract(string folder, string resource, string filename)
    {
        if (Path.GetFileName(filename) != filename || filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !filename.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包文件名无效。");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, filename);
        using (var stream = Self.GetManifestResourceStream(resource))
        using (var zip = new DeflateStream(stream, CompressionMode.Decompress))
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            zip.CopyTo(output);
        return path;
    }

    private static int Install(string path, string options, bool silent)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
            "/i \"" + path + "\" /norestart " + options + (silent ? " /qn" : ""));
        start.UseShellExecute = false;
        start.WorkingDirectory = Path.GetDirectoryName(path);
        using (var process = Process.Start(start))
        {
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    private static bool Success(int code) { return code == 0 || code == 3010; }

    private static int Run(string dir)
    {
        // Each line describes one embedded package: ProductCode, version, platform, resource.
        string[] current;
        string[] old = null;
        using (var reader = new StreamReader(Self.GetManifestResourceStream("packages")))
        {
            current = reader.ReadLine().Split('|');
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var row = line.Split('|');
                if (MsiQueryProductState(row[0]) != 5) continue;
                if (Info(row[0], "VersionString") != row[1] || old != null)
                    throw new InvalidOperationException("旧版安装记录不一致，已停止升级。");
                old = row;
            }
        }
        string name = "DefuSnap-" + current[1] + "-" + current[2] + ".msi";
        if (MsiQueryProductState(current[0]) == 5)
        {
            if (requested != null) throw new InvalidOperationException("已安装此版本。更换位置请先卸载，再重新安装。");
            return Install(Extract(dir, current[3], name), "", quiet);
        }
        string before=InstallLocation.Existing;
        string path=requested??before??InstallLocation.Default;
        if(!quiet){
            using(var picker=new InstallLocation(path,current[1],current[2],before!=null || old!=null)){
                if(picker.ShowDialog()!=DialogResult.OK)return 1602;
                path=picker.Selected;
            }
        }else path=InstallLocation.ValidateDirectory(path);
        string options="APPDIR=\""+path+"\" YIDESELECTED=1";
        string msi=Extract(dir,current[3],name);
        if(old==null){
            int installed=Install(msi,options,quiet);
            if(Success(installed))InstallLocation.FollowMove(before,path);
            return installed;
        }

        string legacy = Extract(Path.Combine(dir, "previous"), old[3], Info(old[0], "PackageName"));
        if (!quiet && MessageBox.Show("将一得截图工具 " + old[1] + " 升级到 " + current[1] +
            "（" + current[2] + "）？\r\n\r\n安装程序会自动处理旧版，保留设置、历史截图和自定义贴画。",
            Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return 1602;

        // Use Windows Installer to remove just this registered legacy product.
        // The corrected copy retains its ProductCode and component identities.
        if (MsiQueryProductState(old[0]) != 5) return 1618;
        int removed = Install(legacy, "REMOVE=ALL REINSTALLMODE=vomus DEFUSNAPUPGRADE=1", true);
        if (!Success(removed)) return removed;
        if (MsiQueryProductState(old[0]) == 5) return 1603;
        int result = 1603;
        try
        {
            result = Install(msi, options, true);
            if (Success(result) && MsiQueryProductState(current[0]) != 5) result = 1603;
        }
        finally
        {
            // The legacy workaround spans two transactions. On a failed second
            // transaction offer the old working application again, with fixed maintenance.
            if (!Success(result) && MsiQueryProductState(current[0]) != 5)
            {
                int rollback = Install(legacy, "", true);
                throw new InvalidOperationException("新版安装失败，错误码 " + result + "。" +
                    (Success(rollback) ? "已恢复旧版程序。" : "旧版恢复失败，错误码 " + rollback + "。请重新运行安装程序。"));
            }
        }
        if (Success(result))
        {
            InstallLocation.FollowMove(before,path);
            if (removed == 3010) result = 3010;
            Notify("已更新到一得截图工具 " + current[1] + "。" +
                (result == 3010 ? "请重启电脑后使用。" : "可从桌面或开始菜单打开。"), false);
        }
        return result;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        foreach(string arg in args){
            if(!quiet&&String.Equals(arg,"/quiet",StringComparison.OrdinalIgnoreCase))quiet=true;
            else if(requested==null&&arg.StartsWith("/dir=",StringComparison.OrdinalIgnoreCase))requested=arg.Substring(5);
            else return 1639;
        }
        Application.EnableVisualStyles();
        string dir = Path.Combine(Path.GetTempPath(), "DefuSnap-" + Guid.NewGuid().ToString("N"));
        try
        {
            bool first;
            using (var gate = new Mutex(true, @"Local\DefuSnap.Setup.12CADBB3", out first))
            {
                if (!first) { Notify("另一个安装程序正在运行。", true); return 1618; }
                Mutex running;
                while (Mutex.TryOpenExisting(InstallLocation.MainMutex, out running))
                {
                    running.Dispose();
                    if (quiet) return 1618;
                    if (MessageBox.Show("请先右击系统托盘中的"+InstallLocation.Product+"，选择「退出」，再点「重试」。",
                        Title, MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) != DialogResult.Retry)
                        return 1602;
                }
                int code = Run(dir);
                if (!Success(code) && code != 1602)
                    Notify("安装未完成，Windows Installer 错误码 " + code + "。" +
                        (code == 1618 ? "请等待其他安装完成后再试。" : "请检查安装记录后重试。"), true);
                return code;
            }
        }
        catch (Exception ex) { Notify(ex.Message, true); return 1603; }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
