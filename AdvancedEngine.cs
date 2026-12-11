using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace WinForge
{
    internal sealed class AdvancedStatus
    {
        public bool DefenderRealTimeEnabled = true;
        public bool DefenderPolicyDisabled = false;
        public bool DefenderTamperProtected = true;
        public bool DefenderChecked = false;

        public bool EdgeInstalled = false;
        public string EdgeVersion = "";
        public string EdgeSetupPath = "";

        public bool StoreInstalled = true;
        public string StoreVersion = "";
        public bool StoreChecked = false;

        // BitLocker (system drive). -1 = unknown (needs admin)
        public int BitLockerProtection = -1;   // 0 off, 1 on
        public int BitLockerConversion = -1;   // 0 decrypted, 1 encrypted, 2 encrypting, 3 decrypting, 4/5 paused
        public int BitLockerPercent = -1;
        public bool BitLockerAutoEncryptBlocked = false;
    }

    internal sealed class RegistryJunkEntry
    {
        public string Category; // "muicache", "appcompat", "appswitched", "mru"
        public string SubKey;
        public string ValueName;
        public string Reason;
    }

    internal sealed class RegistryScanResult
    {
        public bool Scanned = false;
        public int MuiCacheCount = 0;
        public int AppCompatCount = 0;
        public int AppSwitchedCount = 0;
        public int MruCount = 0;
        public List<RegistryJunkEntry> Entries = new List<RegistryJunkEntry>();
        public string LastBackupPath = "";

        public int TotalCount { get { return Entries != null ? Entries.Count : 0; } }
    }

    internal static class AdvancedEngine
    {
        private const string DefPolicyRoot = @"SOFTWARE\Policies\Microsoft\Windows Defender";
        private const string DefPolicyRt = @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection";
        private const string DefFeatures = @"SOFTWARE\Microsoft\Windows Defender\Features";

        internal const string KeyMuiCache = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";
        internal const string KeyAppCompat = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store";
        internal const string KeyAppSwitched = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\AppSwitched";
        internal const string KeyRunMru = @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU";
        internal const string KeyTypedPaths = @"Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths";

        public static string GetBackupDirectory() { return AppInfo.BackupDir; }

        public static void OpenBackupDirectory()
        {
            try
            {
                string dir = GetBackupDirectory();
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + dir + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch { }
        }

        public static void OpenWindowsSecurity()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("windowsdefender://threatsettings");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch
            {
                try
                {
                    ProcessStartInfo psi2 = new ProcessStartInfo("windowsdefender:");
                    psi2.UseShellExecute = true;
                    Process.Start(psi2);
                }
                catch { }
            }
        }

        // ==================== LIVE STATUS DETECTION ====================

        public static AdvancedStatus ReadFastStatus()
        {
            AdvancedStatus st = new AdvancedStatus();

            // 1. Edge (instant filesystem check; never touches EdgeWebView2)
            string edgeExe = FindEdgeExePath();
            st.EdgeInstalled = !string.IsNullOrEmpty(edgeExe);
            if (st.EdgeInstalled)
            {
                try
                {
                    FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(edgeExe);
                    st.EdgeVersion = fvi != null && !string.IsNullOrEmpty(fvi.ProductVersion) ? fvi.ProductVersion : "";
                }
                catch { }
            }
            st.EdgeSetupPath = FindEdgeSetupExe();

            // 2. Defender Policy & Tamper Protection fast registry read
            int disSpy = RegHelper.ReadDword(Registry.LocalMachine, DefPolicyRoot, "DisableAntiSpyware", 0);
            int disRt = RegHelper.ReadDword(Registry.LocalMachine, DefPolicyRt, "DisableRealtimeMonitoring", 0);
            st.DefenderPolicyDisabled = (disSpy == 1 || disRt == 1);

            int tp = RegHelper.ReadDword(Registry.LocalMachine, DefFeatures, "TamperProtection", 1);
            st.DefenderTamperProtected = ((tp & 1) != 0);
            st.DefenderRealTimeEnabled = !st.DefenderPolicyDisabled || st.DefenderTamperProtected;

            return st;
        }

        public static AdvancedStatus ReadFullStatus()
        {
            AdvancedStatus st = ReadFastStatus();
            string outTxt = RunQuickPowerShell(
                "$m = Get-MpComputerStatus -ErrorAction SilentlyContinue; if ($m) { Write-Output ('RT=' + $m.RealTimeProtectionEnabled + ';TP=' + $m.IsTamperProtected) }; " +
                "$p = Get-AppxPackage -Name Microsoft.WindowsStore -ErrorAction SilentlyContinue | Select-Object -First 1; if ($p) { Write-Output ('STORE=YES;' + $p.Version) } else { Write-Output 'STORE=NO' }",
                20000);
            if (outTxt.IndexOf("RT=False", StringComparison.OrdinalIgnoreCase) >= 0) { st.DefenderRealTimeEnabled = false; st.DefenderChecked = true; }
            else if (outTxt.IndexOf("RT=True", StringComparison.OrdinalIgnoreCase) >= 0) { st.DefenderRealTimeEnabled = true; st.DefenderChecked = true; }
            if (outTxt.IndexOf("TP=False", StringComparison.OrdinalIgnoreCase) >= 0) st.DefenderTamperProtected = false;
            else if (outTxt.IndexOf("TP=True", StringComparison.OrdinalIgnoreCase) >= 0) st.DefenderTamperProtected = true;
            int si = outTxt.IndexOf("STORE=YES;", StringComparison.OrdinalIgnoreCase);
            if (si >= 0)
            {
                st.StoreInstalled = true;
                string ver = outTxt.Substring(si + 10).Trim();
                int nl = ver.IndexOfAny(new char[] { '\r', '\n' });
                st.StoreVersion = nl > 0 ? ver.Substring(0, nl).Trim() : ver;
                st.StoreChecked = true;
            }
            else if (outTxt.IndexOf("STORE=NO", StringComparison.OrdinalIgnoreCase) >= 0) { st.StoreInstalled = false; st.StoreVersion = ""; st.StoreChecked = true; }
            ReadBitLocker(st);
            return st;
        }

        internal static string RunQuickPowerShell(string script, int timeoutMs)
        {
            StringBuilder sb = new StringBuilder();
            object gate = new object();
            try { WinNative.RunPowerShellEncoded(script, delegate(string l) { lock (gate) sb.AppendLine(l); }, null, Math.Max(1000, timeoutMs)); }
            catch (Exception ex) { Log.Error("quick ps", ex); }
            lock (gate) return sb.ToString();
        }

        // ==================== 1. WINDOWS DEFENDER REAL-TIME PROTECTION ====================

        // DisableAntiSpyware is ignored by current Defender platforms; the Real-Time Protection policies are what actually work
        // (only while Tamper Protection is off). All values are recorded first, so "Restore" puts back exactly what was there.
        internal static TweakDefinition DefenderOps()
        {
            RegistryHive lm = RegistryHive.LocalMachine;
            return TweaksEngine.MakeOpSet("defender_rt_off", "Defender real-time protection off",
                TweaksEngine.Dw(lm, DefPolicyRt, "DisableRealtimeMonitoring", 1, null),
                TweaksEngine.Dw(lm, DefPolicyRt, "DisableBehaviorMonitoring", 1, null),
                TweaksEngine.Dw(lm, DefPolicyRt, "DisableOnAccessProtection", 1, null),
                TweaksEngine.Dw(lm, DefPolicyRt, "DisableScanOnRealtimeEnable", 1, null),
                TweaksEngine.Dw(lm, DefPolicyRt, "DisableIOAVProtection", 1, null));
        }

        public static bool DisableDefenderPolicy(Action<string> log, out bool blockedByTamper)
        {
            blockedByTamper = false;
            AdvancedStatus st = ReadFullStatus();
            if (st.DefenderTamperProtected)
            {
                blockedByTamper = true;
                if (log != null)
                {
                    log("[Defender] Tamper Protection is ON — Windows blocks every tool from turning Defender off while it is on.");
                    log("[Defender] Windows Security → Virus & threat protection → Manage settings → turn OFF Tamper Protection, then try again.");
                }
                return false;
            }
            if (log != null) log("[Defender] Turning off real-time protection (Group Policy + Set-MpPreference)...");
            bool ok = DefenderOps().ApplyAction();
            WinNative.RunPowerShellEncoded("Set-MpPreference -DisableRealtimeMonitoring $true -ErrorAction SilentlyContinue", log, null, 60000);
            AdvancedStatus after = ReadFullStatus();
            bool off = after.DefenderChecked && !after.DefenderRealTimeEnabled;
            if (log != null)
                log(off ? "[Defender] Real-time protection is now OFF. Use 'Restore' to turn it back on."
                        : "[Defender] Policies written (" + (ok ? "OK" : "FAILED") + ") but Defender still reports real-time protection ON (another policy, MDM or a third-party antivirus may be in control).");
            return ok && off;
        }

        public static bool RestoreDefenderPolicy(Action<string> log)
        {
            if (log != null) log("[Defender] Restoring real-time protection...");
            bool ok = DefenderOps().RevertAction();
            RegHelper.DeleteValueSafe(Registry.LocalMachine, DefPolicyRoot, "DisableAntiSpyware"); // written by WinForge 2.x
            WinNative.RunPowerShellEncoded("Set-MpPreference -DisableRealtimeMonitoring $false -ErrorAction SilentlyContinue", log, null, 60000);
            AdvancedStatus after = ReadFullStatus();
            if (log != null) log(after.DefenderRealTimeEnabled ? "[Defender] Real-time protection is ON." : "[Defender] Policies restored; Defender reports real-time protection is still off (a third-party antivirus may be active).");
            return ok;
        }

        // ==================== 2. MICROSOFT EDGE (REMOVE / REINSTALL) ====================

        public static string FindEdgeExePath()
        {
            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe")
            };
            foreach (string c in candidates)
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            return "";
        }

        public static string FindEdgeSetupExe()
        {
            string[] bases = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application")
            };
            string bestPath = "";
            Version bestVer = new Version(0, 0, 0, 0);
            foreach (string b in bases)
            {
                if (string.IsNullOrEmpty(b) || !Directory.Exists(b)) continue;
                try
                {
                    foreach (string dir in Directory.GetDirectories(b))
                    {
                        string setup = Path.Combine(dir, @"Installer\setup.exe");
                        if (!File.Exists(setup)) continue;
                        Version v;
                        if (Version.TryParse(Path.GetFileName(dir), out v)) { if (v > bestVer) { bestVer = v; bestPath = setup; } }
                        else if (string.IsNullOrEmpty(bestPath)) bestPath = setup;
                    }
                }
                catch { }
            }
            return bestPath;
        }

        private static void KillProcesses(string name)
        {
            foreach (Process p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { } finally { p.Dispose(); }
            }
        }

        /// <summary>Uninstalls Edge with its own setup.exe. Outside the EEA setup.exe refuses unless the legacy Edge stub exists and
        /// EdgeUpdateDev\AllowUninstall is set, so both are prepared temporarily and cleaned up afterwards. WebView2 and user profiles are kept.</summary>
        public static bool RemoveEdge(Action<string> log, Func<bool> isCancelled)
        {
            string setup = FindEdgeSetupExe();
            if (string.IsNullOrEmpty(setup))
            {
                if (log != null) log("[Edge] Edge setup.exe not found — Edge is probably not installed.");
                return string.IsNullOrEmpty(FindEdgeExePath());
            }
            string stubDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SystemApps\Microsoft.MicrosoftEdge_8wekyb3d8bbwe");
            string stub = Path.Combine(stubDir, "MicrosoftEdge.exe");
            bool createdStub = false, createdDir = false;
            RegistryValueKind k; object prevAllow;
            bool hadAllow = RegRoot.TryRead(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdateDev", "AllowUninstall", out k, out prevAllow);
            try
            {
                if (log != null) log("[Edge] Closing Microsoft Edge...");
                KillProcesses("msedge");
                RegRoot.Write(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdateDev", "AllowUninstall", RegistryValueKind.DWord, 1);
                try
                {
                    if (!Directory.Exists(stubDir)) { Directory.CreateDirectory(stubDir); createdDir = true; }
                    if (!File.Exists(stub)) { File.WriteAllBytes(stub, new byte[0]); createdStub = true; }
                }
                catch (Exception ex) { if (log != null) log("[Edge] Note: could not prepare the legacy stub (" + ex.Message + ")."); }
                if (log != null) log("[Edge] " + setup + " --uninstall --system-level --force-uninstall");
                int code = WinNative.RunProcessStreaming(setup, "--uninstall --system-level --verbose-logging --force-uninstall", log, isCancelled, 600000);
                if (log != null) log("[Edge] setup.exe exited with code " + code + ".");
                for (int i = 0; i < 20 && !string.IsNullOrEmpty(FindEdgeExePath()); i++) Thread.Sleep(500);
            }
            finally
            {
                try { if (createdStub) File.Delete(stub); if (createdDir) Directory.Delete(stubDir, false); } catch { }
                if (hadAllow) RegRoot.Write(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdateDev", "AllowUninstall", k, prevAllow);
                else { RegRoot.Delete(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdateDev", "AllowUninstall"); RegRoot.DeleteKeyIfEmpty(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdateDev"); }
            }
            bool gone = string.IsNullOrEmpty(FindEdgeExePath());
            if (log != null)
                log(gone ? "[Edge] Microsoft Edge removed (WebView2 Runtime and your Edge profile data were kept). Windows Update may offer it again."
                         : "[Edge] Edge is still installed — Microsoft blocks removal on this Windows build/region.");
            return gone;
        }

        public static bool ReinstallEdge(Action<string> log, Func<bool> isCancelled)
        {
            if (!WingetEngine.IsWingetAvailableQuick())
            {
                if (log != null) log("[Edge] WinGet is not available — run 'Install / Repair WinGet' on the Features & Fixes tab first.");
                return false;
            }
            if (log != null) log("[Edge] Installing Microsoft Edge via WinGet (Microsoft.Edge)...");
            int code = WinNative.RunProcessStreaming("winget.exe", "install --id Microsoft.Edge --exact --source winget --silent" + WingetEngine.CommonArgs(true), log, isCancelled, 1800000);
            bool ok = WingetEngine.IsWingetSuccess(code) || !string.IsNullOrEmpty(FindEdgeExePath());
            if (log != null) log(ok ? "[Edge] Microsoft Edge installed." : "[Edge] WinGet exited with code " + code + ".");
            return ok;
        }

        // ==================== 3. MICROSOFT STORE (REMOVE / REINSTALL) ====================

        public static bool RemoveStore(Action<string> log, Func<bool> isCancelled)
        {
            if (log != null) log("[Store] Removing Microsoft Store for the current user (App Installer / WinGet is kept)...");
            int code = WinNative.RunPowerShellEncoded(
                "Get-AppxPackage -Name Microsoft.WindowsStore | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName -ErrorAction Stop }; " +
                "if (Get-AppxPackage -Name Microsoft.WindowsStore) { exit 2 } else { exit 0 }", log, isCancelled, 300000);
            if (log != null) log(code == 0 ? "[Store] Microsoft Store removed. Use 'Reinstall' to get it back." : "[Store] Removal failed (exit " + code + ").");
            return code == 0;
        }

        public static bool IsStoreInstalled()
        {
            return RunQuickPowerShell("if (Get-AppxPackage -Name Microsoft.WindowsStore) { 'STORE=YES' } else { 'STORE=NO' }", 20000).IndexOf("STORE=YES", StringComparison.Ordinal) >= 0;
        }

        public static bool ReinstallStore(Action<string> log, Func<bool> isCancelled)
        {
            if (log != null) log("[Store] Re-registering Microsoft Store from the system copy...");
            WinNative.RunPowerShellEncoded(
                "Get-AppxPackage -AllUsers Microsoft.WindowsStore | ForEach-Object { Add-AppxPackage -DisableDevelopmentMode -Register ($_.InstallLocation + '\\AppxManifest.xml') -ErrorAction SilentlyContinue }",
                log, isCancelled, 300000);
            if (IsStoreInstalled()) { if (log != null) log("[Store] Microsoft Store is installed."); return true; }

            string wsreset = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsreset.exe");
            if (File.Exists(wsreset))
            {
                if (log != null) log("[Store] Running wsreset.exe -i (downloads the Store from Microsoft)...");
                WinNative.RunProcessStreaming(wsreset, "-i", log, isCancelled, 120000);
                for (int i = 0; i < 24 && !(isCancelled != null && isCancelled()); i++)
                {
                    if (IsStoreInstalled()) { if (log != null) log("[Store] Microsoft Store is installed."); return true; }
                    Thread.Sleep(5000);
                }
            }
            if (WingetEngine.IsWingetAvailableQuick())
            {
                if (log != null) log("[Store] Trying WinGet (msstore 9WZDNCRFJBMP)...");
                WinNative.RunProcessStreaming("winget.exe", "install --id 9WZDNCRFJBMP --exact --source msstore --silent" + WingetEngine.CommonArgs(true), log, isCancelled, 900000);
            }
            bool ok = IsStoreInstalled();
            if (log != null) log(ok ? "[Store] Microsoft Store is installed." : "[Store] The Store could not be reinstalled automatically. Run 'wsreset -i' again later.");
            return ok;
        }

        // ==================== 4. BITLOCKER ====================

        private const string BitLockerKey = @"SYSTEM\CurrentControlSet\Control\BitLocker";

        public static void ReadBitLocker(AdvancedStatus st)
        {
            st.BitLockerAutoEncryptBlocked = RegHelper.ReadDword(Registry.LocalMachine, BitLockerKey, "PreventDeviceEncryption", 0) == 1;
            if (!WinNative.IsAdministrator()) return;
            try
            {
                string drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\CIMV2\Security\MicrosoftVolumeEncryption",
                    "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter = '" + drive + "'"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject o in col)
                    {
                        using (o)
                        {
                            st.BitLockerProtection = Convert.ToInt32(o["ProtectionStatus"]);
                            ManagementBaseObject outp = o.InvokeMethod("GetConversionStatus", null, null);
                            if (outp != null)
                            {
                                st.BitLockerConversion = Convert.ToInt32(outp["ConversionStatus"]);
                                st.BitLockerPercent = Convert.ToInt32(outp["EncryptionPercentage"]);
                            }
                        }
                    }
                }
                if (st.BitLockerConversion < 0) { st.BitLockerProtection = 0; st.BitLockerConversion = 0; st.BitLockerPercent = 0; }
            }
            catch (Exception ex) { Log.Write("[BitLocker] status unavailable: " + ex.Message); }
        }

        /// <summary>Turns BitLocker off on the system drive (decrypts in the background) and blocks automatic device encryption.</summary>
        public static bool DisableBitLocker(Action<string> log, Func<bool> isCancelled)
        {
            AdvancedStatus st = new AdvancedStatus();
            ReadBitLocker(st);
            bool ok = RegHelper.WriteDword(Registry.LocalMachine, BitLockerKey, "PreventDeviceEncryption", 1);
            if (log != null) log(ok ? "[BitLocker] Automatic device encryption is blocked (PreventDeviceEncryption = 1)." : "[BitLocker] Could not write PreventDeviceEncryption.");
            if (st.BitLockerConversion == 0)
            {
                if (log != null) log("[BitLocker] The system drive is not encrypted — nothing to decrypt.");
                return ok;
            }
            string drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');
            int rc = WinNative.RunProcessStreaming("manage-bde.exe", "-off " + drive, log, isCancelled, 120000);
            if (log != null) log(rc == 0 ? "[BitLocker] Decryption started. It continues in the background (also after a restart); keep the PC plugged in."
                                         : "[BitLocker] manage-bde -off failed (exit " + rc + ").");
            return ok && rc == 0;
        }

        /// <summary>Allows automatic device encryption again and opens the BitLocker settings so the user can re-encrypt and save the recovery key.</summary>
        public static bool AllowBitLocker(Action<string> log)
        {
            bool ok = RegHelper.DeleteValueSafe(Registry.LocalMachine, BitLockerKey, "PreventDeviceEncryption");
            if (log != null) log("[BitLocker] Automatic device encryption is allowed again. Turn BitLocker on in the window that opens (save your recovery key!).");
            try
            {
                ProcessStartInfo psi = SessionInfo.IsHomeEdition()
                    ? new ProcessStartInfo("ms-settings:deviceencryption")
                    : new ProcessStartInfo("control.exe", "/name Microsoft.BitLockerDriveEncryption");
                psi.UseShellExecute = true;
                using (Process.Start(psi)) { }
            }
            catch (Exception ex) { Log.Error("open bitlocker", ex); }
            return ok;
        }

        // ==================== 5. SAFE BACKUP-FIRST REGISTRY CLEANUP ====================

        private static HashSet<char> GetReadyFixedDrives()
        {
            HashSet<char> set = new HashSet<char>();
            try
            {
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (di.DriveType == DriveType.Fixed && di.IsReady && di.Name.Length >= 1)
                            set.Add(char.ToUpperInvariant(di.Name[0]));
                    }
                    catch { }
                }
            }
            catch { }
            return set;
        }

        internal static bool IsSafeOrphanedFilePath(string rawPath, HashSet<char> fixedDrives, string[] allowedExtensions)
        {
            if (string.IsNullOrEmpty(rawPath) || rawPath.Length < 7) return false;
            string p = rawPath.Trim().Trim('"');
            if (p.Length < 7) return false;

            // Must start with absolute local drive letter e.g. C:\
            if (!char.IsLetter(p[0]) || p[1] != ':' || p[2] != '\\') return false;

            // Skip environment variables, shell prefixes, UNC, or unmounted/removable drives
            if (p.IndexOf('%') >= 0 || p.IndexOf('@') >= 0) return false;
            if (!fixedDrives.Contains(char.ToUpperInvariant(p[0]))) return false;

            // Safety guard: NEVER touch core Windows OS binaries or UWP WindowsApps
            string lower = p.ToLowerInvariant();
            if (lower.IndexOf(@"\windows\system32\", StringComparison.Ordinal) >= 0) return false;
            if (lower.IndexOf(@"\windows\syswow64\", StringComparison.Ordinal) >= 0) return false;
            if (lower.IndexOf(@"\windows\winsxs\", StringComparison.Ordinal) >= 0) return false;
            if (lower.IndexOf(@"\program files\windowsapps\", StringComparison.Ordinal) >= 0) return false;

            bool extMatch = false;
            for (int i = 0; i < allowedExtensions.Length; i++)
            {
                if (lower.EndsWith(allowedExtensions[i], StringComparison.Ordinal))
                {
                    extMatch = true;
                    break;
                }
            }
            if (!extMatch) return false;

            // Check invalid path chars before File.Exists
            try
            {
                return !File.Exists(p);
            }
            catch
            {
                return false;
            }
        }

        public static RegistryScanResult ScanSafeRegistry()
        {
            return ScanSafeRegistryUnder(Registry.CurrentUser, KeyMuiCache, KeyAppCompat, KeyAppSwitched, KeyRunMru, KeyTypedPaths);
        }

        internal static RegistryScanResult ScanSafeRegistryUnder(
            RegistryKey root,
            string muiKey,
            string appCompatKey,
            string appSwitchedKey,
            string runMruKey,
            string typedPathsKey)
        {
            RegistryScanResult res = new RegistryScanResult();
            res.Scanned = true;
            HashSet<char> fixedDrives = GetReadyFixedDrives();
            string[] exeExts = new string[] { ".exe", ".msi", ".bat", ".cmd" };
            string[] muiExts = new string[] { ".exe", ".dll", ".cpl", ".msc" };

            // 1. Orphaned MuiCache entries
            ScanPathValues(root, muiKey, "muicache", true, fixedDrives, muiExts, res);

            // 2. Orphaned AppCompat Compatibility Assistant Store entries
            ScanPathValues(root, appCompatKey, "appcompat", false, fixedDrives, exeExts, res);

            // 3. Orphaned FeatureUsage\AppSwitched direct paths
            ScanPathValues(root, appSwitchedKey, "appswitched", false, fixedDrives, new string[] { ".exe" }, res);

            // 4. Explorer RunMRU & TypedPaths history (MRU)
            ScanMruKey(root, runMruKey, true, res);
            ScanMruKey(root, typedPathsKey, false, res);

            return res;
        }

        private static void ScanPathValues(
            RegistryKey root,
            string subKey,
            string category,
            bool stripMuiSuffix,
            HashSet<char> fixedDrives,
            string[] exts,
            RegistryScanResult res)
        {
            if (string.IsNullOrEmpty(subKey)) return;
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(name)) continue;
                        string candidate = name;
                        if (stripMuiSuffix)
                        {
                            if (candidate.EndsWith(".FriendlyAppName", StringComparison.OrdinalIgnoreCase))
                                candidate = candidate.Substring(0, candidate.Length - ".FriendlyAppName".Length);
                            else if (candidate.EndsWith(".ApplicationCompany", StringComparison.OrdinalIgnoreCase))
                                candidate = candidate.Substring(0, candidate.Length - ".ApplicationCompany".Length);
                            else
                                continue; // Ignore LangID or unknown MuiCache metadata
                        }

                        if (IsSafeOrphanedFilePath(candidate, fixedDrives, exts))
                        {
                            RegistryJunkEntry entry = new RegistryJunkEntry();
                            entry.Category = category;
                            entry.SubKey = subKey;
                            entry.ValueName = name;
                            entry.Reason = "Missing file: " + candidate;
                            res.Entries.Add(entry);

                            if (category == "muicache") res.MuiCacheCount++;
                            else if (category == "appcompat") res.AppCompatCount++;
                            else if (category == "appswitched") res.AppSwitchedCount++;
                        }
                    }
                }
            }
            catch { }
        }

        private static void ScanMruKey(RegistryKey root, string subKey, bool isRunMru, RegistryScanResult res)
        {
            if (string.IsNullOrEmpty(subKey)) return;
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(name)) continue;
                        if (isRunMru)
                        {
                            if (name.Equals("MRUList", StringComparison.OrdinalIgnoreCase)) continue;
                            if (name.Length != 1 || !char.IsLetter(name[0])) continue;
                        }
                        else
                        {
                            if (!name.StartsWith("url", StringComparison.OrdinalIgnoreCase)) continue;
                        }

                        RegistryJunkEntry entry = new RegistryJunkEntry();
                        entry.Category = "mru";
                        entry.SubKey = subKey;
                        entry.ValueName = name;
                        entry.Reason = isRunMru ? "RunMRU history" : "Explorer TypedPaths history";
                        res.Entries.Add(entry);
                        res.MruCount++;
                    }
                }
            }
            catch { }
        }

        private static string EscapeRegString(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string FormatHexBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            StringBuilder sb = new StringBuilder(bytes.Length * 3);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(bytes[i].ToString("x2"));
            }
            return sb.ToString();
        }

        public static string ExportRegBackup(RegistryKey root, string rootHeaderName, List<RegistryJunkEntry> entries, string outPath)
        {
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            Dictionary<string, List<string>> byKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (RegistryJunkEntry e in entries)
            {
                List<string> list;
                if (!byKey.TryGetValue(e.SubKey, out list))
                {
                    list = new List<string>();
                    byKey[e.SubKey] = list;
                }
                if (!list.Contains(e.ValueName)) list.Add(e.ValueName);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            sb.AppendLine("; WinForge Automatic Registry Cleanup Backup — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("; Double-click this .reg file anytime to restore every cleaned entry 100%.");
            sb.AppendLine();

            foreach (KeyValuePair<string, List<string>> kv in byKey)
            {
                using (RegistryKey k = root.OpenSubKey(kv.Key, false))
                {
                    if (k == null) continue;
                    sb.AppendLine("[" + rootHeaderName + "\\" + kv.Key + "]");

                    // Also include MRUList if backing up RunMRU
                    if (kv.Key.EndsWith("RunMRU", StringComparison.OrdinalIgnoreCase))
                    {
                        object mruList = k.GetValue("MRUList", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (mruList != null)
                            sb.AppendLine("\"MRUList\"=\"" + EscapeRegString(mruList.ToString()) + "\"");
                    }

                    foreach (string valName in kv.Value)
                    {
                        object val = k.GetValue(valName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (val == null) continue;
                        RegistryValueKind kind = k.GetValueKind(valName);
                        string quotedName = "\"" + EscapeRegString(valName) + "\"";

                        if (kind == RegistryValueKind.String)
                        {
                            sb.AppendLine(quotedName + "=\"" + EscapeRegString(val.ToString()) + "\"");
                        }
                        else if (kind == RegistryValueKind.DWord)
                        {
                            uint dv = unchecked((uint)Convert.ToInt32(val));
                            sb.AppendLine(quotedName + "=dword:" + dv.ToString("x8"));
                        }
                        else if (kind == RegistryValueKind.QWord)
                        {
                            byte[] qb = BitConverter.GetBytes(Convert.ToInt64(val));
                            sb.AppendLine(quotedName + "=hex(b):" + FormatHexBytes(qb));
                        }
                        else if (kind == RegistryValueKind.Binary && val is byte[])
                        {
                            sb.AppendLine(quotedName + "=hex:" + FormatHexBytes((byte[])val));
                        }
                        else if (kind == RegistryValueKind.ExpandString)
                        {
                            byte[] eb = Encoding.Unicode.GetBytes(val.ToString() + "\0");
                            sb.AppendLine(quotedName + "=hex(2):" + FormatHexBytes(eb));
                        }
                        else if (kind == RegistryValueKind.MultiString && val is string[])
                        {
                            string joined = string.Join("\0", (string[])val) + "\0\0";
                            byte[] mb = Encoding.Unicode.GetBytes(joined);
                            sb.AppendLine(quotedName + "=hex(7):" + FormatHexBytes(mb));
                        }
                    }
                    sb.AppendLine();
                }
            }

            // Standard Windows .reg files use UTF-16 LE with BOM
            File.WriteAllText(outPath, sb.ToString(), new UnicodeEncoding(false, true));
            return outPath;
        }

        public static int CleanScannedRegistry(
            RegistryKey root,
            string rootHeaderName,
            RegistryScanResult scan,
            string backupFilePath,
            Action<string> log)
        {
            if (scan == null || scan.Entries == null || scan.Entries.Count == 0)
                return 0;

            // Step 1: MANDATORY .reg backup first!
            string savedPath = ExportRegBackup(root, rootHeaderName, scan.Entries, backupFilePath);
            if (!File.Exists(savedPath) || new FileInfo(savedPath).Length < 40)
            {
                if (log != null) log("[Registry] ERROR: Could not verify .reg backup — cleanup aborted for safety!");
                return 0;
            }
            scan.LastBackupPath = savedPath;
            if (log != null) log("[Registry] Automatic .reg backup verified: " + savedPath);

            // Step 2: Clean only verified entries
            int removed = 0;
            Dictionary<string, List<string>> byKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (RegistryJunkEntry e in scan.Entries)
            {
                List<string> list;
                if (!byKey.TryGetValue(e.SubKey, out list))
                {
                    list = new List<string>();
                    byKey[e.SubKey] = list;
                }
                list.Add(e.ValueName);
            }

            foreach (KeyValuePair<string, List<string>> kv in byKey)
            {
                try
                {
                    using (RegistryKey k = root.OpenSubKey(kv.Key, true))
                    {
                        if (k == null) continue;
                        foreach (string name in kv.Value)
                        {
                            try
                            {
                                k.DeleteValue(name, false);
                                removed++;
                            }
                            catch { }
                        }
                        // If we cleaned RunMRU, reset MRUList to empty cleanly
                        if (kv.Key.EndsWith("RunMRU", StringComparison.OrdinalIgnoreCase))
                        {
                            try { k.SetValue("MRUList", "", RegistryValueKind.String); } catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (log != null) log("[Registry] Skipped " + kv.Key + ": " + ex.Message);
                }
            }

            if (log != null) log("[Registry] Cleaned " + removed + " verified orphaned/MRU entries. Restore anytime via backup .reg.");
            return removed;
        }
    }
}
