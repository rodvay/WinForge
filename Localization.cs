using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WinForge
{
    internal static class Loc
    {
        public static string DetectSystemLanguage()
        {
            try
            {
                string two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                if (string.Equals(two, "tr", StringComparison.OrdinalIgnoreCase)) return "tr";
                if (string.Equals(two, "zh", StringComparison.OrdinalIgnoreCase)) return "zh";
            }
            catch
            {
            }
            return "en";
        }

        public static string T(string lang, string en, string tr, string zh)
        {
            if (string.Equals(lang, "tr", StringComparison.OrdinalIgnoreCase)) return tr;
            if (string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase)) return zh;
            return en;
        }

        public static string FontFamily(string lang)
        {
            return string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase) ? "Microsoft YaHei UI" : "Segoe UI";
        }

        public static CultureInfo Culture(string lang)
        {
            try
            {
                if (string.Equals(lang, "tr", StringComparison.OrdinalIgnoreCase)) return CultureInfo.GetCultureInfo("tr-TR");
                if (string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase)) return CultureInfo.GetCultureInfo("zh-CN");
                return CultureInfo.GetCultureInfo("en-US");
            }
            catch
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }

    internal sealed class UserPrefs
    {
        public string Language;
        /// <summary>Encrypt DNS (DNS over HTTPS) when a DNS provider is applied, where Windows supports it. On by default, like WinUtil.</summary>
        public bool Doh = true;

        public UserPrefs()
        {
            Language = Loc.DetectSystemLanguage();
        }

        private static string GetPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "WinForge"), "settings.ini");
        }

        public static UserPrefs Parse(string[] lines)
        {
            UserPrefs p = new UserPrefs();
            if (lines == null) return p;
            foreach (string line in lines)
            {
                int eq = (line ?? "").IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                if (k == "Language" && (v == "tr" || v == "en" || v == "zh")) p.Language = v;
                else if (k == "Doh") p.Doh = v != "0";
            }
            return p;
        }

        public string Serialize()
        {
            return "Language=" + (Language ?? "en") + Environment.NewLine + "Doh=" + (Doh ? "1" : "0") + Environment.NewLine;
        }

        public static UserPrefs Load()
        {
            try
            {
                string path = GetPath();
                if (File.Exists(path)) return Parse(File.ReadAllLines(path, Encoding.UTF8));
            }
            catch { }
            return new UserPrefs();
        }

        public void Save()
        {
            try
            {
                string path = GetPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(path, Serialize(), Encoding.UTF8);
            }
            catch { }
        }
    }

    internal static class WinNative
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct IoCounters
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        public const int WM_DPICHANGED = 0x02E0;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_CAPTION_COLOR = 35;
        public const int DWMWA_TEXT_COLOR = 36;
        private const int WM_SETTINGCHANGE = 0x001A;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, int Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private const int EM_SETCUEBANNER = 0x1501;

        public static void SetCueBanner(IntPtr hwnd, string text)
        {
            try
            {
                if (hwnd != IntPtr.Zero)
                    SendMessage(hwnd, EM_SETCUEBANNER, new IntPtr(1), text ?? "");
            }
            catch { }
        }

        public static void EnableDpiAwareness()
        {
            try { if (SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        public static void ApplyDarkTitleBar(IntPtr hwnd, Color captionColor, Color textColor)
        {
            try
            {
                int enabled = 1;
                if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref enabled, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref enabled, sizeof(int));

                int capRef = captionColor.R | (captionColor.G << 8) | (captionColor.B << 16);
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref capRef, sizeof(int));

                int txtRef = textColor.R | (textColor.G << 8) | (textColor.B << 16);
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref txtRef, sizeof(int));
            }
            catch { }
        }

        public static void BroadcastSettingsChange(string area)
        {
            try
            {
                IntPtr res;
                SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, area, 0x0002, 1000, out res);
            }
            catch { }
        }

        /// <summary>Opens an https link in the default browser.</summary>
        public static bool OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                using (Process.Start(psi)) { }
                return true;
            }
            catch { return false; }
        }

        /// <summary>Opens File Explorer with the file selected.</summary>
        public static void ShowInExplorer(string file)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + file + "\"");
                psi.UseShellExecute = true;
                using (Process.Start(psi)) { }
            }
            catch { }
        }

        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool RestartAsAdministrator(string extraArgs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                if (!string.IsNullOrEmpty(extraArgs))
                    psi.Arguments = extraArgs;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string GetWindowsVersionBadge()
        {
            try
            {
                Version v = Environment.OSVersion.Version;
                string osName = (v.Major >= 10 && v.Build >= 22000) ? "Windows 11" : "Windows 10";
                return string.Format("{0} · Build {1}", osName, v.Build);
            }
            catch
            {
                return "Windows 10/11";
            }
        }

        private static int CountExplorerInSession(int session)
        {
            int n = 0;
            foreach (Process p in Process.GetProcessesByName("explorer"))
            {
                try { if (p.SessionId == session) n++; } catch { }
                finally { p.Dispose(); }
            }
            return n;
        }

        /// <summary>
        /// Restarts only the Explorer shell of the current user session (never other signed-in users).
        /// Windows' AutoRestartShell normally relaunches it; if it has not come back after ~10 s, it is started
        /// explicitly — de-elevated through the running shell token when WinForge itself runs as admin.
        /// </summary>
        public static bool RestartExplorerSafely(Action<string> log)
        {
            try
            {
                int session = Process.GetCurrentProcess().SessionId;
                if (log != null) log("Stopping explorer.exe (session " + session + ")...");
                foreach (Process p in Process.GetProcessesByName("explorer"))
                {
                    try
                    {
                        if (p.SessionId != session) continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }

                for (int i = 0; i < 40; i++)
                {
                    Thread.Sleep(250);
                    if (CountExplorerInSession(session) > 0)
                    {
                        if (log != null) log("Windows Explorer restarted cleanly.");
                        return true;
                    }
                }

                if (log != null) log("Explorer did not auto-restart; starting it...");
                if (IsAdministrator())
                {
                    // Launch via the Task Scheduler as the interactive user so the shell is NOT elevated.
                    RunProcessStreaming("schtasks.exe", "/Create /TN \"WinForgeExplorerRestart\" /TR \"explorer.exe\" /SC ONCE /ST 00:00 /RL LIMITED /F /IT", null, null);
                    RunProcessStreaming("schtasks.exe", "/Run /TN \"WinForgeExplorerRestart\"", null, null);
                    Thread.Sleep(1500);
                    RunProcessStreaming("schtasks.exe", "/Delete /TN \"WinForgeExplorerRestart\" /F", null, null);
                }
                if (CountExplorerInSession(session) == 0)
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                if (log != null) log("Windows Explorer restarted.");
                return true;
            }
            catch (Exception ex)
            {
                if (log != null) log("Explorer restart error: " + ex.Message);
                return false;
            }
        }

        internal static Encoding ResolveProcessEncoding(string fileName)
        {
            string exe = Path.GetFileName(fileName ?? "").ToLowerInvariant();
            // sfc.exe outputs UTF-16 LE; reading as UTF-8 truncates lines at NUL bytes!
            if (exe == "sfc.exe" || exe == "sfc") return Encoding.Unicode;
            // winget & powershell (with UTF-8 OutputEncoding) output UTF-8
            if (exe == "winget.exe" || exe == "winget" || exe == "powershell.exe" || exe == "powershell" || exe == "pwsh.exe")
                return Encoding.UTF8;
            // Legacy Win32 console tools (DISM, net, netsh, ipconfig, bcdedit, powercfg, w32tm) output OEM codepage (GBK 936 on zh-CN, CP857 on tr-TR, CP437 on en-US)
            try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.Default; }
        }

        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        /// <summary>Decodes one line of console output: pure ASCII as is, valid UTF-8 as UTF-8 (Edge setup, Chocolatey,
        /// PowerShell), anything else with the tool's code page (OEM CP857 / GBK 936 / CP437 from DISM, netsh, ...).</summary>
        internal static string DecodeConsoleBytes(byte[] bytes, Encoding fallback)
        {
            bool ascii = true;
            for (int i = 0; i < bytes.Length; i++) if (bytes[i] >= 0x80) { ascii = false; break; }
            if (ascii) return Encoding.ASCII.GetString(bytes);
            string s;
            try { s = StrictUtf8.GetString(bytes); }
            catch (DecoderFallbackException) { s = fallback.GetString(bytes); }
            return s.TrimStart('\uFEFF');
        }

        public const int ExitCancelled = -1;
        public const int ExitStartFailed = -2;
        public const int ExitTimedOut = -3;
        public const int ExitStalled = -4;

        public static int RunProcessStreaming(string fileName, string args, Action<string> onLine, Func<bool> isCancelled)
        {
            return RunProcessStreaming(fileName, args, onLine, isCancelled, 0);
        }

        public static int RunProcessStreaming(string fileName, string args, Action<string> onLine, Func<bool> isCancelled, int timeoutMs)
        {
            return RunProcessStreaming(fileName, args, onLine, isCancelled, timeoutMs, null);
        }

        /// <summary>
        /// Runs a console tool hidden, streaming cleaned stdout/stderr lines. Never throws:
        /// returns the exit code, -1 when cancelled (whole process tree is killed), -2 when the tool could not be started,
        /// -3 when timeoutMs elapsed, -4 when isStalled reported that the tool stopped responding (tree killed).
        /// </summary>
        public static int RunProcessStreaming(string fileName, string args, Action<string> onLine, Func<bool> isCancelled, int timeoutMs, Func<bool> isStalled)
        {
            Encoding enc = ResolveProcessEncoding(fileName);
            // UTF-16 tools (sfc) keep their fixed decoding; everything else is read losslessly as bytes (Latin-1 maps 1:1)
            // and decoded per line, because tools differ: DISM/netsh print OEM, Edge setup/choco/PowerShell print UTF-8
            bool sniff = !(enc is UnicodeEncoding);
            Encoding latin1 = Encoding.GetEncoding(28591);
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = fileName;
            psi.Arguments = args ?? "";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            psi.StandardOutputEncoding = sniff ? latin1 : enc;
            psi.StandardErrorEncoding = sniff ? latin1 : enc;

            DataReceivedEventHandler handler = delegate(object s, DataReceivedEventArgs e)
            {
                if (!string.IsNullOrEmpty(e.Data) && onLine != null)
                {
                    string text = sniff ? DecodeConsoleBytes(latin1.GetBytes(e.Data), enc) : e.Data;
                    string clean = CleanConsoleLine(text);
                    if (!string.IsNullOrEmpty(clean)) { try { onLine(clean); } catch { } }
                }
            };

            using (ProcessJob job = new ProcessJob())
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += handler;
                p.ErrorDataReceived += handler;
                try
                {
                    p.Start();
                }
                catch (Exception ex)
                {
                    Log.Write("[PROC] could not start " + fileName + ": " + ex.Message);
                    if (onLine != null) { try { onLine("Could not start " + fileName + ": " + ex.Message); } catch { } }
                    return ExitStartFailed;
                }
                job.Assign(p);
                try { p.StandardInput.Close(); } catch { }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                Stopwatch sw = Stopwatch.StartNew();
                while (!p.WaitForExit(150))
                {
                    if (isCancelled != null && isCancelled())
                    {
                        job.KillTree(p);
                        return ExitCancelled;
                    }
                    if (timeoutMs > 0 && sw.ElapsedMilliseconds > timeoutMs)
                    {
                        job.KillTree(p);
                        Log.Write("[PROC] timeout: " + fileName + " " + args);
                        return ExitTimedOut;
                    }
                    if (isStalled != null && isStalled())
                    {
                        job.KillTree(p);
                        Log.Write("[PROC] stopped responding: " + fileName + " " + args);
                        return ExitStalled;
                    }
                }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        public static int RunPowerShellEncoded(string script, Action<string> onLine, Func<bool> isCancelled)
        {
            return RunPowerShellEncoded(script, onLine, isCancelled, 0);
        }

        /// <summary>Runs a PowerShell script (Windows PowerShell 5.1, by full path) with UTF-8 output. timeoutMs 0 = no limit.</summary>
        public static int RunPowerShellEncoded(string script, Action<string> onLine, Func<bool> isCancelled, int timeoutMs)
        {
            string full = "$ProgressPreference = 'SilentlyContinue'; $ErrorActionPreference = 'Continue'; [Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " + (script ?? "");
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
            string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(ps)) ps = "powershell.exe";
            return RunProcessStreaming(ps, "-NoProfile -NonInteractive -OutputFormat Text -ExecutionPolicy Bypass -EncodedCommand " + b64, onLine, isCancelled, timeoutMs);
        }

        internal static string CleanConsoleLine(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            if (raw.IndexOf('\0') >= 0) raw = raw.Replace("\0", "");
            // Strip spinner-only noise & PowerShell CLIXML startup progress frames
            string t = raw.Trim();
            if (t.Length == 0) return "";
            if (t == "-" || t == "\\" || t == "|" || t == "/") return "";
            if (t == "#< CLIXML" || (t.StartsWith("<Objs ", StringComparison.Ordinal) && t.IndexOf("S=\"progress\"", StringComparison.Ordinal) >= 0))
                return "";
            return t;
        }
    }
}
