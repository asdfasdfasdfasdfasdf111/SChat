// SChat 安装程序（单文件，WinForms + .NET Framework 4.x）
//
// 一份源码编出两个东西：
//   · 本地版：csc /resource:SChat-WP.zip,SChatApp.zip  → 体内带着程序包，约 13MB
//   · 远端版：不加 /resource                            → 约 40KB，运行时从服务器拉包
// 两者流程一样：查运行时 → 拿到包（体内 or 下载）→ 解压 → 拉起主程序 → 删临时文件 → 删自己。
//
// 为什么用 .NET Framework 4.x + WinForms：安装程序本身不能有依赖。
// 用 .NET 8 写的安装程序需要先装 .NET 8 才能跑，那就成了"先装驱动再装本体"。
//
// 界面按 Windows Phone / Metro 那套排版：黑底、Segoe UI Light 大字标题、直角、
// 无阴影、单一强调色 #1BA1E2、极细分割线；两条进度条（总进度 + 当前步骤）。
//
// 语法注意：只用 C# 5（CI 用 .NET Framework 自带 csc.exe 编，只认到 C# 5）：
// 不用字符串插值、不用 ?. 、不用表达式体成员。
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
            // 带 /uninstall 时就是卸载器：安装时会把本 exe 复制一份到安装目录当 Uninstall.exe，
            // 注册表里的 UninstallString 指向它，所以在「设置 → 应用」里能正常卸载。
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    RunUninstall();
                    return;
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallForm());
        }

        // ------------------------------------------------------------ 卸载登记 / 卸载自身
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SChat";

        /// <summary>
        /// 把本程序复制成安装目录里的 Uninstall.exe，并在 HKCU 写卸载项。
        /// 有了它，「设置 → 应用和功能」里能看到 SChat、能卸载，不再是只能删文件夹的绿色软件。
        /// </summary>
        internal static void RegisterUninstall(string installDir)
        {
            try
            {
                string uninstaller = Path.Combine(installDir, "Uninstall.exe");
                string self = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(self) && File.Exists(self) &&
                    !string.Equals(Path.GetFullPath(self), Path.GetFullPath(uninstaller), StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Copy(self, uninstaller, true); } catch { }
                }

                string appExe = Path.Combine(installDir, "SChat.exe");
                string ver = "1.0.0";
                try
                {
                    string fv = FileVersionInfo.GetVersionInfo(appExe).FileVersion;
                    if (!string.IsNullOrEmpty(fv)) ver = fv;
                }
                catch { }

                long sizeKb = 0;
                try
                {
                    foreach (string f in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                        sizeKb += new FileInfo(f).Length / 1024;
                }
                catch { }

                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    if (k != null)
                    {
                        k.SetValue("DisplayName", "SChat");
                        k.SetValue("DisplayVersion", ver);
                        k.SetValue("Publisher", "SChat");
                        k.SetValue("DisplayIcon", appExe);
                        k.SetValue("InstallLocation", installDir);
                        k.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
                        k.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /uninstall");
                        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        k.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
                    }
                }
            }
            catch { /* 登记失败不该让安装失败 */ }
        }

        /// <summary>卸载：删快捷方式、删安装目录、删注册表项，最后删掉自己。</summary>
        internal static void RunUninstall()
        {
            string installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SChat");

            DialogResult r = MessageBox.Show(
                "确定卸载 SChat 吗？\r\n\r\n程序文件会全部删除，聊天记录在服务器上不受影响。",
                "卸载 SChat", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;

            // 程序还开着就先关掉，否则文件占着删不掉
            try
            {
                foreach (Process p in Process.GetProcessesByName("SChat")) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
            }
            catch { }

            try
            {
                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SChat.lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch { }

            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }

            try
            {
                string self = Assembly.GetExecutingAssembly().Location;
                foreach (string f in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                {
                    if (string.Equals(Path.GetFullPath(f), Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(f); } catch { }
                }
                foreach (string d in Directory.GetDirectories(installDir, "*", SearchOption.AllDirectories))
                {
                    try { Directory.Delete(d, true); } catch { }
                }
                try { Directory.Delete(installDir, true); } catch { }
            }
            catch { }

            MessageBox.Show("已卸载。", "SChat", MessageBoxButtons.OK, MessageBoxIcon.Information);

            // 这里不能调实例方法 SelfDelete()（它依赖窗口），直接交给 cmd 延时删自己
            try
            {
                string self2 = Assembly.GetExecutingAssembly().Location;
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + self2 + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
            catch { }
        }
    }

    internal sealed class InstallForm : Form
    {
        // CI 用 csc /resource:SChat-WP.zip,SChatApp.zip 把程序包打进 exe；没有这个资源就是远端版。
        private const string PayloadResource = "SChatApp.zip";
        private const string BaseUrl = "https://h-plus.gt.tc/";
        // 安装器版本号。服务端 wpMinSetup 高于它就拒绝安装（包格式变了的协商闸门，
        // 见 docs/INSTALL-PROTOCOL.md §1）。协议变了就把它 +1，并在服务端配 WP_MIN_SETUP。
        private const int SetupVersion = 1;

        private static readonly Color Bg = Color.Black;
        private static readonly Color PanelC = Color.FromArgb(255, 20, 20, 20);
        private static readonly Color Accent = Color.FromArgb(255, 27, 161, 226);
        private static readonly Color Subtle = Color.FromArgb(255, 154, 154, 154);
        private static readonly Color Dim = Color.FromArgb(255, 110, 110, 110);

        private readonly Label _status;
        private readonly Label _detail;
        private readonly ProgressBar _total;
        private readonly ProgressBar _step;
        private readonly TextBox _log;
        private readonly Button _go;
        private readonly Button _close;
        private readonly bool _hasPayload;
        private bool _busy;

        public InstallForm()
        {
            _hasPayload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource) != null;

            Text = _hasPayload ? "SChat 安装程序" : "SChat 安装程序（在线）";
            ClientSize = new Size(560, 430);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);

            // ---- 大标题（WP 风格：Segoe UI Light，大字，左对齐，下压一条细线）
            Label title = new Label();
            title.Text = "SChat";
            title.Font = new Font("Segoe UI Light", 38f);
            title.ForeColor = Color.White;
            title.AutoSize = true;
            title.Location = new Point(32, 18);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = _hasPayload ? "安装 Windows 10 / 11 版" : "在线安装 Windows 10 / 11 版";
            sub.Font = new Font("Segoe UI", 10f);
            sub.ForeColor = Subtle;
            sub.AutoSize = true;
            sub.Location = new Point(39, 92);
            Controls.Add(sub);

            Panel line = new Panel();
            line.BackColor = Color.FromArgb(45, 255, 255, 255);
            line.Location = new Point(34, 124);
            line.Size = new Size(492, 1);
            Controls.Add(line);

            // ---- 当前步骤文字
            _status = new Label();
            _status.Text = "准备就绪";
            _status.Font = new Font("Segoe UI", 11f);
            _status.ForeColor = Color.White;
            _status.AutoEllipsis = true;
            _status.Location = new Point(34, 140);
            _status.Size = new Size(492, 24);
            Controls.Add(_status);

            // ---- 两条进度：上面总进度，下面当前步骤
            Panel track1 = new Panel();
            track1.BackColor = Color.FromArgb(35, 255, 255, 255);
            track1.Location = new Point(34, 172);
            track1.Size = new Size(492, 4);
            Controls.Add(track1);

            _total = new ProgressBar();
            _total.Location = new Point(34, 172);
            _total.Size = new Size(492, 4);
            _total.Style = ProgressBarStyle.Continuous;
            _total.Minimum = 0;
            _total.Maximum = 100;
            Controls.Add(_total);
            _total.BringToFront();

            _detail = new Label();
            _detail.Text = "";
            _detail.Font = new Font("Segoe UI", 8.5f);
            _detail.ForeColor = Dim;
            _detail.AutoEllipsis = true;
            _detail.Location = new Point(34, 182);
            _detail.Size = new Size(492, 18);
            Controls.Add(_detail);

            Panel track2 = new Panel();
            track2.BackColor = Color.FromArgb(25, 255, 255, 255);
            track2.Location = new Point(34, 204);
            track2.Size = new Size(492, 4);
            Controls.Add(track2);

            _step = new ProgressBar();
            _step.Location = new Point(34, 204);
            _step.Size = new Size(492, 4);
            _step.Style = ProgressBarStyle.Continuous;
            _step.Minimum = 0;
            _step.Maximum = 100;
            Controls.Add(_step);
            _step.BringToFront();

            // ---- 日志
            _log = new TextBox();
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BackColor = PanelC;
            _log.ForeColor = Subtle;
            _log.BorderStyle = BorderStyle.None;
            _log.Location = new Point(34, 222);
            _log.Size = new Size(492, 130);
            _log.Font = new Font("Consolas", 8.5f);
            Controls.Add(_log);

            // ---- 按钮
            _go = new Button();
            _go.Text = "安装";
            _go.Font = new Font("Segoe UI", 11f);
            _go.FlatStyle = FlatStyle.Flat;
            _go.FlatAppearance.BorderSize = 0;
            _go.BackColor = Accent;
            _go.ForeColor = Color.White;
            _go.Location = new Point(34, 368);
            _go.Size = new Size(330, 40);
            _go.Click += delegate { StartInstall(); };
            Controls.Add(_go);

            _close = new Button();
            _close.Text = "取消";
            _close.FlatStyle = FlatStyle.Flat;
            _close.FlatAppearance.BorderSize = 1;
            _close.FlatAppearance.BorderColor = Color.FromArgb(60, 255, 255, 255);
            _close.BackColor = Bg;
            _close.ForeColor = Subtle;
            _close.Location = new Point(386, 368);
            _close.Size = new Size(140, 40);
            _close.Click += delegate { Close(); };
            Controls.Add(_close);
        }

        // ---------------------------------------------------------------- 流程

        private void StartInstall()
        {
            if (_busy) return;
            _busy = true;
            _go.Enabled = false;
            _close.Enabled = false;
            _total.Value = 0;
            _step.Value = 0;

            Thread t = new Thread(Work);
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

                // 1) 运行时 0-25%
                Begin("检查 .NET 8 桌面运行时", 0);
                if (!HasDotnet8Desktop())
                {
                    Log(".NET 8 桌面运行时：未安装");
                    DownloadAndRun("https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe",
                                   "/install /quiet /norestart", "dotnet8-desktop.exe", 2, 14);
                }
                else Log(".NET 8 桌面运行时：已安装");

                Begin("检查 Windows App Runtime", 15);
                if (!HasWindowsAppRuntime())
                {
                    Log("Windows App Runtime 1.5：未安装");
                    DownloadAndRun("https://aka.ms/windowsappsdk/1.5/1.5.240627000/windowsappruntimeinstall-x64.exe",
                                   "--quiet", "wasdk-1.5-x64.exe", 16, 25);
                }
                else Log("Windows App Runtime 1.5：已安装");

                // 2) 取包 25-80%
                string pkg;
                if (_hasPayload)
                {
                    Begin("取出安装包（已内置）", 28);
                    pkg = DumpPayload();
                    SetStep(100);
                }
                else
                {
                    Begin("从服务器下载安装包", 25);
                    pkg = DownloadFromServer();
                    SetStep(100);
                }

                // 3) 解压 80-95%
                Begin("解压程序文件", 82);
                SetStepMarquee();
                ExtractZip(pkg, installDir);
                SetStep(100);
                Log("程序文件已就位");

                Begin("创建桌面快捷方式", 94);
                MakeShortcut(Path.Combine(installDir, "SChat.exe"));

                Begin("登记到「应用和功能」", 96);
                Program.RegisterUninstall(installDir);

                Begin("启动 SChat", 98);
                Process.Start(new ProcessStartInfo(Path.Combine(installDir, "SChat.exe"))
                {
                    WorkingDirectory = installDir,
                    UseShellExecute = true
                });

                Begin("完成。安装程序会自己删掉。", 100);
                SetStep(100);
                Thread.Sleep(1500);
                SelfDelete();
            }
            catch (Exception ex)
            {
                Log("!! 失败：" + ex.Message);
                SetStatus("安装失败：" + ex.Message);
                SetTotal(0);
                SetStep(0);
                InvokeSafe(delegate
                {
                    _go.Enabled = true;
                    _go.Text = "重试";
                    _close.Enabled = true;
                    _busy = false;
                });
            }
        }

        // ---------------------------------------------------------------- 取包

        /// <summary>本地版：把体内资源写成临时 zip。</summary>
        private string DumpPayload()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string tmp = Path.Combine(Path.GetTempPath(), "schat-payload-" + Guid.NewGuid().ToString("N") + ".zip");
            using (Stream s = asm.GetManifestResourceStream(PayloadResource))
            {
                if (s == null) throw new Exception("安装包里没有程序内容");
                using (FileStream fs = File.Create(tmp)) s.CopyTo(fs);
            }
            return tmp;
        }

        /// <summary>
        /// 远端版：读 action=version 拿 wpUrl/wpSize/wpSha256 → 下载 → 校验。
        /// 免费主机每个请求先回一段 slowAES 挑战页，静态文件也一样，所以这里要会解挑战。
        /// </summary>
        private string DownloadFromServer()
        {
            string ver = GetText(BaseUrl + "touch.php?action=version", null);
            // 挑战页是 HTML：解出 __test 再带回去要一次
            string cookie = SolveChallenge(ver);
            if (cookie != null) ver = GetText(BaseUrl + "touch.php?action=version&i=1", cookie);
            if (ver == null || ver.IndexOf("\"wpUrl\"") < 0)
                throw new Exception("服务器没给安装包地址（版本接口返回异常）");

            // 版本协商（安装协议 §1）：服务端要求的最低安装器版本高于自己就明确报错，
            // 不要硬装——包格式改过以后老安装器装出来的是坏程序。
            string minStr = Match(ver, "\"wpMinSetup\"\\s*:\\s*(\\d+)");
            if (minStr != null)
            {
                int min;
                if (int.TryParse(minStr, out min) && min > SetupVersion)
                    throw new Exception("这个安装程序太旧了（协议版本 " + SetupVersion + " < 要求 " + min +
                                        "）。请到 h-plus.gt.tc 下载新的安装程序。");
            }

            string rel = Match(ver, "\"wpUrl\"\\s*:\\s*\"([^\"]*)\"");
            long size = 0;
            string sizeStr = Match(ver, "\"wpSize\"\\s*:\\s*(\\d+)");
            if (sizeStr != null) long.TryParse(sizeStr, out size);
            string sha = Match(ver, "\"wpSha256\"\\s*:\\s*\"([0-9a-f]+)\"");

            if (rel == null || rel.Length == 0) throw new Exception("版本接口里没有 wpUrl");
            string url = rel.StartsWith("http") ? rel : BaseUrl + rel.TrimStart('/');
            Log("包地址：" + url);

            string tmp = Path.Combine(Path.GetTempPath(), "schat-dl-" + Guid.NewGuid().ToString("N") + ".zip");
            BeginDownload(url, tmp, size, 30, 78);

            // 挑战可能把第一段字节换成 HTML：验一下 PK 头
            byte[] head = ReadHead(tmp, 2);
            if (head.Length < 2 || head[0] != 0x50 || head[1] != 0x4B)
                throw new Exception("下载到的不是 zip（可能被防护页拦了）");

            FileInfo fi = new FileInfo(tmp);
            if (size > 0 && fi.Length != size) throw new Exception("包大小不对：" + fi.Length + " / 应为 " + size);
            if (sha != null && sha.Length >= 32)
            {
                string got = Sha256(tmp);
                if (!got.ToLowerInvariant().StartsWith(sha.ToLowerInvariant()))
                    throw new Exception("校验失败（sha256 不一致）");
                Log("sha256 校验通过");
            }
            return tmp;
        }

        private void BeginDownload(string url, string dest, long expected, int fromPct, int toPct)
        {
            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "SChat-Installer");
                wc.DownloadProgressChanged += delegate(object sender, DownloadProgressChangedEventArgs e)
                {
                    if (expected > 0)
                    {
                        int pct = (int)(e.BytesReceived * 100L / expected);
                        SetStep(pct);
                        SetDetail(FormatSize(e.BytesReceived) + " / " + FormatSize(expected) + "  ·  " + pct + "%");
                        SetTotal(fromPct + (toPct - fromPct) * pct / 100);
                    }
                    else
                    {
                        SetDetail(FormatSize(e.BytesReceived));
                    }
                };
                ManualResetEvent done = new ManualResetEvent(false);
                Exception error = null;
                wc.DownloadFileCompleted += delegate(object sender, System.ComponentModel.AsyncCompletedEventArgs e)
                {
                    if (e.Error != null) error = e.Error;
                    done.Set();
                };
                wc.DownloadFileAsync(new Uri(url), dest);
                while (!done.WaitOne(200)) { }
                if (error != null) throw new Exception("下载失败：" + error.Message);
            }
            Log("下载完成：" + FormatSize(new FileInfo(dest).Length));
        }

        // ---------------------------------------------------------------- 解压 / 快捷方式

        private void ExtractZip(string zipPath, string installDir)
        {
            if (!Directory.Exists(installDir)) Directory.CreateDirectory(installDir);
            else
            {
                // 只清程序文件，不动 data 之类用户数据
                foreach (string f in Directory.GetFiles(installDir))
                {
                    try { File.Delete(f); } catch { }
                }
            }
            string stage = Path.Combine(Path.GetTempPath(), "schat-stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            ZipFile.ExtractToDirectory(zipPath, stage);

            string root = stage;
            string[] entries = Directory.GetFileSystemEntries(stage);
            if (entries.Length == 1 && Directory.Exists(entries[0]) &&
                File.Exists(Path.Combine(entries[0], "SChat.exe")))
                root = entries[0];

            CopyTree(root, installDir);

            try { File.Delete(zipPath); } catch { }
            try { Directory.Delete(stage, true); } catch { }
            Log("临时文件已清理");
        }

        private static void CopyTree(string from, string to)
        {
            if (!Directory.Exists(to)) Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from))
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from))
                CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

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

        // ---------------------------------------------------------------- 运行时检测

        private static bool Installed(string nameContains)
        {
            string[] roots = new string[]
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall"
            };
            RegistryKey[] hives = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };
            foreach (RegistryKey hive in hives)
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
            return Installed("Windows App Runtime 1.5") || Installed("WindowsAppRuntime");
        }

        private void DownloadAndRun(string url, string args, string fileName, int fromPct, int toPct)
        {
            string path = Path.Combine(Path.GetTempPath(), fileName);
            Begin("下载 " + fileName, fromPct);
            BeginDownloadSimple(url, path, fromPct, toPct);
            Begin("安装 " + fileName, toPct);
            SetStepMarquee();
            Log("运行 " + fileName + " " + args);
            using (Process p = Process.Start(new ProcessStartInfo(path, args)
            {
                UseShellExecute = true,
                Verb = "runas"      // 需要管理员；用户点取消会抛异常，走失败分支
            }))
            {
                p.WaitForExit();
                Log(fileName + " 退出码 " + p.ExitCode);
            }
            SetStep(100);
            try { File.Delete(path); } catch { }
        }

        private void BeginDownloadSimple(string url, string dest, int fromPct, int toPct)
        {
            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "SChat-Installer");
                wc.DownloadProgressChanged += delegate(object sender, DownloadProgressChangedEventArgs e)
                {
                    SetStep(e.ProgressPercentage);
                    SetDetail(e.ProgressPercentage + "%");
                    SetTotal(fromPct + (toPct - fromPct) * e.ProgressPercentage / 100);
                };
                ManualResetEvent done = new ManualResetEvent(false);
                Exception error = null;
                wc.DownloadFileCompleted += delegate(object sender, System.ComponentModel.AsyncCompletedEventArgs e)
                {
                    if (e.Error != null) error = e.Error;
                    done.Set();
                };
                wc.DownloadFileAsync(new Uri(url), dest);
                while (!done.WaitOne(200)) { }
                if (error != null) throw new Exception("下载失败：" + error.Message);
            }
        }

        // ---------------------------------------------------------------- HTTP + 挑战

        private static string GetText(string url, string cookie)
        {
            try
            {
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "SChat-Installer");
                    if (cookie != null) wc.Headers.Add("Cookie", "__test=" + cookie);
                    return wc.DownloadString(url);
                }
            }
            catch { return null; }
        }

        private static string SolveChallenge(string html)
        {
            if (html == null) return null;
            string a = Match(html, "var a=toNumbers\\(\"([0-9a-f]+)\"\\)");
            string b = Match(html, "b=toNumbers\\(\"([0-9a-f]+)\"\\)");
            string c = Match(html, "c=toNumbers\\(\"([0-9a-f]+)\"\\)");
            if (a == null || b == null || c == null) return null;
            try
            {
                using (Aes aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;
                    aes.Key = HexToBytes(a);
                    aes.IV = HexToBytes(b);
                    byte[] raw = HexToBytes(c);
                    byte[] plain = aes.CreateDecryptor().TransformFinalBlock(raw, 0, raw.Length);
                    return BytesToHex(plain);
                }
            }
            catch { return null; }
        }

        private static string Match(string text, string pattern)
        {
            Match m = Regex.Match(text, pattern);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static byte[] HexToBytes(string hex)
        {
            byte[] outBytes = new byte[hex.Length / 2];
            for (int i = 0; i < outBytes.Length; i++)
                outBytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return outBytes;
        }

        private static string BytesToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        private static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
                return BytesToHex(sha.ComputeHash(fs));
        }

        private static byte[] ReadHead(string path, int n)
        {
            byte[] buf = new byte[n];
            using (FileStream fs = File.OpenRead(path))
            {
                int read = fs.Read(buf, 0, n);
                if (read < n) Array.Resize(ref buf, read);
            }
            return buf;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1048576) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " B";
        }

        // ---------------------------------------------------------------- 收尾

        /// <summary>
        /// 删掉自己，**不用 cmd**。
        /// 做法：以自己的 exe 打开一个句柄并带 FileShare.Delete，再 File.Delete ——
        /// Windows 会把它标记成「删除挂起」，本进程一退出文件就消失。
        /// （之前那版是起一个 cmd /c ping & del，等于凭空依赖 cmd.exe；不必要。）
        /// </summary>
        private void SelfDelete()
        {
            try
            {
                string self = Application.ExecutablePath;
                using (FileStream fs = new FileStream(self, FileMode.Open, FileAccess.Read, FileShare.Delete))
                {
                    File.Delete(self);
                }
            }
            catch
            {
                // 兜底：删不掉就算了，留个文件不影响使用（用户本来也是从下载目录点开的）
            }
            InvokeSafe(delegate { Application.Exit(); });
        }

        // ---------------------------------------------------------------- UI

        private void Begin(string status, int totalPct)
        {
            SetStatus(status);
            SetTotal(totalPct);
            SetStep(0);
            SetDetail("");
            Log(status);
        }

        private void SetStatus(string text) { InvokeSafe(delegate { _status.Text = text; }); }

        private void SetDetail(string text) { InvokeSafe(delegate { _detail.Text = text; }); }

        private void SetTotal(int pct)
        {
            InvokeSafe(delegate
            {
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                _total.Value = pct;
            });
        }

        private void SetStep(int pct)
        {
            InvokeSafe(delegate
            {
                if (_step.Style != ProgressBarStyle.Continuous) _step.Style = ProgressBarStyle.Continuous;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                _step.Value = pct;
            });
        }

        private void SetStepMarquee()
        {
            InvokeSafe(delegate { _step.Style = ProgressBarStyle.Marquee; });
        }

        private void Log(string line)
        {
            InvokeSafe(delegate { _log.AppendText(line + Environment.NewLine); });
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
