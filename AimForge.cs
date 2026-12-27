// AimForge - free crosshair overlay and screen color tool for Windows 10/11.
// The window you see is ui.html, shown by Microsoft Edge. This program does the Windows work:
// the overlay, hotkeys, screen colors and saving. It listens on this computer only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AimForgeApp
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int W, H; public SIZE(int w, int h) { W = w; H = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)]
        public struct COLOREFFECT { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)] public float[] M; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern bool GetDeviceGammaRamp(IntPtr hDC, [Out] ushort[] ramp);
        [DllImport("gdi32.dll")] public static extern bool SetDeviceGammaRamp(IntPtr hDC, [In] ushort[] ramp);
        [DllImport("magnification.dll")] public static extern bool MagInitialize();
        [DllImport("magnification.dll")] public static extern bool MagUninitialize();
        [DllImport("magnification.dll")] public static extern bool MagSetFullscreenColorEffect(ref COLOREFFECT effect);
    }

    class Overlay : Form
    {
        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // layered, click-through, tool window, never takes focus, topmost
                cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8;
                return cp;
            }
        }

        public void Draw(Bitmap bmp, int monitor, int offX, int offY, int opacity)
        {
            Screen[] screens = Screen.AllScreens;
            Rectangle area = screens[Math.Max(0, Math.Min(monitor, screens.Length - 1))].Bounds;
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = Native.SelectObject(memDc, hBmp);

            Native.POINT dst = new Native.POINT(area.Left + area.Width / 2 - bmp.Width / 2 + offX,
                                                area.Top + area.Height / 2 - bmp.Height / 2 + offY);
            Native.SIZE size = new Native.SIZE(bmp.Width, bmp.Height);
            Native.POINT src = new Native.POINT(0, 0);
            Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
            blend.Alpha = (byte)(Math.Max(10, Math.Min(100, opacity)) * 255 / 100);
            blend.Format = 1;
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);

            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBmp);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // Screen colors: a color matrix (Windows Magnification) plus a gamma ramp.
    class ScreenColors
    {
        readonly string backup;
        ushort[] original;
        bool magReady;

        public ScreenColors(string folder)
        {
            backup = Path.Combine(folder, "gamma.bak");
            // if AimForge was ended by force last time, put the old gamma back
            try
            {
                if (File.Exists(backup))
                {
                    byte[] bytes = File.ReadAllBytes(backup);
                    if (bytes.Length == 768 * 2)
                    {
                        ushort[] ramp = new ushort[768];
                        Buffer.BlockCopy(bytes, 0, ramp, 0, bytes.Length);
                        SetRamp(ramp);
                    }
                    File.Delete(backup);
                }
            }
            catch (IOException) { }
        }

        static bool SetRamp(ushort[] ramp)
        {
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            bool ok = Native.SetDeviceGammaRamp(dc, ramp);
            Native.ReleaseDC(IntPtr.Zero, dc);
            return ok;
        }

        // returns a message when Windows refuses part of the change
        public string Apply(float[] matrix, ushort[] curve)
        {
            string problem = "";
            if (!magReady) magReady = Native.MagInitialize();
            Native.COLOREFFECT effect = new Native.COLOREFFECT();
            effect.M = matrix;
            if (!magReady || !Native.MagSetFullscreenColorEffect(ref effect))
                problem = "Windows did not accept the color change on this PC.";

            bool flat = true;
            for (int i = 0; i < 256; i++) if (Math.Abs(curve[i] - i * 257) > 300) flat = false;
            if (flat) RestoreRamp();
            else
            {
                if (original == null)
                {
                    ushort[] now = new ushort[768];
                    IntPtr dc = Native.GetDC(IntPtr.Zero);
                    bool got = Native.GetDeviceGammaRamp(dc, now);
                    Native.ReleaseDC(IntPtr.Zero, dc);
                    if (got)
                    {
                        original = now;
                        byte[] bytes = new byte[768 * 2];
                        Buffer.BlockCopy(now, 0, bytes, 0, bytes.Length);
                        try { File.WriteAllBytes(backup, bytes); }
                        catch (IOException) { }
                    }
                }
                ushort[] ramp = new ushort[768];
                for (int i = 0; i < 768; i++) ramp[i] = curve[i % 256];
                if (original == null || !SetRamp(ramp))
                    problem = "Windows limits this light setting. Try smaller Dark, Black or Gamma values.";
            }
            return problem;
        }

        void RestoreRamp()
        {
            if (original == null) return;
            SetRamp(original);
            original = null;
            try { File.Delete(backup); }
            catch (IOException) { }
        }

        public void Reset()
        {
            if (magReady)
            {
                Native.COLOREFFECT identity = new Native.COLOREFFECT();
                identity.M = new float[25];
                for (int i = 0; i < 5; i++) identity.M[i * 6] = 1;
                Native.MagSetFullscreenColorEffect(ref identity);
                Native.MagUninitialize();
                magReady = false;
            }
            RestoreRamp();
        }
    }

    // A hidden window that owns the hotkeys, tray icon and overlay.
    class Host : Form
    {
        public const int Port = 47823;
        readonly string folder;
        readonly string token;
        readonly Overlay overlay = new Overlay();
        readonly ScreenColors colors;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        Bitmap crosshair;
        int monitor, offX, offY, opacity = 100;
        bool crossOn, colorOn, ready;
        float[] matrix;
        ushort[] curve;
        int changes, settingsRequests;
        string colorProblem = "", keyProblem = "";
        TimeSpan lastCpu;
        DateTime lastTime = DateTime.UtcNow;

        public Host(string folder, TcpListener listener)
        {
            this.folder = folder;
            byte[] random = new byte[24];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
            token = BitConverter.ToString(random).Replace("-", "");
            colors = new ScreenColors(folder);

            ShowInTaskbar = false;
            IntPtr handle = Handle; // create the window now, without showing it

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open AimForge", null, delegate { OpenWindow(); });
            menu.Items.Add("Show / hide crosshair", null, delegate { ToggleCrosshair(); });
            menu.Items.Add("Reset screen colors", null, delegate { ColorsOff(); });
            menu.Items.Add("Quit", null, delegate { Quit(); });
            tray.Icon = SystemIcons.Application;
            tray.Text = "AimForge";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenWindow(); };
            tray.Visible = true;

            SetHotkeys("Ctrl + Alt + C", "F2", "Ctrl + Shift + C");

            timer.Interval = 1000;
            timer.Tick += delegate
            {
                if (overlay.Visible) Native.SetWindowPos(overlay.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
            };
            timer.Start();

            Thread server = new Thread(delegate()
            {
                while (true)
                {
                    TcpClient client;
                    try { client = listener.AcceptTcpClient(); }
                    catch (SocketException) { return; }
                    ThreadPool.QueueUserWorkItem(delegate { Serve(client); });
                }
            });
            server.IsBackground = true;
            server.Start();

            OpenWindow();
        }

        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

        // ---------- window, overlay, hotkeys ----------

        void OpenWindow()
        {
            IntPtr existing = Native.FindWindow("Chrome_WidgetWin_1", "AimForge");
            if (existing != IntPtr.Zero)
            {
                if (Native.IsIconic(existing)) Native.ShowWindow(existing, 9);
                Native.SetForegroundWindow(existing);
                return;
            }
            string url = "http://127.0.0.1:" + Port + "/?t=" + token;
            string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AimForge\\window");
            string args = "--app=" + url + " --window-size=1040,800 --no-first-run --user-data-dir=\"" + profile + "\"";
            string[] places = {
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") };
            foreach (string place in places)
            {
                if (place == null) continue;
                string edge = Path.Combine(place, "Microsoft\\Edge\\Application\\msedge.exe");
                if (File.Exists(edge)) { Process.Start(edge, args); return; }
            }
            MessageBox.Show("Microsoft Edge was not found. AimForge needs it to show its window.", "AimForge");
        }

        void ShowCrosshair()
        {
            if (!crossOn || crosshair == null) { overlay.Hide(); return; }
            if (!overlay.Visible) overlay.Show();
            overlay.Draw(crosshair, monitor, offX, offY, opacity);
        }

        void ToggleCrosshair() { crossOn = !crossOn; changes++; ShowCrosshair(); }

        void ApplyColors()
        {
            if (colorOn && matrix != null) colorProblem = colors.Apply(matrix, curve);
            else { colors.Reset(); colorProblem = ""; }
        }

        void ColorsOff() { colorOn = false; changes++; ApplyColors(); }

        static bool ParseHotkey(string text, out uint mods, out uint vk)
        {
            mods = 0x4000; // no auto-repeat
            vk = 0;
            foreach (string raw in text.Split('+'))
            {
                string part = raw.Trim();
                if (part == "Ctrl") mods |= 0x2;
                else if (part == "Alt") mods |= 0x1;
                else if (part == "Shift") mods |= 0x4;
                else
                {
                    if (part.Length == 1 && char.IsDigit(part[0])) part = "D" + part;
                    try { vk = (uint)(Keys)Enum.Parse(typeof(Keys), part, true); }
                    catch (ArgumentException) { return false; }
                }
            }
            return vk != 0;
        }

        void SetHotkeys(string cross, string settings, string color)
        {
            string[] keys = { cross, settings, color, "Ctrl + Alt + 0" };
            keyProblem = "";
            for (int i = 0; i < keys.Length; i++)
            {
                Native.UnregisterHotKey(Handle, i + 1);
                uint mods, vk;
                if (!ParseHotkey(keys[i], out mods, out vk) || !Native.RegisterHotKey(Handle, i + 1, mods, vk))
                    keyProblem = "The keybind " + keys[i] + " is used by another app. Choose a different one.";
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) // hotkey
            {
                int id = m.WParam.ToInt32();
                if (id == 1) ToggleCrosshair();
                if (id == 2) { settingsRequests++; OpenWindow(); }
                if (id == 3) { colorOn = !colorOn; changes++; ApplyColors(); }
                if (id == 4) ColorsOff();
            }
            base.WndProc(ref m);
        }

        void Quit()
        {
            colors.Reset();
            tray.Visible = false;
            tray.Dispose();
            overlay.Close();
            IntPtr window = Native.FindWindow("Chrome_WidgetWin_1", "AimForge");
            if (window != IntPtr.Zero) Native.PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            Application.ExitThread();
        }

        // ---------- messages from the window ----------

        string Status()
        {
            Process me = Process.GetCurrentProcess();
            TimeSpan cpu = me.TotalProcessorTime;
            DateTime now = DateTime.UtcNow;
            double wall = (now - lastTime).TotalMilliseconds * Environment.ProcessorCount;
            double percent = wall > 0 && lastCpu != TimeSpan.Zero ? (cpu - lastCpu).TotalMilliseconds / wall * 100 : 0;
            lastCpu = cpu;
            lastTime = now;
            return string.Join("|", new string[] {
                ready ? "1" : "0", crossOn ? "1" : "0", colorOn ? "1" : "0",
                changes.ToString(), settingsRequests.ToString(),
                percent.ToString("0.0", CultureInfo.InvariantCulture),
                (me.WorkingSet64 / 1048576).ToString(), Screen.AllScreens.Length.ToString(),
                keyProblem.Length > 0 ? keyProblem : colorProblem });
        }

        // runs on the main thread
        string Handle_(string method, string path, string body)
        {
            string stateFile = Path.Combine(folder, "state.json");
            if (method == "GET" && path == "/status") return Status();
            if (method == "GET" && path == "/state") return File.Exists(stateFile) ? File.ReadAllText(stateFile) : "";
            if (method != "POST") return "";
            if (path == "/state") File.WriteAllText(stateFile, body);
            if (path == "/keys")
            {
                string[] k = body.Split('|');
                if (k.Length == 3) SetHotkeys(k[0], k[1], k[2]);
            }
            if (path == "/overlay")
            {
                string[] p = body.Split('|');
                if (p.Length == 6)
                {
                    crossOn = p[0] == "1";
                    monitor = int.Parse(p[1]);
                    offX = int.Parse(p[2]);
                    offY = int.Parse(p[3]);
                    opacity = int.Parse(p[4]);
                    using (MemoryStream stream = new MemoryStream(Convert.FromBase64String(p[5])))
                    using (Image image = Image.FromStream(stream))
                    {
                        Bitmap next = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppPArgb);
                        using (Graphics g = Graphics.FromImage(next)) g.DrawImage(image, 0, 0, image.Width, image.Height);
                        if (crosshair != null) crosshair.Dispose();
                        crosshair = next;
                    }
                    ready = true;
                    ShowCrosshair();
                }
            }
            if (path == "/color")
            {
                string[] p = body.Split('|');
                if (p.Length == 3)
                {
                    string[] m = p[1].Split(',');
                    string[] c = p[2].Split(',');
                    if (m.Length == 25 && c.Length == 256)
                    {
                        matrix = new float[25];
                        for (int i = 0; i < 25; i++) matrix[i] = float.Parse(m[i], CultureInfo.InvariantCulture);
                        curve = new ushort[256];
                        for (int i = 0; i < 256; i++) curve[i] = ushort.Parse(c[i], CultureInfo.InvariantCulture);
                        colorOn = p[0] == "1";
                        ApplyColors();
                    }
                }
            }
            if (path == "/quit") BeginInvoke((MethodInvoker)delegate { Thread.Sleep(200); Quit(); });
            return "ok";
        }

        static byte[] Resource(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (MemoryStream m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        static void Reply(Stream stream, string status, string type, byte[] data)
        {
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type +
                "\r\nContent-Length: " + data.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            stream.Write(head, 0, head.Length);
            stream.Write(data, 0, data.Length);
        }

        void Serve(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 5000;
                    NetworkStream stream = client.GetStream();
                    StringBuilder header = new StringBuilder();
                    while (!header.ToString().EndsWith("\r\n\r\n"))
                    {
                        int b = stream.ReadByte();
                        if (b < 0 || header.Length > 16000) return;
                        header.Append((char)b);
                    }
                    string[] lines = header.ToString().Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                    string[] first = lines[0].Split(' ');
                    if (first.Length < 2) return;
                    Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int colon = lines[i].IndexOf(':');
                        if (colon > 0) headers[lines[i].Substring(0, colon)] = lines[i].Substring(colon + 1).Trim();
                    }
                    string method = first[0], path = first[1].Split('?')[0];
                    string host, given, lengthText;
                    int length = 0;
                    if (!headers.TryGetValue("Host", out host) || host != "127.0.0.1:" + Port) return;
                    if (headers.TryGetValue("Content-Length", out lengthText)) int.TryParse(lengthText, out length);
                    if (length < 0 || length > 8000000) return;
                    byte[] body = new byte[length];
                    int read = 0;
                    while (read < length)
                    {
                        int n = stream.Read(body, read, length - read);
                        if (n <= 0) return;
                        read += n;
                    }
                    byte[] empty = new byte[0];

                    if (method == "GET" && path == "/") { Reply(stream, "200 OK", "text/html; charset=utf-8", Resource("ui.html")); return; }
                    if (method == "GET" && (path == "/bg-classic.png" || path == "/bg-hard.png" || path == "/bg-chill.png" || path == "/bg-perf.png"))
                    { Reply(stream, "200 OK", "image/png", Resource(path.Substring(1))); return; }
                    // a second copy of AimForge asks the first one to show its window
                    if (path == "/show") { BeginInvoke((MethodInvoker)OpenWindow); Reply(stream, "200 OK", "text/plain", empty); return; }
                    // everything else needs the secret that only our own window has
                    if (!headers.TryGetValue("X-Token", out given) || given != token) { Reply(stream, "403 Forbidden", "text/plain", empty); return; }

                    string text = Encoding.UTF8.GetString(body);
                    string answer = (string)Invoke(new Func<string>(delegate { return Handle_(method, path, text); }));
                    Reply(stream, "200 OK", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(answer));
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (InvalidOperationException) { }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }

        [STAThread]
        static void Main()
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AimForge");
            Directory.CreateDirectory(folder);

            TcpListener listener = new TcpListener(IPAddress.Loopback, Port);
            listener.ExclusiveAddressUse = true;
            try { listener.Start(); }
            catch (SocketException)
            {
                // already running: ask it to show its window
                try
                {
                    using (WebClient web = new WebClient())
                    {
                        web.Proxy = null;
                        web.DownloadString("http://127.0.0.1:" + Port + "/show");
                    }
                }
                catch (WebException) { MessageBox.Show("Another program is using AimForge's port (" + Port + ").", "AimForge"); }
                return;
            }

            Host host = new Host(folder, listener);
            Application.Run();
            GC.KeepAlive(host);
            listener.Stop();
        }
    }
}
