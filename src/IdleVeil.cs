// IdleVeil: a screensaver-style overlay that protects OLED screens from burn-in
// without getting in the way of remote control, streaming or automation tools.
//
// Unlike a real Windows screensaver it stays on the normal desktop:
//  - the window is excluded from screen capture, so screenshots and streams show the desktop underneath
//  - it never takes focus and clicks pass through it
//  - it hides on real mouse/keyboard input or when a watched file grows; input injected by AI agents
//    and automation is ignored unless that option is turned off
//  - it stays off while a fullscreen app asks to keep the display on (video playback)
//  - it can turn one monitor off for real (e.g. an OLED, so it can run pixel cleaning) by detaching it
//  - it hides the mouse cursor while showing, and has a tray icon for options
//
// Usage: IdleVeil.exe [--idle seconds] [--mode random|matrix|mystify|starfield|aurora|spectrum|fireflies|fire|snow|life|plasma|clock|blank]
//                     [--screens span|each|mirror|perscreen] [--watch file] [--fps n] [--gdi] [--stats]
//                     [--preview] [--settings] [--ignore-display-requests] [--exit]
//        IdleVeil.exe --render-test <dir> [--mode id] [--screens m] [--frames n]   (PNGs of the GPU scenes, see Gpu/RenderTest.cs)
// Drawing: Gpu/ (Direct3D 11, one window per monitor, docs/renderer.md), with the GDI SaverForm below as the fallback.
// Settings: Settings/ (the settings window; the tray menu only has Show now, Pause, Settings... and Exit).
// Build: ..\build.ps1 (uses the .NET Framework csc.exe that ships with Windows; C# 5 only).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace IdleVeil
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("powrprof.dll")] public static extern uint CallNtPowerInformation(int level, IntPtr inBuf, uint inLen, out uint outBuf, uint outLen);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] public static extern bool PatBlt(IntPtr hdc, int x, int y, int w, int h, uint rop);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [DllImport("gdi32.dll")] public static extern IntPtr CreatePen(int style, int width, uint color);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool Polyline(IntPtr hdc, POINT[] pts, int count);

        // Scaled blits from a small off-screen canvas (see Savers.cs), and a DIB section so a
        // scene can write its pixels as plain ints.
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public int bmiColors; }

        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] public static extern int SetStretchBltMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] public static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeout, uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern bool TextOutW(IntPtr hdc, int x, int y, string s, int count);
        [DllImport("gdi32.dll")] public static extern uint SetTextColor(IntPtr hdc, uint color);
        [DllImport("gdi32.dll")] public static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] public static extern bool SetTextAlign(IntPtr hdc, uint align);
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int CX, CY; }
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern bool GetTextExtentPoint32W(IntPtr hdc, string s, int count, out SIZE size);

        public const int COLORONCOLOR = 3;

        [DllImport("user32.dll")] public static extern IntPtr CreateCursor(IntPtr inst, int hotX, int hotY, int w, int h, byte[] andMask, byte[] xorMask);
        [DllImport("user32.dll")] public static extern bool SetSystemCursor(IntPtr cursor, uint id);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint flags);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);

        public const uint SRCCOPY = 0x00CC0020, BLACKNESS = 0x00000042;
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

        const int GWL_STYLE = -16;
        const int WS_CAPTION = 0x00C00000;   // WS_BORDER | WS_DLGFRAME

        const int SystemExecutionState = 16;
        const uint ES_DISPLAY_REQUIRED = 0x2;

        public static uint LastInputTick()
        {
            var info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(info);
            GetLastInputInfo(ref info);
            return info.dwTime;
        }

        public static bool DisplayRequired()
        {
            uint state;
            return CallNtPowerInformation(SystemExecutionState, IntPtr.Zero, 0, out state, 4) == 0
                && (state & ES_DISPLAY_REQUIRED) != 0;
        }

        // True when the foreground window covers a whole monitor (fullscreen video, games), but not the desktop itself.
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        static uint cachedPid;
        static string cachedName;

        // Exe name (lower case, with .exe) of the app that owns the foreground window, or null for the desktop/taskbar.
        public static string ForegroundApp()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(h, cls, 64);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "NotifyIconOverflowWindow") return null;
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == 0) return null;
            if (pid == cachedPid) return cachedName;
            string name = null;
            try { name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant() + ".exe"; } catch { }
            cachedPid = pid; cachedName = name;
            return name;
        }

        public static bool ForegroundIsFullscreen()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(h, cls, 64);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
            // A maximized normal window (one with a caption) reaches past the screen edges, so it
            // doesn't count. A maximized borderless window (a borderless game) has no caption and
            // should count.
            if (IsZoomed(h) && (GetWindowLong(h, GWL_STYLE) & WS_CAPTION) != 0) return false;
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            Rectangle m = Screen.FromHandle(h).Bounds;
            // DWM may inset a borderless window by a pixel or two.
            return r.L <= m.Left + 2 && r.T <= m.Top + 2 && r.R >= m.Right - 2 && r.B >= m.Bottom - 2;
        }
    }

    // Swaps every system cursor for a blank one. The overlay is click-through, so the cursor
    // belongs to whatever window is underneath and the normal per-window hiding doesn't work.
    static class CursorHider
    {
        static readonly uint[] Ids = { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651 };
        static bool hidden;

        public static void Hide()
        {
            if (hidden) return;
            var andMask = new byte[32 * 4];
            var xorMask = new byte[32 * 4];
            for (int i = 0; i < andMask.Length; i++) andMask[i] = 0xFF;
            foreach (uint id in Ids)
                Native.SetSystemCursor(Native.CreateCursor(IntPtr.Zero, 0, 0, 32, 32, andMask, xorMask), id);
            hidden = true;
        }

        // Reloads the user's cursor scheme. Safe to call any time (also at startup, in case we crashed while hidden).
        public static void Restore()
        {
            Native.SystemParametersInfo(0x0057 /* SPI_SETCURSORS */, 0, IntPtr.Zero, 0);
            hidden = false;
        }
    }

    // Settings and logs live in %APPDATA%\IdleVeil, unless IdleVeil.ini sits next to the exe (portable mode).
    // A build from source without its own ini uses %APPDATA%\IdleVeilDev, never the installed copy's folder.
    static class AppPaths
    {
        public static readonly string Dir = PickDir();
        public static readonly string Settings = Path.Combine(Dir, "IdleVeil.ini");
        public static string Logs { get { return AppLog.Dir; } }

        static string PickDir()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            if (File.Exists(Path.Combine(exeDir, "IdleVeil.ini"))) return exeDir;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Updater.IsDevBuild() ? "IdleVeilDev" : "IdleVeil");
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }
    }

    // "Start with Windows" is a per-user entry under HKCU\...\Run (no admin rights needed).
    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Name { get { return Program.InstanceName; } }   // a dev build never touches the installed copy's entry

        static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

        public static bool Enabled
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(Name) != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(Name, Command);
                    else if (k.GetValue(Name) != null) k.DeleteValue(Name);
                }
            }
        }
    }

    class Options
    {
        public int IdleSeconds = 300;
        public string Mode = "random";
        public string WatchFile;
        public int Fps = 30;                      // GDI frame rate
        public int GpuFps = 60;                   // GPU frame-rate cap (vsync paces below it)
        public string Screens = "each";           // span | each | mirror | perscreen (GPU renderer only)
        public Dictionary<string, string> SceneFor = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // perscreen: EDID id -> scene
        public List<ScreenGroup> Groups = new List<ScreenGroup>();   // screens=groups: which screens share a scene
        public string LeftOut = "black";          // screens in no group: black (still protected) | none (no veil there)
        public Dictionary<string, Point> Place = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);   // EDID id -> where the screen sits in a span group (desktop coordinates)
        public bool ForceGdi;                     // never use the GPU renderer
        public string RenderTestDir;             // --render-test: write PNGs and exit
        public int RenderTestFrames = 3;
        public bool Preview;
        public string KeepOnFor = "fullscreen";   // honour "keep the display on" requests: fullscreen | always | never
        public bool HideCursor = true;
        public bool IgnoreInjected = true;        // only real mouse/keyboard input counts as activity
        public string OffMode = "standby";        // how screens are turned off: standby (DDC/CI) | detach
        public List<string> OffMonitors = new List<string>();   // EDID ids of the screens to turn off, e.g. AUS2740
        public bool OffWaitForApps = true;        // standby: wait while an app has asked Windows to keep the display on
        public bool OffGsudo;                     // name display requests with gsudo instead of running as admin
        public List<string> NoVeilApps = new List<string>();   // never veil while one of these exes is focused
        public bool AutoUpdate = true;            // install new releases from GitHub automatically
        public bool AfterUpdate;                  // started by the updater; wait for the old copy to quit
        public bool Debug;                        // log idle state every 10 s
        public int OffAfterSeconds = 300;         // how long after the veil appears
        public bool AudioTest;                    // --audio-test: list audio devices, then levels of the chosen one for 5 s
        public bool PowerTest;                    // --power-test: screens, DDC power support and power requests
        public List<string> RandomPool;           // scenes Random may pick; null = the default set (SceneCatalog)
        public bool OpenSettings;                 // --settings: open the settings window (in the running copy if there is one)
        public bool Exit;
        public string CrashTest;                  // --crash-test ui|render|thread: throw on purpose (tests crash reports)

        static string SettingsPath { get { return AppPaths.Settings; } }

        // Settings chosen in the settings window override the command-line defaults.
        public void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                Groups.Clear();
                Place.Clear();
                foreach (string line in File.ReadAllLines(SettingsPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                    if (k == "mode") Mode = v.ToLowerInvariant();
                    else if (k == "screens") Screens = ScreenModes.Name(ScreenModes.Parse(v));
                    else if (k == "renderer") ForceGdi = v.ToLowerInvariant() == "gdi";
                    else if (k == "musicviz" || k == "musicclock" || k == "musicpool" || k.StartsWith("musicviz.")) MusicConfig.Set(line.Substring(0, eq).Trim(), v);
                    else if (k == "clockscreen") SpanConfig.Set(k, v);
                    else if (k == "audiodevice") AudioConfig.Set(v);
                    else if (k == "audiosensitivity") { int n; if (int.TryParse(v, out n)) AudioConfig.SetSensitivity(n); }
                    else if (k.StartsWith("group.")) { ScreenGroup g = ScreenGroup.Parse(v); if (g != null) Groups.Add(g); }
                    else if (k == "leftout") LeftOut = v.ToLowerInvariant() == "none" ? "none" : "black";
                    else if (k.StartsWith("place."))
                    {
                        string[] xy = v.Split(',');
                        int px, py;
                        if (xy.Length == 2 && int.TryParse(xy[0], out px) && int.TryParse(xy[1], out py)) Place[line.Substring(0, eq).Trim().Substring(6)] = new Point(px, py);
                    }
                    else if (k.StartsWith("scene.") && v != "") SceneFor[line.Substring(0, eq).Trim().Substring(6)] = v.ToLowerInvariant();
                    else if (k == "idle") IdleSeconds = int.Parse(v);
                    else if (k == "hidecursor") HideCursor = v == "1" || v.ToLowerInvariant() == "true";
                    else if (k == "ignoreinjected") IgnoreInjected = v == "1" || v.ToLowerInvariant() == "true";
                    else if (k == "keeponfor") KeepOnFor = v.ToLowerInvariant();
                    else if (k == "offmonitor") { if (OffMonitors.Count == 0 && v != "") OffMonitors.Add(v); }
                    else if (k == "offmonitors") SetOffMonitors(v);
                    else if (k == "offmode") OffMode = v.ToLowerInvariant() == "detach" ? "detach" : "standby";
                    else if (k == "offwaitapps") OffWaitForApps = v == "1" || v.ToLowerInvariant() == "true";
                    else if (k == "offgsudo") OffGsudo = v == "1" || v.ToLowerInvariant() == "true";
                    else if (k == "offafter") OffAfterSeconds = int.Parse(v);
                    else if (k == "debug") Debug = v == "1";
                    else if (k == "logdays") { int d; if (int.TryParse(v, out d) && d > 0) AppLog.Days = d; }
                    else if (k == "randompool") RandomPool = SceneCatalog.ParsePool(v);
                    else if (k == "autoupdate") AutoUpdate = v == "1" || v.ToLowerInvariant() == "true";
                    else if (k == "noveilapps")
                    {
                        NoVeilApps.Clear();
                        foreach (string a in v.Split(',')) if (a.Trim() != "") NoVeilApps.Add(a.Trim().ToLowerInvariant());
                    }
                }
            }
            catch (Exception ex) { Program.Log("settings load error: " + ex.Message); }
            ApplyLogLevel();
            MonitorPower.UseGsudo = OffGsudo;
        }

        public void ApplyLogLevel() { AppLog.Min = Debug || DebugFlag ? LogLevel.Debug : LogLevel.Info; }
        static bool DebugFlag;   // --debug: debug logging for this run, whatever the ini says

        // Screens to turn off once the veil has shown for a while: any number of EDID ids.
        public bool OffSelected(string id)
        {
            if (id == null) return false;
            foreach (string s in OffMonitors) if (string.Equals(s, id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void SetOffMonitors(string list)
        {
            OffMonitors.Clear();
            if (list == null) return;
            foreach (string s in list.Split(','))
            {
                string id = s.Trim();
                if (id != "" && !OffSelected(id)) OffMonitors.Add(id);
            }
        }

        public void SetOffSelected(string id, bool on)
        {
            if (on) { if (!OffSelected(id)) OffMonitors.Add(id); }
            else
                for (int i = OffMonitors.Count - 1; i >= 0; i--)
                    if (string.Equals(OffMonitors[i], id, StringComparison.OrdinalIgnoreCase)) OffMonitors.RemoveAt(i);
        }

        // The ini lines, in file order.
        public List<string> Lines()
        {
            var lines = new List<string> {
                "mode=" + Mode, "idle=" + IdleSeconds, "hidecursor=" + (HideCursor ? "1" : "0"),
                "ignoreinjected=" + (IgnoreInjected ? "1" : "0"), "keeponfor=" + KeepOnFor,
                "offmode=" + OffMode, "offmonitors=" + string.Join(",", OffMonitors.ToArray()),
                "offwaitapps=" + (OffWaitForApps ? "1" : "0"), "offgsudo=" + (OffGsudo ? "1" : "0"),
                "offafter=" + OffAfterSeconds, "noveilapps=" + string.Join(",", NoVeilApps.ToArray()), "autoupdate=" + (AutoUpdate ? "1" : "0"),
                "debug=" + (Debug ? "1" : "0"), "logdays=" + AppLog.Days, "screens=" + Screens, "renderer=" + (ForceGdi ? "gdi" : "gpu"),
                "musicviz=" + MusicConfig.Viz, "musicclock=" + MusicConfig.Clock, "clockscreen=" + SpanConfig.ClockScreen, "audiodevice=" + AudioConfig.Device,
                "audiosensitivity=" + AudioConfig.Sensitivity };
            MusicConfig.SaveExtra(lines);
            if (RandomPool != null) lines.Add("randompool=" + string.Join(",", RandomPool.ToArray()));
            foreach (var kv in SceneFor) lines.Add("scene." + kv.Key + "=" + kv.Value);
            for (int i = 0; i < Groups.Count; i++) lines.Add("group." + (i + 1) + "=" + Groups[i].Serialize());
            lines.Add("leftout=" + LeftOut);
            foreach (var kv in Place) lines.Add("place." + kv.Key + "=" + kv.Value.X + "," + kv.Value.Y);
            return lines;
        }

        // Settings as key -> value, to log what changed.
        public Dictionary<string, string> Snapshot()
        {
            var d = new Dictionary<string, string>();
            foreach (string l in Lines())
            {
                int eq = l.IndexOf('=');
                if (eq > 0) d[l.Substring(0, eq)] = l.Substring(eq + 1);
            }
            return d;
        }

        // "idle 120→300, mode fire→random" (keys added or removed show as "-").
        public static string Diff(Dictionary<string, string> before, Dictionary<string, string> after)
        {
            var parts = new List<string>();
            foreach (var kv in after)
            {
                string old;
                if (!before.TryGetValue(kv.Key, out old)) old = "-";
                if (old != kv.Value) parts.Add(kv.Key + " " + Show(old) + "→" + Show(kv.Value));
            }
            foreach (var kv in before) if (!after.ContainsKey(kv.Key)) parts.Add(kv.Key + " " + Show(kv.Value) + "→-");
            return string.Join(", ", parts.ToArray());
        }

        static string Show(string v) { return v == "" ? "\"\"" : v; }

        public void SaveSettings()
        {
            try { File.WriteAllLines(SettingsPath, Lines().ToArray()); }
            catch (Exception ex) { Program.Log("settings save error: " + ex.Message); }
        }

        public static Options Parse(string[] a)
        {
            var o = new Options();
            for (int i = 0; i < a.Length; i++)
            {
                string k = a[i].ToLowerInvariant();
                string v = i + 1 < a.Length ? a[i + 1] : null;
                if (k == "--idle") { o.IdleSeconds = int.Parse(v); i++; }
                else if (k == "--mode") { o.Mode = v.ToLowerInvariant(); i++; }
                else if (k == "--watch") { o.WatchFile = v; i++; }
                else if (k == "--fps") { o.Fps = o.GpuFps = int.Parse(v); i++; }
                else if (k == "--screens") { o.Screens = ScreenModes.Name(ScreenModes.Parse(v)); i++; }
                else if (k == "--gdi") o.ForceGdi = true;
                else if (k == "--capturable") GpuVeil.Capturable = true;
                else if (k == "--render-test") { o.RenderTestDir = v; i++; }
                else if (k == "--frames") { o.RenderTestFrames = int.Parse(v); i++; }
                else if (k == "--preview") o.Preview = true;
                else if (k == "--ignore-display-requests") o.KeepOnFor = "never";
                else if (k == "--count-injected-input") o.IgnoreInjected = false;
                else if (k == "--off-monitor") { o.SetOffMonitors(v); i++; }
                else if (k == "--off-mode") { o.OffMode = v != null && v.ToLowerInvariant() == "detach" ? "detach" : "standby"; i++; }
                else if (k == "--off-after") { o.OffAfterSeconds = int.Parse(v); i++; }
                else if (k == "--stats") AppLog.PerfSeconds = 5;
                else if (k == "--perf-every") { AppLog.PerfSeconds = Math.Max(1, int.Parse(v)); i++; }
                else if (k == "--log-console") AppLog.ToConsole = true;
                else if (k == "--debug") { DebugFlag = true; o.ApplyLogLevel(); }
                else if (k == "--crash-test") { o.CrashTest = v.ToLowerInvariant(); GpuVeil.CrashTest = o.CrashTest == "render"; i++; }
                else if (k == "--audio-test") o.AudioTest = true;
                else if (k == "--power-test") o.PowerTest = true;
                else if (k == "--audio-device") { AudioConfig.Override = AudioConfig.Normalize(v); i++; }
                else if (k == "--fake-audio") AudioInput.Synthetic = true;
                else if (k == "--exit") o.Exit = true;
                else if (k == "--settings") o.OpenSettings = true;
                else if (k == "--after-update") o.AfterUpdate = true;
            }
            return o;
        }
    }

    static class Program
    {

        // A copy built from source (build\IdleVeil.exe) runs under its own names, so it can be tested
        // next to the installed copy.
        public static readonly string InstanceName = Updater.IsDevBuild() ? "IdleVeilDev" : "IdleVeil";
        public static string ExitEventName { get { return "Local\\" + InstanceName + "Exit"; } }
        // --exit --preview closes a running preview the same way (so its perf summary gets written).
        public static string PreviewExitEventName { get { return "Local\\" + InstanceName + "PreviewExit"; } }
        public static string SettingsEventName { get { return "Local\\" + InstanceName + "Settings"; } }
        // Signals other programs (e.g. a Stream Deck key) can set: show the veil now, pause or resume.
        public static string ShowEventName { get { return "Local\\" + InstanceName + "Show"; } }
        public static string PauseEventName { get { return "Local\\" + InstanceName + "Pause"; } }
        // Set while paused, so those programs can show the state.
        public static string PausedStateName { get { return "Local\\" + InstanceName + "Paused"; } }

        public static void Log(string msg)
        {
            AppLog.Legacy(msg);   // see Logging.cs; new code calls AppLog.Info/Warn with a category
        }

        // Puts screens turned off by a veil back: detached monitors return where they were, and
        // screens left in DDC standby get their normal power-on (used on exit).
        public static void ReattachNow()
        {
            MonitorPower.Wake();
            if (!DisplayDetach.IsDetached) return;
            DisplayDetach.Reattach();
            Thread.Sleep(1500);
            DisplayDetach.RestoreWindows();
        }

        // Per-monitor DPI awareness, so screen sizes are always real pixels even if display
        // scaling changes after start-up (e.g. a different screen while the TV is off).
        static void SetDpiAware()
        {
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }   // PER_MONITOR_AWARE_V2, Windows 10 1703+
            catch (EntryPointNotFoundException) { Native.SetProcessDPIAware(); }
        }

        [STAThread]
        static void Main(string[] args)
        {
            // A killed instance (or one that crashed while showing) leaves every system cursor
            // blank: put the user's cursors back before anything else.
            CursorHider.Restore();
            if (Thread.CurrentThread.Name == null) Thread.CurrentThread.Name = "main";
            AppDomain.CurrentDomain.ProcessExit += delegate { AppLog.Flush(1000); };
            var opt = Options.Parse(args);
            if (AppLog.ToConsole) AppLog.OpenConsole();
            if (opt.AudioTest)
            {
                opt.LoadSettings();
                AudioFeed.AudioTest(5);
                return;
            }
            if (opt.PowerTest)
            {
                opt.LoadSettings();
                MonitorPower.Test();
                return;
            }
            if (opt.RenderTestDir != null)
            {
                SetDpiAware();
                Environment.ExitCode = RenderTest.Run(opt.RenderTestDir, opt.Mode == "random" ? null : opt.Mode,
                                                      Array.IndexOf(args, "--screens") >= 0 ? opt.Screens : null, opt.RenderTestFrames);
                return;
            }
            if (opt.Exit)
            {
                // Ask a running instance to quit cleanly (used by the installer and uninstaller).
                EventWaitHandle ev;
                if (EventWaitHandle.TryOpenExisting(opt.Preview ? PreviewExitEventName : ExitEventName, out ev)) { ev.Set(); ev.Dispose(); }
                return;
            }
            bool created;
            var mutex = new Mutex(true, opt.Preview ? "Local\\IdleVeilPreview" : "Local\\" + InstanceName, out created);
            if (!created && opt.OpenSettings)
            {
                // Already running: ask that copy to show (or focus) its settings window.
                EventWaitHandle ev;
                if (EventWaitHandle.TryOpenExisting(SettingsEventName, out ev)) { ev.Set(); ev.Dispose(); }
                return;
            }
            if (!created && opt.AfterUpdate)
            {
                // The previous version is still shutting down (putting a monitor back, restoring windows).
                try { created = mutex.WaitOne(20000); }
                catch (AbandonedMutexException) { created = true; }
            }
            if (!created) return;
            SetDpiAware();
            HookCrashes();
            if (!opt.Preview) { opt.LoadSettings(); DisplayDetach.RecoverAfterCrash(); MonitorPower.RecoverAfterCrash(); Updater.Cleanup(); }
            AppLog.Info("app", "started v" + AppInfo.Version + (opt.Preview ? " (preview)" : "") + ": idle=" + opt.IdleSeconds + "s mode=" + opt.Mode + " screens=" + opt.Screens
                + (opt.ForceGdi ? " gdi" : "") + " watch=" + (opt.WatchFile ?? "-") + " displayRequiredNow=" + Native.DisplayRequired()
                + " log=" + AppLog.Min.ToString().ToLowerInvariant() + " perf every " + AppLog.PerfSeconds + " s");
            try { foreach (string l in SystemInfo.Lines()) AppLog.Info("system", l); }
            catch (Exception ex) { AppLog.Warn("system", "system info failed: " + ex.Message); }
            try { Application.Run(new Controller(opt)); }
            catch (Exception ex) { AppLog.Crash("main loop (fatal)", ex); }
            finally { CursorHider.Restore(); ReattachNow(); }
            AppLog.Info("app", "exit after " + AppLog.Uptime());
            AppLog.Flush(2000);
            GC.KeepAlive(mutex);
        }

        // Unhandled exceptions get a crash report. On the UI thread the app keeps running (WinForms'
        // own error dialog would sit on top of a veil with the cursor hidden); elsewhere .NET ends the
        // process, so the cursor and a detached monitor are put back first.
        static void HookCrashes()
        {
            try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); }
            catch (InvalidOperationException) { }
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                AppLog.Crash("UI thread (recovered)", e.Exception);
                CursorHider.Restore();
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                AppLog.Crash(e.IsTerminating ? "unhandled (fatal)" : "unhandled", e.ExceptionObject as Exception);
                CursorHider.Restore();
                if (e.IsTerminating) try { ReattachNow(); } catch { }
            };
        }
    }

    class Controller : ApplicationContext, ISettingsHost
    {
        readonly Options opt;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        readonly Random rng = new Random();
        IVeil form;
        uint inputAtShow;
        int shownAt, graceMs;
        long watchLen;
        int lastActivity = Environment.TickCount;
        NotifyIcon tray;
        bool paused;
        DateTime pausedUntil = DateTime.MaxValue;
        EventWaitHandle exitEvent;
        PhysicalInput input;
        int detachRetryAt;
        bool loggedAgentWait;
        string loggedHoldOn;      // the app that was keeping the display on, so it's logged once
        int lastDebugLog;
        const int AgentQuietMs = 60000;   // don't pull a monitor away while something is still clicking on it

        public Controller(Options o)
        {
            opt = o;
            settingsBefore = opt.Snapshot();
            AppLog.Context = Describe;
            try { input = new PhysicalInput(); }
            catch (Exception ex) { Program.Log("raw input unavailable: " + ex.Message); }
            watchLen = WatchLength();
            tick.Interval = 150;
            tick.Tick += OnTick;
            tick.Start();
            Application.ApplicationExit += delegate { CursorHider.Restore(); Program.ReattachNow(); if (tray != null) tray.Visible = false; };
            if (opt.Preview)
            {
                ShowSaver(700, null);
                var ui = SynchronizationContext.Current as WindowsFormsSynchronizationContext ?? new WindowsFormsSynchronizationContext();
                exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.PreviewExitEventName);
                ThreadPool.RegisterWaitForSingleObject(exitEvent, delegate { ui.Post(delegate { AppLog.Info("veil", "preview closed by --exit"); if (form != null) HideSaver(); ExitThread(); }, null); }, null, -1, true);
            }
            if (opt.CrashTest == "ui" || opt.CrashTest == "thread")
            {
                var boom = new System.Windows.Forms.Timer { Interval = 2000 };
                boom.Tick += delegate
                {
                    boom.Stop(); boom.Dispose();
                    if (opt.CrashTest == "ui") throw new InvalidOperationException("crash test (--crash-test ui)");
                    new Thread(delegate() { throw new InvalidOperationException("crash test (--crash-test thread)"); }) { Name = "crash test" }.Start();
                };
                boom.Start();
            }
            else
            {
                CreateTray(); ListenForExit(); StartUpdateChecks();
                if (opt.OpenSettings)
                {
                    var once = new System.Windows.Forms.Timer { Interval = 1 };
                    once.Tick += delegate { once.Stop(); once.Dispose(); ShowSettings(); };
                    once.Start();
                }
            }
        }

        EventWaitHandle settingsEvent, showEvent, pauseEvent, pausedState;

        void ListenForExit()
        {
            var ui = SynchronizationContext.Current;
            exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ExitEventName);
            ThreadPool.RegisterWaitForSingleObject(exitEvent, delegate { ui.Post(delegate { Quit(); }, null); }, null, -1, true);
            settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.SettingsEventName);
            ThreadPool.RegisterWaitForSingleObject(settingsEvent, delegate { ui.Post(delegate { ShowSettings(); }, null); }, null, -1, false);
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            ThreadPool.RegisterWaitForSingleObject(showEvent, delegate { ui.Post(delegate { AppLog.Info("app", "show now (signal)"); ShowNow(); }, null); }, null, -1, false);
            pauseEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.PauseEventName);
            ThreadPool.RegisterWaitForSingleObject(pauseEvent, delegate { ui.Post(delegate { if (paused) Resume(); else Pause(DateTime.MaxValue); }, null); }, null, -1, false);
            pausedState = new EventWaitHandle(false, EventResetMode.ManualReset, Program.PausedStateName);
        }

        // ---- settings window (ISettingsHost) ----

        SettingsWindow settings;

        public void ShowSettings()
        {
            try
            {
                if (settings == null || settings.IsDisposed)
                {
                    settings = new SettingsWindow(this, AppIcon);
                    settings.FormClosed += delegate { settings = null; AppLog.Info("settings", "settings window closed"); };
                    settings.Show();
                    AppLog.Info("settings", "settings window opened");
                }
                else
                {
                    if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
                    settings.Show();
                }
                settings.Activate();
                SetForegroundWindow(settings.Handle);
            }
            catch (Exception ex) { Program.Log("settings window failed: " + ex); }
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        public Options Options { get { return opt; } }
        public event EventHandler StateChanged;
        public bool VeilShowing { get { return form != null; } }
        public bool Paused { get { return paused; } }
        public string PauseText { get { return !paused ? null : pausedUntil == DateTime.MaxValue ? "Paused until resumed" : "Paused until " + pausedUntil.ToString("t"); } }
        public void Resume() { paused = false; MarkPaused(); AppLog.Info("app", "resumed"); UpdateTooltip(); RaiseState(); }
        public void CheckForUpdates() { CheckForUpdates(true); }
        public string UpdateStatus { get { return updateStatus; } }
        public string RendererStatus { get { return rendererStatus; } }
        public string LastFocusedApp { get { return lastFocusedApp; } }

        string updateStatus, rendererStatus;
        bool previewing;   // the veil was opened from the settings window: never turn a monitor off

        // Show the real veil now with the current settings (or another mode); any input hides it.
        public void Preview(string mode)
        {
            if (form != null) return;
            previewing = true;
            AppLog.Info("veil", "preview from settings: " + (mode ?? opt.Mode));
            ShowSaver(1500, mode);
            RaiseState();
        }

        void RaiseState()
        {
            EventHandler h = StateChanged;
            if (h != null) try { h(this, EventArgs.Empty); } catch (Exception ex) { Program.Log("settings refresh failed: " + ex); }
        }

        void SetUpdateStatus(string s) { updateStatus = s; RaiseState(); }

        // ---- updates ----

        readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer();
        UpdateInfo pendingUpdate;
        bool updating;

        void StartUpdateChecks()
        {
            if (opt.AfterUpdate) Notify("IdleVeil updated", "You're now on version " + AppInfo.Version + ".");
            // Shortly after start, then every 12 hours.
            updateTimer.Interval = 20000;
            // The old exe may still have been locked at start-up (the previous copy was still exiting), so retry here.
            updateTimer.Tick += delegate { Updater.Cleanup(); updateTimer.Interval = 12 * 3600 * 1000; CheckForUpdates(false); };
            updateTimer.Start();
        }

        void CheckForUpdates(bool manual)
        {
            if (updating) return;
            if (manual) SetUpdateStatus("Checking for updates...");
            Updater.CheckAsync(delegate (UpdateInfo u, Exception err)
            {
                string when = " (checked " + DateTime.Now.ToString("t") + ")";
                if (err != null)
                {
                    Program.Log("update check failed: " + err.Message);
                    SetUpdateStatus("Couldn't check for updates: " + err.Message + when);
                    if (manual) Notify("Couldn't check for updates", err.Message);
                    return;
                }
                if (u == null)
                {
                    Program.Log("update check: up to date");
                    SetUpdateStatus("You're up to date" + when + ".");
                    if (manual) Notify("IdleVeil is up to date", "You're on version " + AppInfo.Version + ".");
                    return;
                }
                Program.Log("update check: " + u.Version + " available");
                if (Updater.IsDevBuild())
                {
                    SetUpdateStatus("Version " + u.Version + " is available. This copy was built from source, so it won't replace itself.");
                    if (manual) Notify("IdleVeil " + u.Version + " is available", "This copy was built from source, so it won't replace itself.");
                    return;
                }
                if (manual || opt.AutoUpdate)
                {
                    pendingUpdate = u;   // installed from OnTick once the veil is down
                    SetUpdateStatus("Version " + u.Version + " will be installed as soon as the veil isn't showing.");
                }
                else
                {
                    SetUpdateStatus("Version " + u.Version + " is available. Click Check now to install it.");
                    Notify("IdleVeil " + u.Version + " is available", "Open Settings > General and click Check now to install it.");
                }
            });
        }

        // Only swap the exe while nothing is showing and every monitor is on.
        void MaybeInstallUpdate()
        {
            if (pendingUpdate == null || updating || form != null || DisplayDetach.IsDetached) return;
            var u = pendingUpdate;
            pendingUpdate = null;
            updating = true;
            Program.Log("installing update " + u.Version);
            Updater.ApplyAsync(u, delegate (Exception err)
            {
                updating = false;
                if (err == null) { Quit(); return; }
                Program.Log("update failed: " + err.Message);
                SetUpdateStatus("The update failed: " + err.Message);
                Notify("IdleVeil update failed", err.Message);
            });
        }

        void Notify(string title, string text)
        {
            if (tray == null) return;
            tray.BalloonTipTitle = title;
            tray.BalloonTipText = text;
            tray.ShowBalloonTip(5000);
        }

        void Quit()
        {
            AppLog.Info("app", "quitting");
            if (settings != null && !settings.IsDisposed) settings.Close();
            if (form != null) HideSaver();
            Program.ReattachNow();
            if (tray != null) tray.Visible = false;
            ExitThread();
        }

        // ---- tray menu ----

        void CreateTray()
        {
            tray = new NotifyIcon();
            tray.Icon = AppIcon;
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Renderer = new DarkMenu.Renderer(null);
            DarkMenu.Style(tray.ContextMenuStrip);
            tray.ContextMenuStrip.Opening += delegate { BuildMenu(); };
            tray.DoubleClick += delegate { AppLog.Info("tray", "double-click: settings"); ShowSettings(); };
            BuildMenu();
            UpdateTooltip();
            tray.Visible = true;
        }

        // Everything else lives in the settings window.
        void BuildMenu()
        {
            var items = tray.ContextMenuStrip.Items;
            items.Clear();
            items.Add(new ToolStripMenuItem("Show now", null, delegate { AppLog.Info("tray", "show now"); ShowNow(); }));

            var pause = new ToolStripMenuItem(paused ? PauseText : "Pause");
            if (paused) pause.DropDownItems.Add(new ToolStripMenuItem("Resume", null, delegate { Resume(); }));
            else
            {
                pause.DropDownItems.Add(new ToolStripMenuItem("For 30 minutes", null, delegate { Pause(DateTime.Now.AddMinutes(30)); }));
                pause.DropDownItems.Add(new ToolStripMenuItem("For 1 hour", null, delegate { Pause(DateTime.Now.AddHours(1)); }));
                pause.DropDownItems.Add(new ToolStripMenuItem("For 2 hours", null, delegate { Pause(DateTime.Now.AddHours(2)); }));
                pause.DropDownItems.Add(new ToolStripMenuItem("Until resumed", null, delegate { Pause(DateTime.MaxValue); }));
            }
            pause.DropDown.Renderer = tray.ContextMenuStrip.Renderer;
            DarkMenu.Style(pause.DropDown);
            items.Add(pause);

            var open = new ToolStripMenuItem("Settings...", null, delegate { AppLog.Info("tray", "settings"); ShowSettings(); });
            open.Font = new Font(open.Font, FontStyle.Bold);   // the double-click action
            items.Add(open);
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripMenuItem("Exit", null, delegate { AppLog.Info("tray", "exit"); Quit(); }));
        }

        // The last real app that had focus (opening the tray menu moves focus to the taskbar).
        string lastFocusedApp;
        static readonly string OwnExe = System.Diagnostics.Process.GetCurrentProcess().ProcessName.ToLowerInvariant() + ".exe";

        public void Changed()
        {
            opt.SaveSettings();
            UpdateTooltip();
            RaiseState();
            opt.ApplyLogLevel();
            MonitorPower.UseGsudo = opt.OffGsudo;
            Dictionary<string, string> now = opt.Snapshot();
            string diff = Options.Diff(settingsBefore, now);
            settingsBefore = now;
            if (diff != "") AppLog.Info("settings", "changed: " + diff);
        }

        Dictionary<string, string> settingsBefore;

        // For crash reports: what is showing, on which layout.
        string Describe()
        {
            IVeil f = form;
            return "veil=" + (f == null ? "hidden" : "showing " + shownMode + " (" + (f is GpuVeil ? "gpu" : "gdi") + ")" + (previewing ? " preview" : ""))
                   + " setting mode=" + opt.Mode + " screens=" + opt.Screens + (paused ? " paused" : "") + " layout=" + SystemInformation.VirtualScreen
                   + " monitors=" + Screen.AllScreens.Length
                   + (DisplayDetach.IsDetached ? " (" + DisplayDetach.DetachedName + " detached)" : "")
                   + (MonitorPower.IsOff ? " (" + MonitorPower.OffName + " in standby)" : "");
        }

        public void Pause(DateTime until)
        {
            paused = true;
            pausedUntil = until;
            MarkPaused();
            AppLog.Info("app", "paused " + (until == DateTime.MaxValue ? "until resumed" : "until " + until.ToString("HH:mm")));
            UpdateTooltip();
            RaiseState();
        }

        void MarkPaused()
        {
            if (pausedState == null) return;
            if (paused) pausedState.Set(); else pausedState.Reset();
        }

        void ShowNow()
        {
            if (form == null) ShowSaver(1500, null);   // a little longer grace so the click that chose it doesn't close it
        }

        void UpdateTooltip()
        {
            if (tray == null) return;
            string mode = opt.Mode == "random" ? "Random" : SceneCatalog.Label(opt.Mode);
            tray.Text = paused ? "IdleVeil (paused)" : "IdleVeil: " + mode + " after " + (opt.IdleSeconds / 60) + " min";
        }

        static Icon appIcon;
        public static Icon AppIcon { get { return appIcon ?? (appIcon = MakeIcon()); } }

        static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var bg = new SolidBrush(Color.FromArgb(10, 20, 12))) g.FillRectangle(bg, 1, 1, 30, 30);
                    int[] xs = { 5, 12, 19, 26 }, tops = { 4, 12, 2, 9 }, lens = { 22, 16, 26, 18 };
                    for (int i = 0; i < 4; i++)
                        for (int y = 0; y < lens[i]; y += 4)
                        {
                            int b = 80 + 175 * y / lens[i];
                            using (var br = new SolidBrush(y + 4 >= lens[i] ? Color.FromArgb(220, 255, 220) : Color.FromArgb(0, b, b / 4)))
                                g.FillRectangle(br, xs[i] - 2, tops[i] + y, 4, 3);
                        }
                }
                IntPtr h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }

        // ---- idle logic ----

        long WatchLength()
        {
            try { return opt.WatchFile == null ? -1 : new FileInfo(opt.WatchFile).Length; }
            catch { return -1; }
        }

        // Tick of the last input that counts as someone being here.
        uint InputTick()
        {
            uint t = opt.IgnoreInjected && input != null && input.Ok ? input.LastPhysicalTick : Native.LastInputTick();
            uint pad = Controllers.LastActiveTick;
            // Ticks wrap around every 49 days, so compare by difference rather than value.
            return pad != 0 && (int)(pad - t) > 0 ? pad : t;
        }

        // True while the veil must stay off because something in front is using the screen: a
        // fullscreen app (a game in borderless mode, a video player) always counts when the mode is
        // Fullscreen apps or Always, even if the app never asked Windows to keep the display on.
        // With Always, a windowed app that asks for it counts too; Never ignores both.
        bool KeepDisplayOn()
        {
            if (opt.Preview || opt.KeepOnFor == "never") return false;
            bool fullscreen = Native.ForegroundIsFullscreen();
            if (fullscreen) return true;
            return opt.KeepOnFor == "always" && Native.DisplayRequired();
        }

        void MaybeTurnOff(int now)
        {
            if (opt.Preview || previewing || opt.OffMonitors.Count == 0) return;
            bool standby = opt.OffMode == "standby";
            if (standby ? MonitorPower.IsOff : DisplayDetach.IsDetached) return;
            if (now - shownAt < opt.OffAfterSeconds * 1000 || now - detachRetryAt < 0) return;
            if (input != null && input.Ok && (uint)now - input.LastInjectedTick < AgentQuietMs)
            {
                if (!loggedAgentWait) { Program.Log("turn-off waiting: an app is still sending input"); loggedAgentWait = true; }
                return;
            }
            loggedAgentWait = false;

            // A normal standby can't beat an app that has asked Windows to keep the display on: it
            // would just come straight back. Say who it is (when we're allowed to ask) and wait.
            if (standby && opt.OffWaitForApps)
            {
                MonitorPower.PowerRequests reqs = MonitorPower.Requests();
                bool held = Native.DisplayRequired() || (reqs.Known && reqs.Display.Count > 0);
                if (held)
                {
                    string who = reqs.Display.Count > 0
                        ? string.Join(", ", reqs.Display.ToArray())
                        : (reqs.Known ? "an app" : "an app (powercfg /requests needs admin to name it)");
                    if (loggedHoldOn != who)
                    {
                        Program.Log("turn-off waiting: " + who + " is keeping the display on");
                        loggedHoldOn = who;
                    }
                    detachRetryAt = now + 60000;
                    return;
                }
            }
            loggedHoldOn = null;

            bool ok = standby ? MonitorPower.Standby(opt.OffMonitors) : DisplayDetach.Detach(opt.OffMonitors);
            if (!ok) detachRetryAt = now + 60000;
        }

        void OnTick(object sender, EventArgs e)
        {
            try
            {
                int now = Environment.TickCount;
                Controllers.Poll();
                if (input != null && input.Ok) input.CatchUnseen(Native.LastInputTick());
                uint lastInput = InputTick();
                string fgApp = Native.ForegroundApp();
                if (fgApp != null && form == null && fgApp != OwnExe) lastFocusedApp = fgApp;
                bool appKeepsOn = fgApp != null && opt.NoVeilApps.Contains(fgApp);
                MaybeInstallUpdate();
                long len = WatchLength();
                bool logGrew = len != watchLen;
                watchLen = len;
                bool keepOn = KeepDisplayOn();

                if (form != null)
                {
                    // The screen layout changed while showing (e.g. the TV was switched off and back on):
                    // rebuild the overlay at the new size so it covers everything again.
                    if (SystemInformation.VirtualScreen != form.Area || form.Broken) RebuildSaver();
                    // Ignore input in the first moment (e.g. the Enter key that launched a preview).
                    if (now - shownAt < graceMs) { inputAtShow = lastInput; return; }
                    // An exempt app that comes to the front while the veil is up (a game that takes focus
                    // on its own) ends it too, so the monitor is never turned off underneath that app.
                    if (lastInput != inputAtShow || logGrew || keepOn || appKeepsOn)
                    {
                        string why = lastInput != inputAtShow
                            ? "input" + (input != null && input.Ok ? " (" + input.LastSource + ")" : "")
                            : logGrew ? "watched file grew"
                            : appKeepsOn ? "exempt app in front (" + fgApp + ")"
                            : Native.ForegroundIsFullscreen() ? "fullscreen app in front" : "app keeps display on";
                        AppLog.Info("veil", "veil hidden after " + (now - shownAt) / 1000 + " s: " + why);
                        HideSaver();
                        lastActivity = now;
                        idleStats.Reset();
                        lastIdlePerf = now;
                        if (opt.Preview) ExitThread();
                        RaiseState();
                        return;
                    }
                    MaybeTurnOff(now);
                    return;
                }

                if (now - lastIdlePerf >= IdlePerfMs)
                {
                    lastIdlePerf = now;
                    AppLog.Perf("idle " + idleStats.Sample() + (paused ? " paused" : ""));
                }
                if (logGrew || keepOn || appKeepsOn) lastActivity = now;
                if (paused && DateTime.Now >= pausedUntil) { paused = false; MarkPaused(); UpdateTooltip(); RaiseState(); }
                if (paused) return;
                int sinceInput = (int)((uint)now - lastInput);
                int idle = Math.Min(sinceInput, now - lastActivity);
                if (AppLog.DebugOn && now - lastDebugLog > 10000)
                {
                    lastDebugLog = now;
                    AppLog.Debug("idle", "sinceInput=" + sinceInput + " sinceActivity=" + (now - lastActivity)
                        + " sinceInjected=" + (input != null && input.Ok ? ((uint)now - input.LastInjectedTick).ToString() : "-")
                        + " displayRequired=" + Native.DisplayRequired() + " fullscreenFg=" + Native.ForegroundIsFullscreen()
                        + " fgApp=" + (fgApp ?? "-") + " lastPhysical=" + (input != null ? input.LastSource : "-")
                        + " lastController=" + (Controllers.LastSource ?? "-"));
                }
                if (idle >= opt.IdleSeconds * 1000) { AppLog.Info("veil", "idle for " + idle / 1000 + " s, showing the veil"); ShowSaver(700, null); RaiseState(); }
            }
            catch (Exception ex) { AppLog.Error("app", "tick error: " + ex); }
        }

        const int IdlePerfMs = 5 * 60 * 1000;
        int lastIdlePerf = Environment.TickCount;
        readonly ProcessStats idleStats = new ProcessStats();

        // mode: null = the configured one (Random picks from the pool).
        void ShowSaver(int grace, string mode)
        {
            mode = mode ?? opt.Mode;
            shownMode = mode == "random" ? SceneCatalog.Pick(rng, opt.RandomPool) : mode;
            form = CreateVeil(shownMode);
            AppLog.Info("veil", "veil shown: " + shownMode + (mode == "random" ? " (picked by random)" : "") + " screens=" + opt.Screens
                        + " renderer=" + (form is GpuVeil ? "gpu" : "gdi") + " layout=" + SystemInformation.VirtualScreen);
            form.ShowSaver();
            if (opt.HideCursor) CursorHider.Hide();
            graceMs = grace;
            shownAt = Environment.TickCount;
            inputAtShow = InputTick();
        }

        string shownMode;

        void RebuildSaver()
        {
            AppLog.Warn(form.Broken ? "gpu" : "display", (form.Broken ? "GPU overlay broke" : "screen changed to " + SystemInformation.VirtualScreen) + ", rebuilding overlay");
            form.Dispose();
            form = CreateVeil(shownMode);
            form.ShowSaver();
            AppLog.Info(form is GpuVeil ? "gpu" : "veil", "overlay rebuilt (" + (form is GpuVeil ? "gpu" : "gdi") + ")");
        }

        // The GPU overlay when every screen's scene has a GPU version, else the GDI one.
        IVeil CreateVeil(string mode)
        {
            if (opt.ForceGdi) rendererStatus = "Off: using the GDI renderer.";
            else
            {
                try
                {
                    GpuScreen[] screens = GpuScreen.Current();
                    ScreenMode sm = ScreenModes.Parse(opt.Screens);
                    string[] ids;
                    GroupPlan[] plan = null;
                    if (sm == ScreenMode.Groups)
                    {
                        GpuScreen[] grouped = screens;
                        ScreenGroups.Resolve(opt, ref grouped, mode, rng, out ids, out plan);
                        if (grouped.Length > 0) screens = grouped;
                        else { sm = ScreenMode.Each; plan = null; ids = null; }   // every screen is left out with leftout=none: show normally rather than nothing
                    }
                    else ids = null;
                    if (ids == null)
                    {
                        ids = new string[screens.Length];
                        for (int i = 0; i < screens.Length; i++) ids[i] = sm == ScreenMode.PerScreen ? SceneFor(screens[i], mode) : mode;
                    }
                    string missing = Array.Find(ids, id => !GpuScenes.Has(id));
                    if (missing != null)
                    {
                        Program.Log("no GPU version of " + missing + " yet, using GDI");
                        rendererStatus = Savers.Label(missing) + " has no GPU version, so it was drawn with GDI (" + DateTime.Now.ToString("t") + ").";
                    }
                    else
                    {
                        IVeil v = GpuVeil.TryCreate(screens, sm, ids, opt.GpuFps, plan);
                        if (v != null)
                        {
                            rendererStatus = "Working: last shown on " + GpuVeil.LastAdapter + " at " + DateTime.Now.ToString("t") + ".";
                            return v;
                        }
                        rendererStatus = "Fell back to GDI at " + DateTime.Now.ToString("t") + ": " + (GpuVeil.LastError ?? "unknown error")
                                         + ". It tries the GPU again after 10 minutes.";
                    }
                }
                catch (Exception ex)
                {
                    Program.Log("GPU overlay failed, using GDI: " + ex);
                    rendererStatus = "Fell back to GDI at " + DateTime.Now.ToString("t") + ": " + ex.Message;
                }
            }
            return new SaverForm(mode, opt.Fps);
        }

        // perscreen: the scene chosen for this monitor, else the animation if it has a GPU version, else a random GPU scene.
        string SceneFor(GpuScreen s, string mode)
        {
            string id;
            if (opt.SceneFor.TryGetValue(s.Key, out id) && GpuScenes.Has(id)) return id;
            if (GpuScenes.Has(mode)) return mode;
            return MusicConfig.RandomGpu(rng);   // not "blank", and no music scene while it is quiet
        }

        void HideSaver()
        {
            CursorHider.Restore();
            form.Dispose();
            form = null;
            previewing = false;
            detachRetryAt = 0;
            loggedHoldOn = null;
            MonitorPower.Wake();
            if (DisplayDetach.IsDetached)
            {
                DisplayDetach.Reattach();
                // Give Windows a moment to bring the monitor back before moving windows onto it.
                var later = new System.Windows.Forms.Timer { Interval = 1500 };
                later.Tick += delegate { later.Stop(); later.Dispose(); DisplayDetach.RestoreWindows(); };
                later.Start();
            }
        }
    }

    interface IAnimation : IDisposable
    {
        void Step();
        void Draw(IntPtr hdc);
    }

    class SaverForm : Form, IVeil
    {
        public bool Broken { get { return false; } }

        readonly IAnimation anim;
        readonly System.Windows.Forms.Timer frame = new System.Windows.Forms.Timer();
        // Our own GDI back buffer: WinForms' double buffer converts the whole frame between GDI+ and GDI, which is slow at 1440p.
        readonly IntPtr bufDC, bufBmp, oldBufBmp;
        readonly int w, h;
        readonly Rectangle area;
        public Rectangle Area { get { return area; } }   // the screen area this overlay was built for

        public SaverForm(string mode, int fps)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            area = SystemInformation.VirtualScreen;
            Bounds = area;
            BackColor = Color.Black;
            Text = "IdleVeil";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            w = Bounds.Width; h = Bounds.Height;

            IntPtr screen = Native.GetDC(IntPtr.Zero);
            bufDC = Native.CreateCompatibleDC(screen);
            bufBmp = Native.CreateCompatibleBitmap(screen, w, h);
            Native.ReleaseDC(IntPtr.Zero, screen);
            oldBufBmp = Native.SelectObject(bufDC, bufBmp);
            Native.PatBlt(bufDC, 0, 0, w, h, Native.BLACKNESS);

            // Every scene is built for each monitor separately (see PerMonitor), so it is centered
            // and sized for that screen instead of stretched across the bezels.
            if (mode == "blank") anim = new Blank(Bounds.Size);
            else anim = new PerMonitor(area, delegate(Size s) { return Savers.Create(mode, s) ?? (IAnimation)new Mystify(s); });
            // Blank never changes: redraw rarely, just to stay on top.
            frame.Interval = mode == "blank" ? 500 : Math.Max(10, 1000 / Math.Max(1, fps));
            frame.Tick += delegate { RenderFrame(); };
            stats = new FrameStats(Math.Max(1, 1000 / frame.Interval), "gdi " + area.Width + "x" + area.Height + " " + mode);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // TOOLWINDOW | NOACTIVATE | TOPMOST | TRANSPARENT (click-through) | LAYERED
                cp.ExStyle |= 0x80 | 0x08000000 | 0x8 | 0x20 | 0x80000;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetLayeredWindowAttributes(Handle, 0, 255, 2);
            // WDA_EXCLUDEFROMCAPTURE: invisible to screenshots, visible on the TV.
            if (!Native.SetWindowDisplayAffinity(Handle, 0x11))
                Program.Log("SetWindowDisplayAffinity failed: " + Marshal.GetLastWin32Error());
        }

        public void ShowSaver()
        {
            Show();
            // Tell the shell we're a fullscreen window so the taskbar steps aside.
            try
            {
                var tb = (ITaskbarList2)new TaskbarList();
                tb.HrInit();
                tb.MarkFullscreenWindow(Handle, true);
                Marshal.ReleaseComObject(tb);
            }
            catch (Exception ex) { Program.Log("MarkFullscreenWindow failed: " + ex.Message); }
            RaiseToTop();
            frame.Start();
        }

        // The taskbar is topmost too and can push itself above us, so this is re-applied while showing.
        void RaiseToTop()
        {
            // HWND_TOPMOST, NOSIZE | NOMOVE | NOACTIVATE | SHOWWINDOW
            Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
        }

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
        class TaskbarList { }

        [ComImport, Guid("602D4995-B13A-429b-A66E-1935E44F4317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList2
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
            void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        readonly FrameStats stats;
        long lastFrame = System.Diagnostics.Stopwatch.GetTimestamp();
        int frames;

        void RenderFrame()
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            double f = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            anim.Step();
            anim.Draw(bufDC);
            Present();
            long end = System.Diagnostics.Stopwatch.GetTimestamp();
            stats.Frame((start - lastFrame) / f, (end - start) / f, end);
            lastFrame = start;
            frames++;
            if (frames % 10 == 0) RaiseToTop();
            if (stats.Due(end)) AppLog.Perf(stats.Report(end));
        }

        void Present()
        {
            IntPtr wdc = Native.GetDC(Handle);
            Native.BitBlt(wdc, 0, 0, w, h, bufDC, 0, 0, Native.SRCCOPY);
            Native.ReleaseDC(Handle, wdc);
        }

        protected override void OnPaint(PaintEventArgs e) { Present(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { AppLog.Perf(stats.Summary(System.Diagnostics.Stopwatch.GetTimestamp())); } catch { }
                frame.Stop(); frame.Dispose(); anim.Dispose();
                Native.SelectObject(bufDC, oldBufBmp);
                Native.DeleteObject(bufBmp);
                Native.DeleteDC(bufDC);
            }
            base.Dispose(disposing);
        }
    }

    // Pure black: on an OLED, black pixels are switched off.
    class Blank : IAnimation
    {
        readonly int w, h;
        public Blank(Size size) { w = size.Width; h = size.Height; }
        public void Step() { }
        public void Draw(IntPtr hdc) { Native.PatBlt(hdc, 0, 0, w, h, Native.BLACKNESS); }
        public void Dispose() { }
    }

    class MatrixRain : IAnimation
    {
        const int Levels = 12;
        readonly int w, h, cell, cols, rows, glyphCount;
        readonly Bitmap atlas;
        readonly IntPtr atlasDC, atlasBmp, oldBmp;
        readonly float[] head, speed;
        readonly int[] trail;
        readonly int[,] glyphs;
        readonly Random rng = new Random();

        public MatrixRain(Size size)
        {
            w = size.Width; h = size.Height;
            cell = Math.Max(14, h / 56);
            cols = w / cell + 1; rows = h / cell + 1;

            string chars = "0123456789:.=*+-<>|Z";
            for (char c = 'ｦ'; c <= 'ﾝ'; c++) chars += c;
            glyphCount = chars.Length;

            // Pre-render every glyph at every brightness, then just copy cells each frame.
            atlas = new Bitmap(glyphCount * cell, Levels * cell);
            using (var g = Graphics.FromImage(atlas))
            using (var font = new Font(PickFont(), cell * 0.75f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat())
            {
                fmt.Alignment = StringAlignment.Center;
                fmt.LineAlignment = StringAlignment.Center;
                g.Clear(Color.Black);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int lv = 0; lv < Levels; lv++)
                    using (var b = new SolidBrush(LevelColor(lv)))
                        for (int i = 0; i < glyphCount; i++)
                            g.DrawString(chars[i].ToString(), font, b, new RectangleF(i * cell, lv * cell, cell, cell), fmt);
            }
            atlasBmp = atlas.GetHbitmap(Color.Black);
            atlasDC = Native.CreateCompatibleDC(IntPtr.Zero);
            oldBmp = Native.SelectObject(atlasDC, atlasBmp);

            head = new float[cols]; speed = new float[cols]; trail = new int[cols];
            glyphs = new int[cols, rows];
            for (int c = 0; c < cols; c++)
            {
                Reset(c);
                head[c] = (float)(rng.NextDouble() * rows * 1.5 - rows * 0.5);
                for (int r = 0; r < rows; r++) glyphs[c, r] = rng.Next(glyphCount);
            }
        }

        static string PickFont()
        {
            using (var fonts = new InstalledFontCollection())
                foreach (var f in fonts.Families)
                    if (f.Name == "MS Gothic") return f.Name;
            return "Consolas";
        }

        static Color LevelColor(int lv)
        {
            if (lv == 0) return Color.FromArgb(210, 255, 210);
            float b = 1f - (lv - 1) * 0.85f / (Levels - 2);
            return Color.FromArgb(0, (int)(230 * b), (int)(65 * b));
        }

        void Reset(int c)
        {
            trail[c] = rng.Next(8, Math.Max(12, rows * 2 / 3));
            speed[c] = (float)(0.2 + rng.NextDouble() * 0.5);
            head[c] = -rng.Next(0, Math.Max(1, rows / 2));
        }

        public void Step()
        {
            for (int c = 0; c < cols; c++)
            {
                int before = (int)head[c];
                head[c] += speed[c];
                int now = (int)head[c];
                if (now != before && now >= 0 && now < rows) glyphs[c, now] = rng.Next(glyphCount);
                if (head[c] - trail[c] > rows) Reset(c);
            }
            for (int k = 0; k < cols / 3; k++) glyphs[rng.Next(cols), rng.Next(rows)] = rng.Next(glyphCount);
        }

        public void Draw(IntPtr hdc)
        {
            {
                Native.PatBlt(hdc, 0, 0, w, h, Native.BLACKNESS);
                for (int c = 0; c < cols; c++)
                {
                    int top = (int)head[c];
                    int len = trail[c];
                    for (int k = 0; k < len; k++)
                    {
                        int r = top - k;
                        if (r < 0) break;
                        if (r >= rows) continue;
                        int lv = k == 0 ? 0 : 1 + (k - 1) * (Levels - 2) / Math.Max(1, len - 1);
                        Native.BitBlt(hdc, c * cell, r * cell, cell, cell, atlasDC, glyphs[c, r] * cell, lv * cell, Native.SRCCOPY);
                    }
                }
            }
        }

        public void Dispose()
        {
            Native.SelectObject(atlasDC, oldBmp);
            Native.DeleteDC(atlasDC);
            Native.DeleteObject(atlasBmp);
            atlas.Dispose();
        }
    }

    class Mystify : IAnimation
    {
        const int Trail = 14;

        class Poly
        {
            public PointF[] P = new PointF[4];
            public PointF[] V = new PointF[4];
            public float Hue, HueSpeed;
            public List<PointF[]> History = new List<PointF[]>();
        }

        readonly Poly[] polys = new Poly[2];
        readonly int w, h;
        readonly float lineWidth;
        readonly Random rng = new Random();
        int frameNo;

        public Mystify(Size size)
        {
            w = size.Width; h = size.Height;
            lineWidth = Math.Max(1.5f, h / 600f);
            float sp = h / 260f;
            for (int i = 0; i < polys.Length; i++)
            {
                var q = new Poly();
                for (int j = 0; j < 4; j++)
                {
                    q.P[j] = new PointF((float)rng.NextDouble() * w, (float)rng.NextDouble() * h);
                    q.V[j] = new PointF(RandSpeed(sp), RandSpeed(sp));
                }
                q.Hue = (float)rng.NextDouble() * 360f;
                q.HueSpeed = 0.3f + (float)rng.NextDouble() * 0.4f;
                polys[i] = q;
            }
        }

        float RandSpeed(float sp)
        {
            float v = sp * (0.5f + (float)rng.NextDouble());
            return rng.Next(2) == 0 ? v : -v;
        }

        public void Step()
        {
            frameNo++;
            foreach (var q in polys)
            {
                for (int j = 0; j < 4; j++)
                {
                    float x = q.P[j].X + q.V[j].X, y = q.P[j].Y + q.V[j].Y;
                    if (x < 0 || x >= w) { q.V[j].X = -q.V[j].X; x = Math.Max(0, Math.Min(w - 1, x)); }
                    if (y < 0 || y >= h) { q.V[j].Y = -q.V[j].Y; y = Math.Max(0, Math.Min(h - 1, y)); }
                    q.P[j] = new PointF(x, y);
                }
                q.Hue = (q.Hue + q.HueSpeed) % 360f;
                if (frameNo % 3 == 0)
                {
                    q.History.Add((PointF[])q.P.Clone());
                    if (q.History.Count > Trail) q.History.RemoveAt(0);
                }
            }
        }

        // Plain GDI lines, like the original Mystify: far cheaper than GDI+ anti-aliasing at 1440p.
        public void Draw(IntPtr hdc)
        {
            {
                Native.PatBlt(hdc, 0, 0, w, h, Native.BLACKNESS);
                var pts = new Native.POINT[5];
                foreach (var q in polys)
                {
                    Color c = FromHue(q.Hue);
                    int n = q.History.Count;
                    for (int i = 0; i <= n; i++)
                    {
                        PointF[] poly = i < n ? q.History[i] : q.P;
                        Color pc = i < n ? Scale(c, (i + 1f) / (n + 1)) : c;
                        for (int j = 0; j < 5; j++) { pts[j].X = (int)poly[j % 4].X; pts[j].Y = (int)poly[j % 4].Y; }
                        IntPtr pen = Native.CreatePen(0, (int)Math.Round(lineWidth), (uint)(pc.R | (pc.G << 8) | (pc.B << 16)));
                        IntPtr old = Native.SelectObject(hdc, pen);
                        Native.Polyline(hdc, pts, 5);
                        Native.SelectObject(hdc, old);
                        Native.DeleteObject(pen);
                    }
                }
            }
        }

        static Color Scale(Color c, float f)
        {
            return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
        }

        static Color FromHue(float hue)
        {
            float x = 1 - Math.Abs((hue / 60f) % 2 - 1);
            float r, g, b;
            if (hue < 60) { r = 1; g = x; b = 0; }
            else if (hue < 120) { r = x; g = 1; b = 0; }
            else if (hue < 180) { r = 0; g = 1; b = x; }
            else if (hue < 240) { r = 0; g = x; b = 1; }
            else if (hue < 300) { r = x; g = 0; b = 1; }
            else { r = 1; g = 0; b = x; }
            return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
        }

        public void Dispose() { }
    }
}
