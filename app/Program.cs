using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace CodexRelay
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("kernel32.dll")] public static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] public static extern bool AllocConsole();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref Point pptDst, ref Size psize, IntPtr hdcSrc, ref Point pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [StructLayout(LayoutKind.Sequential)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HTCAPTION = 2;
    }

    // 悬浮球:分层窗口逐像素透明渲染,头像+名字胶囊,可拖动,点击开面板,右键菜单
    class BallForm : Form
    {
        public event Action Clicked;
        public string AccountName = "未登录";
        public int Seed;
        public bool Dark;
        Point downPos; bool dragged;
        static readonly string[] Accents = { "#3b82f6", "#8b5cf6", "#10b981", "#f59e0b", "#ec4899", "#06b6d4", "#ef4444", "#6366f1" };
        static readonly string[] AvatarBg = { "#dbeafe", "#ede9fe", "#d1fae5", "#fce7f3", "#fef3c7", "#e0f2fe", "#ffe4e6", "#e0e7ff" };
        static readonly string[] Skin = { "#f2c49b", "#c68863", "#ffd9b3", "#8d5524", "#f2c49b", "#e8b08a", "#ffd9b3", "#c68863" };
        static readonly string[] Shirt = { "#ef4444", "#f59e0b", "#8b5cf6", "#06b6d4", "#10b981", "#3b82f6", "#ec4899", "#6366f1" };
        static readonly string[] Hair = { "#3b2f2f", "#1f2937", "#b45309", "#111827", "#6b4423", "#374151", "#7c2d12", "#111827" };

        public BallForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            Size = new Size(168, 60);
            StartPosition = FormStartPosition.Manual;
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开操作页面", null, delegate { if (Clicked != null) Clicked(); });
            menu.Items.Add("打开 Codex", null, delegate
            {
                try { Core.StartCodex(); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Codex 账号接力"); }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出应用", null, delegate { Application.Exit(); });
            ContextMenuStrip = menu;
        }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000; // WS_EX_LAYERED
                return cp;
            }
        }
        public void RefreshBall(string name, int seed, bool dark)
        {
            AccountName = name; Seed = seed; Dark = dark;
            Render();
        }
        void Render()
        {
            int w = Width, h = Height;
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    int s = Math.Abs(Seed) % 8;
                    Color accent = ColorTranslator.FromHtml(Accents[s]);
                    // 胶囊底:深浅色面 + 账号色淡晕 + 细描边 + 柔和投影
                    var rect = new RectangleF(3, 5, w - 6, h - 12);
                    using (var path = Rounded(rect, (h - 12) / 2f))
                    {
                        using (var shadow = new SolidBrush(Color.FromArgb(Dark ? 90 : 42, 10, 14, 30)))
                        using (var sp = Rounded(new RectangleF(3, 8, w - 6, h - 12), (h - 12) / 2f))
                            g.FillPath(shadow, sp);
                        Color baseCol = Dark ? Color.FromArgb(34, 37, 44) : Color.White;
                        using (var brush = new LinearGradientBrush(rect, baseCol,
                            Blend(baseCol, accent, Dark ? 0.16 : 0.10), 20f))
                            g.FillPath(brush, path);
                        using (var pen = new Pen(Color.FromArgb(Dark ? 46 : 26, accent), 1f))
                            g.DrawPath(pen, path);
                    }
                    // 头像
                    float ax = 11, ay = 11, ad = 38;
                    using (var bg = new SolidBrush(ColorTranslator.FromHtml(AvatarBg[s])))
                        g.FillEllipse(bg, ax, ay, ad, ad);
                    var clip = g.Clip;
                    using (var cp = new GraphicsPath())
                    {
                        cp.AddEllipse(ax, ay, ad, ad);
                        g.SetClip(cp);
                        using (var shirt = new SolidBrush(ColorTranslator.FromHtml(Shirt[s])))
                            g.FillEllipse(shirt, ax + 5, ay + 27, 28, 20);
                        using (var skin = new SolidBrush(ColorTranslator.FromHtml(Skin[s])))
                            g.FillEllipse(skin, ax + 10, ay + 9, 18, 18);
                        using (var hair = new SolidBrush(ColorTranslator.FromHtml(Hair[s])))
                            g.FillPie(hair, ax + 9.5f, ay + 6.5f, 19, 15, 180, 180);
                        using (var eye = new SolidBrush(Color.FromArgb(38, 34, 31)))
                        {
                            g.FillEllipse(eye, ax + 15.4f, ay + 17.4f, 2.2f, 2.2f);
                            g.FillEllipse(eye, ax + 20.4f, ay + 17.4f, 2.2f, 2.2f);
                        }
                        using (var pen = new Pen(Color.FromArgb(38, 34, 31), 1.3f))
                            g.DrawArc(pen, ax + 16, ay + 19.5f, 6, 4.6f, 15, 150);
                    }
                    g.Clip = clip;
                    // 名字 + 状态
                    Color textCol = Dark ? Color.FromArgb(242, 243, 245) : Color.FromArgb(23, 25, 29);
                    Color subCol = Dark ? Color.FromArgb(154, 160, 171) : Color.FromArgb(138, 143, 152);
                    using (var f1 = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold))
                    using (var f2 = new Font("Microsoft YaHei UI", 8.5f))
                    using (var b1 = new SolidBrush(textCol))
                    using (var b2 = new SolidBrush(subCol))
                    {
                        g.DrawString(AccountName, f1, b1, 57, 12);
                        g.DrawString("当前账号", f2, b2, 58, 34);
                    }
                    using (var dot = new SolidBrush(ColorTranslator.FromHtml("#30a46c")))
                        g.FillEllipse(dot, w - 22, 16, 7, 7);
                }
                IntPtr screenDc = Native.GetDC(IntPtr.Zero);
                IntPtr memDc = Native.CreateCompatibleDC(screenDc);
                IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = Native.SelectObject(memDc, hBitmap);
                var size = new Size(w, h);
                var src = new Point(0, 0);
                var dst = new Point(Left, Top);
                var blend = new Native.BLENDFUNCTION
                { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
                Native.SelectObject(memDc, old);
                Native.DeleteObject(hBitmap);
                Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        static Color Blend(Color baseCol, Color tint, double ratio)
        {
            return Color.FromArgb(
                (int)(baseCol.R + (tint.R - baseCol.R) * ratio),
                (int)(baseCol.G + (tint.G - baseCol.G) * ratio),
                (int)(baseCol.B + (tint.B - baseCol.B) * ratio));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { downPos = e.Location; dragged = false; }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int dx = e.X - downPos.X, dy = e.Y - downPos.Y;
                if (Math.Abs(dx) + Math.Abs(dy) > 4) dragged = true;
                if (dragged)
                {
                    var area = Screen.FromControl(this).WorkingArea;
                    Left = Math.Max(area.Left, Math.Min(Left + dx, area.Right - Width));
                    Top = Math.Max(area.Top, Math.Min(Top + dy, area.Bottom - Height));
                }
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (dragged) Program.SaveBallPosition(this);
                else if (Clicked != null) Clicked();
            }
            base.OnMouseUp(e);
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Render(); }
    }

    // 主面板:WebView2 承载 HTML/CSS 界面
    class PanelForm : Form
    {
        WebView2 web;
        CoreWebView2 core;
        bool ready;
        public PanelForm()
        {
            Text = "Codex 账号接力";
            FormBorderStyle = FormBorderStyle.None;
            Size = new Size(400, 724);
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(244, 245, 247);
            try
            {
                string ico = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CodexAccountSwitcher.ico");
                if (File.Exists(ico)) Icon = new Icon(ico);
            }
            catch { }
            web = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(web);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int corner = 2; // DWMWCP_ROUND
            Native.DwmSetWindowAttribute(Handle, 33, ref corner, 4);
        }
        public async void InitWeb()
        {
            try
            {
                string userData = Path.Combine(Core.DataDir, "webview2");
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                await web.EnsureCoreWebView2Async(env);
                var s = web.CoreWebView2.Settings;
                s.AreDevToolsEnabled = false;
                s.AreDefaultContextMenusEnabled = false;
                s.IsZoomControlEnabled = false;
                s.IsStatusBarEnabled = false;
                core = web.CoreWebView2;
                core.WebMessageReceived += OnWebMessage;
                string html;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("index.html"))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    html = reader.ReadToEnd();
                core.NavigateToString(html);
                ready = true;
            }
            catch (Exception ex)
            {
                Core.WriteErrorLog("WebView2初始化", ex);
                var r = MessageBox.Show(
                    "这台电脑缺少界面组件（Microsoft Edge WebView2 运行时），装上就能用，免费、装一次即可。\n\n点「是」打开微软官方下载页，下载 Evergreen Bootstrapper 安装后重新打开本应用。",
                    "Codex 账号接力", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes)
                {
                    try { System.Diagnostics.Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/"); } catch { }
                }
            }
        }
        public void PostEvent(string name, object data)
        {
            if (!ready || core == null) return;
            try
            {
                var payload = new Dictionary<string, object> { { "event", name }, { "data", data } };
                string json = new JavaScriptSerializer().Serialize(payload);
                if (InvokeRequired) BeginInvoke((Action)(() => core.PostWebMessageAsJson(json)));
                else core.PostWebMessageAsJson(json);
            }
            catch (Exception ex) { Core.WriteErrorLog("推送界面事件", ex); }
        }
        void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string raw;
            try { raw = e.TryGetWebMessageAsString(); } catch { return; }
            ThreadPool.QueueUserWorkItem(delegate { Program.HandleMessage(this, raw); });
        }
        public void Reply(string json)
        {
            try
            {
                if (core == null) return;
                if (InvokeRequired) BeginInvoke((Action)(() => core.PostWebMessageAsJson(json)));
                else core.PostWebMessageAsJson(json);
            }
            catch (Exception ex) { Core.WriteErrorLog("回复界面", ex); }
        }
        protected override void OnResize(EventArgs e)
        {
            // 任何途径的最小化(Win+D/系统命令)都转成隐藏回悬浮球,不留桌面标题小条
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
                Hide();
                Program.OnPanelHidden();
                return;
            }
            base.OnResize(e);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                Program.OnPanelHidden();
            }
            base.OnFormClosing(e);
        }
    }

    static class Program
    {
        static BallForm ball;
        static PanelForm panel;
        static Core.DeviceAuthSession wizSession;
        static System.Windows.Forms.Timer wizTimer;
        static string wizName, wizTargetId, wizAuthUrl;
        static DateTime wizCodeIssuedAt = DateTime.MinValue;
        static bool wizCodeSent;
        static DateTime lastErrorToast = DateTime.MinValue;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0].StartsWith("--")) { if (!Console.IsOutputRedirected && !Native.AttachConsole(-1)) Native.AllocConsole(); RunCli(args); return; }
            bool created;
            using (var mutex = new Mutex(true, "CodexAccountSwitcherGuiMutex", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                { HandleGlobalError(e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                { HandleGlobalError(e.ExceptionObject as Exception); };
                Core.EnsureDirs();
                // 首次运行:当前已登录账号自动存为 1 号;登录不完整(插件坏文件)不入库,面板会提示修复
                try
                {
                    if (Core.GetProfiles().Count == 0 && Core.CurrentAuthHealth() == "Ok")
                        Core.SaveCurrentProfile("1号");
                }
                catch (Exception ex) { Core.WriteErrorLog("首次运行自动保存", ex); }

                ball = new BallForm();
                var settings = Core.ReadSettings();
                var area = Screen.PrimaryScreen.WorkingArea;
                ball.Left = settings.BallX >= 0 ? settings.BallX : area.Right - ball.Width - 24;
                ball.Top = settings.BallY >= 0 ? settings.BallY : area.Top + 180;
                ball.Left = Math.Max(area.Left, Math.Min(ball.Left, area.Right - ball.Width));
                ball.Top = Math.Max(area.Top, Math.Min(ball.Top, area.Bottom - ball.Height));
                panel = new PanelForm();
                ball.Clicked += TogglePanel;
                RefreshBall();
                ball.Show();
                var panelHandle = panel.Handle; // 先创建句柄,后台线程回复才能正确切回 UI 线程
                panel.InitWeb();
                Application.Run();
            }
        }
        static void HandleGlobalError(Exception ex)
        {
            if (ex != null) Core.WriteErrorLog("全局异常", ex);
            if ((DateTime.Now - lastErrorToast).TotalSeconds < 30) return;
            lastErrorToast = DateTime.Now;
            if (panel != null) panel.PostEvent("toast", "刚才出了一点小问题，已经自动处理，可以继续使用");
        }
        public static void SaveBallPosition(BallForm b)
        {
            try
            {
                var s = Core.ReadSettings();
                s.BallX = b.Left; s.BallY = b.Top;
                Core.WriteSettings(s);
            }
            catch (Exception ex) { Core.WriteErrorLog("保存悬浮球位置", ex); }
        }
        static bool ResolveDark()
        {
            string mode = Core.ReadSettings().ThemeMode;
            if (mode == "dark") return true;
            if (mode == "light") return false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v != null) return Convert.ToInt32(v) == 0;
                    }
                }
            }
            catch { }
            return false;
        }
        static void RefreshBall()
        {
            var profiles = Core.GetProfiles();
            string key = Core.CurrentAccountKey();
            string name = "未登录"; int seed = 0;
            for (int i = 0; i < profiles.Count; i++)
                if (profiles[i].AccountKey == key) { name = profiles[i].Name; seed = i; }
            if (ball != null) ball.RefreshBall(name, seed, ResolveDark());
        }
        static void TogglePanel()
        {
            if (panel.Visible) { panel.Hide(); return; }
            var area = Screen.FromControl(ball).WorkingArea;
            int x = ball.Left + ball.Width - panel.Width;
            int y = ball.Top + ball.Height + 8;
            if (y + panel.Height > area.Bottom) y = ball.Top - panel.Height - 8;
            panel.Left = Math.Max(area.Left + 8, Math.Min(x, area.Right - panel.Width - 8));
            panel.Top = Math.Max(area.Top + 8, Math.Min(y, area.Bottom - panel.Height - 8));
            panel.Show();
            panel.Activate();
            PushState();
            RefreshQuotasAsync();
        }
        public static void OnPanelHidden() { RefreshBall(); }

        // ---------- 状态推送 ----------
        static Dictionary<string, object> QuotaDict(Quota q)
        {
            if (q == null) return null;
            Func<QuotaWindow, object> w = delegate(QuotaWindow qw)
            {
                if (qw == null) return null;
                return new Dictionary<string, object>
                {
                    { "usedPercent", qw.UsedPercent },
                    { "resetAt", qw.ResetAt },
                    { "resetAfterSeconds", qw.ResetAfterSeconds.HasValue ? (object)qw.ResetAfterSeconds.Value : null }
                };
            };
            return new Dictionary<string, object>
            {
                { "primary", w(q.Primary) }, { "secondary", w(q.Secondary) },
                { "checkedAt", q.CheckedAt }, { "stale", q.Stale }
            };
        }
        static Dictionary<string, object> BuildState()
        {
            var profiles = Core.GetProfiles();
            string currentKey = Core.CurrentAccountKey();
            var accounts = new List<object>();
            for (int i = 0; i < profiles.Count; i++)
            {
                var p = profiles[i];
                string msg;
                string health = Core.AuthHealth(p.AuthPath, out msg);
                if (health == "Ok" && Core.IsAuthInvalid(p)) health = "NeedsReauth";
                accounts.Add(new Dictionary<string, object>
                {
                    { "id", p.Id }, { "name", p.Name }, { "seed", i },
                    { "current", p.AccountKey == currentKey },
                    { "health", health }, { "lastUsed", p.LastUsed },
                    { "quota", QuotaDict(Core.QuotaFromMeta(p)) }
                });
            }
            var settings = Core.ReadSettings();
            string currentHealth = Core.CurrentAuthHealth();
            string currentProfileId = null;
            foreach (var p in profiles) if (p.AccountKey == currentKey) currentProfileId = p.Id;
            return new Dictionary<string, object>
            {
                { "accounts", accounts },
                { "currentNeedsRepair", currentHealth != null && currentHealth != "Ok" },
                { "currentProfileId", currentProfileId },
                { "theme", ResolveDark() ? "dark" : "light" },
                { "codexInstalled", true },
                { "settings", new Dictionary<string, object>
                    { { "themeMode", settings.ThemeMode }, { "autoStart", settings.AutoStart } } }
            };
        }
        static void PushState()
        {
            try { panel.PostEvent("state", BuildState()); }
            catch (Exception ex) { Core.WriteErrorLog("推送状态", ex); }
        }
        // 面板打开时逐个账号异步查额度,查到一个刷新一个,不卡界面
        static void RefreshQuotasAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                foreach (var p in Core.GetProfiles())
                {
                    try
                    {
                        string msg;
                        if (Core.AuthHealth(p.AuthPath, out msg) != "Ok") continue;
                        int httpStatus;
                        var q = Core.QueryQuota(p.AuthPath, 6000, out httpStatus);
                        if (q != null)
                        {
                            if (Core.IsAuthInvalid(p)) Core.SetAuthInvalid(p, false);
                            Core.SaveQuotaSnapshot(p, q);
                            PushState();
                        }
                        else if ((httpStatus == 401 || httpStatus == 403)
                            && !Core.AccessTokenExpired(p.AuthPath) && !Core.IsAuthInvalid(p))
                        {
                            // 令牌没过期却被服务器拒绝:登录已失效,卡片显示重新授权
                            Core.SetAuthInvalid(p, true);
                            PushState();
                        }
                    }
                    catch (Exception ex) { Core.WriteErrorLog("额度查询", ex); }
                }
            });
        }

        // ---------- 界面消息 ----------
        public static void HandleMessage(PanelForm form, string raw)
        {
            int id = 0;
            try
            {
                var req = Json.Deserialize<Dictionary<string, object>>(raw);
                id = Convert.ToInt32(req["id"]);
                string method = Convert.ToString(req["method"]);
                var args = req.ContainsKey("args") ? req["args"] as Dictionary<string, object> : null;
                object result = Dispatch(method, args);
                form.Reply(Json.Serialize(new Dictionary<string, object>
                    { { "id", id }, { "result", result } }));
            }
            catch (Exception ex)
            {
                Core.WriteErrorLog("处理界面消息", ex);
                form.Reply(Json.Serialize(new Dictionary<string, object>
                    { { "id", id }, { "error", ex.Message } }));
            }
        }
        static string ArgStr(Dictionary<string, object> args, string key)
        {
            if (args == null || !args.ContainsKey(key) || args[key] == null) return "";
            return Convert.ToString(args[key]);
        }
        static object Dispatch(string method, Dictionary<string, object> args)
        {
            switch (method)
            {
                case "getState":
                    return BuildState();
                case "openCodex":
                    Core.StartCodex();
                    return new Dictionary<string, object>();
                case "switch":
                    {
                        bool force = args != null && args.ContainsKey("force") && Convert.ToBoolean(args["force"]);
                        var r = Core.SwitchProfile(ArgStr(args, "id"), false, false, force);
                        RefreshBallOnUi();
                        PushState();
                        RefreshQuotasAsync();
                        return new Dictionary<string, object> { { "name", r.Name } };
                    }
                case "rename":
                    Core.RenameProfile(ArgStr(args, "id"), ArgStr(args, "name"));
                    RefreshBallOnUi(); PushState();
                    return new Dictionary<string, object>();
                case "remove":
                    Core.RemoveProfile(ArgStr(args, "id"));
                    RefreshBallOnUi(); PushState();
                    return new Dictionary<string, object>();
                case "move":
                    Core.MoveProfile(ArgStr(args, "id"), ArgStr(args, "dir"));
                    RefreshBallOnUi(); PushState();
                    return new Dictionary<string, object>();
                case "setTheme":
                    {
                        var s = Core.ReadSettings();
                        s.ThemeMode = ArgStr(args, "mode");
                        Core.WriteSettings(s);
                        RefreshBallOnUi(); PushState();
                        return new Dictionary<string, object>();
                    }
                case "setAutoStart":
                    {
                        bool enabled = Convert.ToBoolean(args["enabled"]);
                        SetAutoStart(enabled);
                        var s = Core.ReadSettings();
                        s.AutoStart = enabled;
                        Core.WriteSettings(s);
                        PushState();
                        return new Dictionary<string, object>();
                    }
                case "openUrl":
                    {
                        string url = ArgStr(args, "url");
                        if (url.StartsWith("https://chatgpt.com/") || url.StartsWith("https://auth.openai.com/"))
                            System.Diagnostics.Process.Start(url);
                        return new Dictionary<string, object>();
                    }
                case "copy":
                    {
                        string text = ArgStr(args, "text");
                        panel.BeginInvoke((Action)(() => Clipboard.SetText(text)));
                        return new Dictionary<string, object>();
                    }
                case "window":
                    {
                        string action = ArgStr(args, "action");
                        panel.BeginInvoke((Action)(() =>
                        {
                            // 收起/关闭一律隐藏回悬浮球:面板不进任务栏,真最小化会在桌面留标题小条
                            if (action == "minimize" || action == "close") { panel.Hide(); OnPanelHidden(); }
                            else if (action == "drag")
                            {
                                Native.ReleaseCapture();
                                Native.SendMessage(panel.Handle, Native.WM_NCLBUTTONDOWN,
                                    (IntPtr)Native.HTCAPTION, IntPtr.Zero);
                            }
                        }));
                        return new Dictionary<string, object>();
                    }
                case "importFile":
                    return ImportFile(ArgStr(args, "name"));
                case "wizardStart":
                    StartWizard(ArgStr(args, "name"), ArgStr(args, "targetId"));
                    return new Dictionary<string, object>();
                case "wizardOpenAuth":
                    if (!string.IsNullOrEmpty(wizAuthUrl))
                        System.Diagnostics.Process.Start(wizAuthUrl);
                    return new Dictionary<string, object>();
                case "wizardCancel":
                    StopWizard();
                    return new Dictionary<string, object>();
                case "jsError":
                    Core.WriteErrorLog("界面脚本错误", new Exception(ArgStr(args, "message")));
                    return new Dictionary<string, object>();
                default:
                    throw new Exception("未知操作");
            }
        }
        static void RefreshBallOnUi()
        {
            if (ball == null) return;
            if (ball.InvokeRequired) ball.BeginInvoke((Action)RefreshBall);
            else RefreshBall();
        }
        static void SetAutoStart(bool enabled)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (enabled)
                    key.SetValue("CodexAccountSwitcher",
                        "\"" + Application.ExecutablePath + "\"");
                else
                    key.DeleteValue("CodexAccountSwitcher", false);
            }
        }
        static object ImportFile(string name)
        {
            string picked = null;
            using (var done = new ManualResetEvent(false))
            {
                panel.BeginInvoke((Action)(() =>
                {
                    using (var dlg = new OpenFileDialog())
                    {
                        dlg.Title = "选择登录文件";
                        dlg.Filter = "登录文件 (auth.json)|*.json|所有文件 (*.*)|*.*";
                        if (dlg.ShowDialog(panel) == DialogResult.OK) picked = dlg.FileName;
                    }
                    done.Set();
                }));
                done.WaitOne();
            }
            if (picked == null)
                return new Dictionary<string, object> { { "cancelled", true } };
            string msg;
            string health = Core.AuthHealth(picked, out msg);
            if (health == "Invalid") throw new Exception(msg);
            if (health == "NeedsReauth")
            {
                // 坏文件已拦下、绝不换进 Codex;若是已有账号,带用户对该账号重新授权修复
                string badKey = null;
                try { badKey = Core.AuthAccountKey(picked); } catch { }
                foreach (var p in Core.GetProfiles())
                    if (p.AccountKey == badKey)
                        return new Dictionary<string, object>
                            { { "needsReauth", true }, { "targetId", p.Id }, { "targetName", p.Name } };
                return new Dictionary<string, object> { { "needsReauth", true } };
            }
            var r = Core.AddProfile(name, picked);
            RefreshBallOnUi(); PushState(); RefreshQuotasAsync();
            return new Dictionary<string, object> { { "updated", r.Updated } };
        }

        // ---------- 添加向导 ----------
        static void StartWizard(string name, string targetId)
        {
            StopWizard();
            wizName = name;
            wizTargetId = string.IsNullOrEmpty(targetId) ? null : targetId;
            wizAuthUrl = null;
            wizCodeIssuedAt = DateTime.MinValue;
            wizCodeSent = false;
            wizSession = Core.StartDeviceAuthSession();
            panel.BeginInvoke((Action)(() =>
            {
                wizTimer = new System.Windows.Forms.Timer { Interval = 700 };
                wizTimer.Tick += WizardTick;
                wizTimer.Start();
            }));
        }
        static void StopWizard()
        {
            if (wizTimer != null) { wizTimer.Stop(); wizTimer.Dispose(); wizTimer = null; }
            if (wizSession != null) { Core.StopDeviceAuthSession(wizSession); wizSession = null; }
        }
        static void WizardTick(object sender, EventArgs e)
        {
            try
            {
                if (wizSession == null) { StopWizard(); return; }
                string output = Core.DeviceAuthOutput(wizSession);
                var parsed = Core.ParseDeviceAuthOutput(output);
                if (parsed.Url != null) wizAuthUrl = parsed.Url;
                if (parsed.Code != null && !wizCodeSent)
                {
                    wizCodeSent = true;
                    wizCodeIssuedAt = DateTime.Now;
                    long expiresAtMs = (long)(wizCodeIssuedAt.AddMinutes(15).ToUniversalTime()
                        - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                    panel.PostEvent("wizard", new Dictionary<string, object>
                        { { "phase", "code" }, { "code", parsed.Code }, { "expiresAt", expiresAtMs } });
                }
                DateTime codeBase = wizCodeIssuedAt == DateTime.MinValue ? wizSession.StartedAt : wizCodeIssuedAt;
                if ((DateTime.Now - codeBase).TotalMinutes > 15)
                {
                    StopWizard();
                    panel.PostEvent("wizard", new Dictionary<string, object>
                        { { "phase", "error" }, { "kind", "expired" },
                          { "message", "一次性码已过期（15 分钟有效），点下面重新获取一个新码。" } });
                    return;
                }
                if (!wizSession.Proc.HasExited) return;
                // 授权程序结束:有完整登录文件才算成功
                string authPath = wizSession.AuthPath;
                string msg;
                bool ok = File.Exists(authPath) && Core.AuthHealth(authPath, out msg) == "Ok";
                if (!ok)
                {
                    string lower = (output ?? "").ToLowerInvariant();
                    string kind = "switch";
                    string message = "授权没完成。最常见原因是授权开关还没打开：请在浏览器里打开 设置 / Settings → 账户安全与登录 / Security and login，在 应用安全 / App security 区域打开「为 Codex、Excel、PowerPoint 和 Word 启用设备代码登录 / Enable device code sign-in for Codex, Excel, PowerPoint, and Word」，开完点下面重新获取一次性码。";
                    if (lower.Contains("phone") || lower.Contains("verification"))
                    {
                        kind = "phone";
                        message = "这个账号在浏览器确认时要求手机号验证，这是账号本身的安全验证，本应用无法绕过。可以换一个账号添加，或先在账号的安全设置里完成验证后再试。";
                    }
                    StopWizard();
                    panel.PostEvent("wizard", new Dictionary<string, object>
                        { { "phase", "error" }, { "kind", kind }, { "message", message } });
                    return;
                }
                if (wizTargetId != null)
                {
                    // 重新授权:核对是同一个账号,授权错账号不保存
                    string newKey = Core.AuthAccountKey(authPath);
                    Profile target = null;
                    foreach (var p in Core.GetProfiles()) if (p.Id == wizTargetId) target = p;
                    if (target == null || target.AccountKey != newKey)
                    {
                        StopWizard();
                        panel.PostEvent("wizard", new Dictionary<string, object>
                            { { "phase", "error" }, { "kind", "wrongAccount" }, { "message", "浏览器里登录的是另一个账号，和要修复的账号对不上，已取消保存、没有改动任何存档。请在浏览器里切换到正确的账号，再重新获取一次性码。" } });
                        return;
                    }
                }
                var r = Core.AddProfile(wizName, authPath);
                StopWizard();
                RefreshBallOnUi(); PushState(); RefreshQuotasAsync();
                panel.PostEvent("wizard", new Dictionary<string, object>
                    { { "phase", "done" }, { "updated", r.Updated } });
            }
            catch (Exception ex)
            {
                Core.WriteErrorLog("向导轮询", ex);
                StopWizard();
                panel.PostEvent("wizard", new Dictionary<string, object>
                    { { "phase", "error" }, { "message", "授权出了一点问题，请再试一次" } });
            }
        }

        // ---------- 命令行模式(测试/脚本) ----------
        static void RunCli(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            try
            {
                string cmd = args[0];
                if (cmd == "--list")
                {
                    string key = Core.CurrentAccountKey();
                    var rows = new List<object>();
                    foreach (var p in Core.GetProfiles())
                    {
                        string msg;
                        rows.Add(new Dictionary<string, object>
                        {
                            { "id", p.Id }, { "name", p.Name },
                            { "current", p.AccountKey == key },
                            { "lastUsed", p.LastUsed }, { "sortOrder", p.SortOrder },
                            { "health", Core.AuthHealth(p.AuthPath, out msg) }
                        });
                    }
                    Console.WriteLine(Json.Serialize(rows));
                }
                else if (cmd == "--quota")
                {
                    foreach (var p in Core.GetProfiles())
                    {
                        var q = Core.RefreshQuota(p, 8000);
                        if (q == null) { Console.WriteLine(p.Name + " quota=none"); continue; }
                        Console.WriteLine("{0} primaryUsed={1} primaryReset={2} secondaryUsed={3} secondaryReset={4} stale={5} checkedAt={6}",
                            p.Name,
                            q.Primary != null ? q.Primary.UsedPercent.ToString("0.#") : "-",
                            q.Primary != null ? q.Primary.ResetAt : "-",
                            q.Secondary != null ? q.Secondary.UsedPercent.ToString("0.#") : "-",
                            q.Secondary != null ? q.Secondary.ResetAt : "-",
                            q.Stale, q.CheckedAt);
                    }
                }
                else if (cmd == "--health")
                {
                    string msg;
                    Console.WriteLine("HEALTH status={0} message={1}", Core.AuthHealth(args[1], out msg), msg);
                }
                else if (cmd == "--add")
                {
                    string msg;
                    string health = Core.AuthHealth(args[2], out msg);
                    var r = Core.AddProfile(args[1], args[2]);
                    Console.WriteLine("ADDED id={0} name={1} updated={2} health={3}", r.Id, r.Name, r.Updated, health);
                }
                else if (cmd == "--rename")
                    Console.WriteLine("RENAMED name=" + Core.RenameProfile(args[1], args[2]));
                else if (cmd == "--remove")
                    Console.WriteLine("REMOVED name=" + Core.RemoveProfile(args[1]));
                else if (cmd == "--move")
                    Console.WriteLine("MOVED moved=" + Core.MoveProfile(args[1], args[2]));
                else if (cmd == "--save-current")
                {
                    var p = Core.SaveCurrentProfile(null);
                    Console.WriteLine(p != null ? "SAVED id=" + p.Id + " name=" + p.Name : (Core.CurrentAuthHealth() == null ? "NO_CURRENT_AUTH" : "CURRENT_NEEDS_REPAIR"));
                }
                else if (cmd == "--switch")
                {
                    bool noClose = Array.IndexOf(args, "--no-close") >= 0;
                    bool noRestart = Array.IndexOf(args, "--no-restart") >= 0;
                    bool force = Array.IndexOf(args, "--force") >= 0;
                    var r = Core.SwitchProfile(args[1], noClose, noRestart, force);
                    Console.WriteLine("SWITCHED name={0} alreadyCurrent={1}", r.Name, r.AlreadyCurrent);
                }
                else if (cmd == "--parse-device-auth")
                {
                    var r = Core.ParseDeviceAuthOutput(args[1]);
                    Console.WriteLine("PARSED url={0} code={1}", r.Url, r.Code);
                }
                else if (cmd == "--device-auth-probe")
                {
                    Core.DeviceAuthSession session = null;
                    try
                    {
                        session = Core.StartDeviceAuthSession();
                        DateTime deadline = DateTime.Now.AddSeconds(25);
                        Core.DeviceAuthParsed parsed = null;
                        while (DateTime.Now < deadline)
                        {
                            Thread.Sleep(500);
                            parsed = Core.ParseDeviceAuthOutput(Core.DeviceAuthOutput(session));
                            if (parsed.Url != null && parsed.Code != null) break;
                            if (session.Proc.HasExited) break;
                        }
                        string host = "";
                        if (parsed != null && parsed.Url != null)
                            try { host = new Uri(parsed.Url).Host; } catch { }
                        Console.WriteLine("PROBE urlHost={0} hasCode={1} exited={2}",
                            host, parsed != null && parsed.Code != null, session.Proc.HasExited);
                    }
                    finally { if (session != null) Core.StopDeviceAuthSession(session); }
                }
                else Console.WriteLine("未知操作: " + cmd);
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR " + ex.Message);
                Environment.ExitCode = 1;
            }
        }
    }
}
