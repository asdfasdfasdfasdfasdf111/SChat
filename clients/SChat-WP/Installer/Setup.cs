// SChat 安装程序（单文件，WinForms + .NET Framework 4.x）
//
// 用户视角：双击 SChat-Setup.exe → 它在自己的界面里依次做三件事，然后自己消失：
//   1. 检查 .NET 8 桌面运行时 / Windows App Runtime，缺了就静默装上（显示进度）
//   2. 把自己体内带的程序包解到 %LOCALAPPDATA%\SChat
//   3. 拉起 SChat.exe，删掉临时文件，最后把自己的 SETUP 也删掉
//
// 为什么用 .NET Framework 4.x + WinForms：安装程序本身不能有依赖。
// 用 .NET 8 写的安装程序需要先装 .NET 8 才能跑——那就成了"先装驱动再装本体"，用户要的正好相反。
//
// 语法注意：这里刻意只用 C# 5 的写法（CI 用 .NET Framework 自带的 csc.exe 编，
// 它只认到 C# 5）：不用字符串插值、不用 ?. 、不用表达式体成员。
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SChatInstaller
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallForm());
        }
    }

    internal sealed class InstallForm : Form
    {
        // 包里那个 zip 的资源名（CI 用 csc /resource:SChat-WP.zip,SChatApp.zip 打进来）
        private const string PayloadResource = "SChatApp.zip";

        private static readonly Color Bg = Color.Black;
        private static readonly Color PanelC = Color.FromArgb(255, 22, 22, 22);
        private static readonly Color Accent = Color.FromArgb(255, 27, 161, 226);
        private static readonly Color Subtle = Color.FromArgb(255, 154, 154, 154);

        private readonly Label _title;
        private readonly Label _status;
        private readonly ProgressBar _bar;
        private readonly TextBox _log;
        private readonly Button _go;
        private readonly Button _close;
        private bool _busy;

        public InstallForm()
        {
            Text = "SChat 安装程序";
            ClientSize = new Size(520, 380);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);

            _title = new Label();
            _title.Text = "SChat";
            _title.Font = new Font("Segoe UI Light", 30f);
            _title.ForeColor = Color.White;
            _title.AutoSize = true;
            _title.Location = new Point(28, 20);
            Controls.Add(_title);

            var sub = new Label();
            sub.Text = "Windows 10 / 11 · 一键安装";
            sub.ForeColor = Subtle;
            sub.AutoSize = true;
            sub.Location = new Point(34, 74);
            Controls.Add(sub);

            var line = new Panel();
            line.BackColor = Color.FromArgb(60, 255, 255, 255);
            line.Location = new Point(30, 104);
            line.Size = new Size(460, 1);
            Controls.Add(line);

            _status = new Label();
            _status.Text = "准备就绪。点「安装」开始。";
            _status.ForeColor = Color.White;
            _status.AutoSize = false;
            _status.Location = new Point(30, 120);
            _status.Size = new Size(460, 22);
            Controls.Add(_status);

            _bar = new ProgressBar();
            _bar.Location = new Point(30, 148);
            _bar.Size = new Size(460, 8);
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            Controls.Add(_bar);

            _log = new TextBox();
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BackColor = PanelC;
            _log.ForeColor = Subtle;
            _log.BorderStyle = BorderStyle.None;
            _log.Location = new Point(30, 170);
            _log.Size = new Size(460, 130);
            _log.Font = new Font("Consolas", 8.5f);
            Controls.Add(_log);

            _go = new Button();
            _go.Text = "安装";
            _go.Font = new Font("Segoe UI", 11f);
            _go.FlatStyle = FlatStyle.Flat;
            _go.FlatAppearance.BorderSize = 0;
            _go.BackColor = Accent;
            _go.ForeColor = Color.White;
            _go.Location = new Point(30, 315);
            _go.Size = new Size(300, 40);
            _go.Click += delegate { StartInstall(); };
            Controls.Add(_go);

            _close = new Button();
            _close.Text = "退出";
            _close.FlatStyle = FlatStyle.Flat;
            _close.FlatAppearance.BorderSize = 1;
            _close.FlatAppearance.BorderColor = Color.FromArgb(70, 255, 255, 255);
            _close.BackColor = Bg;
            _close.ForeColor = Subtle;
            _close.Location = new Point(350, 315);
            _close.Size = new Size(140, 40);
            _close.Click += delegate { Close(); };
            Controls.Add(_close);
        }

        // ---------------------------------------------------------------- 安装流程

        private void StartInstall()
        {
            if (_busy) return;
            _busy = true;
            _go.Enabled = false;
            _close.Enabled = false;
            _bar.Value = 0;

            var t = new Thread(Work);
            t.IsBackground = true;
            t.Start();
        }

        private void Work()
        {
            string installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SChat");
            try
            {
                Log("安装目录：" + installDir);

                SetStatus("检查 .NET 8 桌面运行时…", 5);
                if (!HasDotnet8Desktop())
                {
                    Log(".NET 8 桌面运行时：没有，开始下载安装");
                    DownloadAndRun(
                        "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe",
                        "/install /quiet /norestart",
                        "dotnet8-desktop.exe", 10, 35);
                    if (!HasDotnet8Desktop())
                        Log("警告：装完还是没检测到 .NET 8，先继续（主程序启动时可能报错）");
                }
                else Log(".NET 8 桌面运行时：已装");

                SetStatus("检查 Windows App Runtime…", 40);
                if (!HasWindowsAppRuntime())
                {
                    Log("Windows App Runtime：没有，开始下载安装");
                    DownloadAndRun(
                        "https://aka.ms/windowsappsdk/1.5/1.5.240627000/windowsappruntimeinstall-x64.exe",
                        "--quiet",
                        "wasdk-1.5-x64.exe", 42, 62);
                }
                else Log("Windows App Runtime：已装");

                SetStatus("解压程序文件…", 66);
                ExtractPayload(installDir);
                Log("程序文件已就位");

                SetStatus("创建桌面快捷方式…", 84);
                MakeShortcut(Path.Combine(installDir, "SChat.exe"));

                SetStatus("启动 SChat…", 94);
                Process.Start(new ProcessStartInfo(Path.Combine(installDir, "SChat.exe"))
                {
                    WorkingDirectory = installDir,
                    UseShellExecute = true
                });

                SetStatus("装好了。这个安装程序会自己删掉。", 100);
                Log("完成。");
                Thread.Sleep(1200);
                CleanupAndSelfDelete();
            }
            catch (Exception ex)
            {
                Log("!! 失败：" + ex.Message);
                SetStatus("安装失败：" + ex.Message, 0);
                InvokeSafe(delegate
                {
                    _go.Enabled = true;
                    _go.Text = "重试";
                    _close.Enabled = true;
                    _busy = false;
                });
            }
        }

        /// <summary>把体内带的 zip 解到安装目录（覆盖旧文件；先删干净免得旧版本残留）。</summary>
        private void ExtractPayload(string installDir)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(PayloadResource))
            {
                if (s == null) throw new Exception("安装包里没有程序内容（资源 SChatApp.zip 缺失）");
                string tmp = Path.Combine(Path.GetTempPath(), "schat-payload-" + Guid.NewGuid().ToString("N") + ".zip");
                using (FileStream fs = File.Create(tmp)) s.CopyTo(fs);

                if (Directory.Exists(installDir))
                {
                    // 只删程序文件，不动 %LOCALAPPDATA%\SChat\data 之类的用户数据
                    foreach (string f in Directory.GetFiles(installDir))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
                else Directory.CreateDirectory(installDir);

                string stage = Path.Combine(Path.GetTempPath(), "schat-stage-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                ZipFile.ExtractToDirectory(tmp, stage);

                // 包里可能多套一层目录（wp/…），摊平
                string root = stage;
                string[] entries = Directory.GetFileSystemEntries(stage);
                if (entries.Length == 1 && Directory.Exists(entries[0]) &&
                    File.Exists(Path.Combine(entries[0], "SChat.exe")))
                    root = entries[0];

                CopyTree(root, installDir);

                try { File.Delete(tmp); } catch { }
                try { Directory.Delete(stage, true); } catch { }
                Log("临时文件已清理");
            }
        }

        private static void CopyTree(string from, string to)
        {
            if (!Directory.Exists(to)) Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from))
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from))
                CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

        /// <summary>桌面快捷方式（WScript.Shell）。失败不影响安装。</summary>
        private static void MakeShortcut(string exePath)
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string link = Path.Combine(desktop, "SChat.lnk");
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exePath });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exePath) });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { exePath + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 依赖检测

        private static bool Installed(string nameContains)
        {
            string[] roots = new string[]
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall"
            };
            RegistryKey[] hiveRoots = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };
            foreach (RegistryKey hive in hiveRoots)
            {
                foreach (string root in roots)
                {
                    try
                    {
                        using (RegistryKey k = hive.OpenSubKey(root))
                        {
                            if (k == null) continue;
                            foreach (string sub in k.GetSubKeyNames())
                            {
                                using (RegistryKey e = k.OpenSubKey(sub))
                                {
                                    if (e == null) continue;
                                    object dn = e.GetValue("DisplayName");
                                    if (dn != null && dn.ToString().IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                                        return true;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            return false;
        }

        private static bool HasDotnet8Desktop()
        {
            if (Installed("Microsoft Windows Desktop Runtime - 8")) return true;
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                          "dotnet\\shared\\Microsoft.WindowsDesktop.App");
                if (Directory.Exists(dir))
                    foreach (string d in Directory.GetDirectories(dir))
                        if (Path.GetFileName(d).StartsWith("8.")) return true;
            }
            catch { }
            return false;
        }

        private static bool HasWindowsAppRuntime()
        {
            if (Installed("Windows App Runtime 1.5")) return true;
            if (Installed("WindowsAppRuntime")) return true;
            return false;
        }

        // ---------------------------------------------------------------- 下载 & 执行

        private void DownloadAndRun(string url, string args, string fileName, int fromPct, int toPct)
        {
            string path = Path.Combine(Path.GetTempPath(), fileName);
            SetStatus("下载 " + fileName + " …", fromPct);
            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "SChat-Installer");
                wc.DownloadProgressChanged += delegate(object sender, DownloadProgressChangedEventArgs e)
                {
                    int span = toPct - fromPct;
                    SetStatus("下载 " + fileName + " … " + e.ProgressPercentage + "%",
                              fromPct + span * e.ProgressPercentage / 100);
                };
                var done = new ManualResetEvent(false);
                Exception error = null;
                wc.DownloadFileCompleted += delegate(object sender, System.ComponentModel.AsyncCompletedEventArgs e)
                {
                    if (e.Error != null) error = e.Error;
                    done.Set();
                };
                wc.DownloadFileAsync(new Uri(url), path);
                while (!done.WaitOne(200)) { }
                if (error != null) throw new Exception("下载失败：" + error.Message);
            }

            SetStatus("安装 " + fileName + " …", toPct);
            Log("运行 " + fileName + " " + args);
            using (Process p = Process.Start(new ProcessStartInfo(path, args)
            {
                UseShellExecute = true,
                Verb = "runas"          // 运行时要管理员，缺了会弹 UAC；用户点取消就抛异常，走失败分支
            }))
            {
                p.WaitForExit();
                Log(fileName + " 退出码 " + p.ExitCode);
            }
            try { File.Delete(path); } catch { }
        }

        // ---------------------------------------------------------------- 收尾

        /// <summary>删掉自己：先起一个 cmd，等本进程退出后再删 exe 与所在目录。</summary>
        private void CleanupAndSelfDelete()
        {
            try
            {
                string self = Application.ExecutablePath;
                string dir = Path.GetDirectoryName(self);
                string cmd = "/c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + self + "\"";
                Process.Start(new ProcessStartInfo("cmd.exe", cmd)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch { }
            InvokeSafe(delegate { Application.Exit(); });
        }

        // ---------------------------------------------------------------- UI 辅助

        private void SetStatus(string text, int pct)
        {
            InvokeSafe(delegate
            {
                _status.Text = text;
                if (pct < _bar.Minimum) pct = _bar.Minimum;
                if (pct > _bar.Maximum) pct = _bar.Maximum;
                _bar.Value = pct;
            });
        }

        private void Log(string line)
        {
            InvokeSafe(delegate
            {
                _log.AppendText(line + Environment.NewLine);
            });
        }

        private void InvokeSafe(MethodInvoker action)
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch { }
        }
    }
}
