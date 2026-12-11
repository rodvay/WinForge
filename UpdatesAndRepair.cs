using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WinForge
{
    internal enum UpdateMode { Default = 0, Recommended = 1, Disabled = 2, Custom = 3 }

    internal sealed class UpdatePolicyState
    {
        public UpdateMode Mode;
        public bool IsSecurityDeferred;      // Feature +365d, Quality +4d
        public bool IsDisabled;
        public bool ExcludeDrivers;
        public bool PreventAutoReboot;
        public int FeatureDeferDays;
        public int QualityDeferDays;
    }

    internal sealed class RepairActionItem
    {
        public string Id;
        public string NameEn, NameTr, NameZh;
        public string DescEn, DescTr, DescZh;
        public string CommandHint;
        public bool RequiresAdmin;
        /// <summary>Returns true on success. Never throws (wrapped by the caller).</summary>
        public Func<Action<string>, Func<bool>, bool> Run;

        public bool Execute(Action<string> log, Func<bool> cancel)
        {
            try
            {
                bool ok = Run != null && Run(log, cancel);
                if (log != null) log(ok ? "[DONE] " + NameEn : "[FAILED] " + NameEn + " — see the log above / " + Log.CurrentFile);
                return ok;
            }
            catch (Exception ex) { Log.Error("repair " + Id, ex); if (log != null) log("[ERROR] " + ex.Message); return false; }
        }

        public string GetName(string lang) { return Loc.T(lang, NameEn, NameTr, NameZh); }
        public string GetDesc(string lang) { return Loc.T(lang, DescEn, DescTr, DescZh); }
    }

    internal enum FeatureState { Unknown = 0, Enabled = 1, Disabled = 2, NotAvailable = 3, Partial = 4 }

    internal sealed class WinFeatureItem
    {
        public string Id;
        public string NameEn, NameTr, NameZh;
        public string DescEn, DescTr, DescZh;
        public string FeatureHint;
        public string[] DismFeatures = new string[0];    // used for state detection (Win32_OptionalFeature)
        public Func<FeatureState> CustomState;           // for capabilities / bcdedit / registry based items
        public FeatureState State;
        public bool RebootRequired;
        public Func<Action<string>, Func<bool>, bool> Enable;
        public Func<Action<string>, Func<bool>, bool> Disable;

        public bool EnableAction(Action<string> log, Func<bool> cancel) { return RunSafe(Enable, "enable", log, cancel); }
        public bool DisableAction(Action<string> log, Func<bool> cancel) { return RunSafe(Disable, "disable", log, cancel); }

        private bool RunSafe(Func<Action<string>, Func<bool>, bool> f, string verb, Action<string> log, Func<bool> cancel)
        {
            try
            {
                bool ok = f != null && f(log, cancel);
                if (log != null) log(ok ? "[DONE] " + NameEn + " (" + verb + ")" + (RebootRequired ? " — restart Windows to finish." : "")
                                        : "[FAILED] " + NameEn + " (" + verb + ") — see the log above / " + Log.CurrentFile);
                return ok;
            }
            catch (Exception ex) { Log.Error("feature " + Id, ex); if (log != null) log("[ERROR] " + ex.Message); return false; }
        }

        public string GetName(string lang) { return Loc.T(lang, NameEn, NameTr, NameZh); }
        public string GetDesc(string lang) { return Loc.T(lang, DescEn, DescTr, DescZh); }
    }

    internal sealed class ControlPanelShortcut
    {
        public string NameEn, NameTr, NameZh;
        public string Target;
        public string Args;

        public ControlPanelShortcut(string en, string tr, string zh, string target, string args)
        {
            NameEn = en; NameTr = tr; NameZh = zh; Target = target; Args = args;
        }

        public string GetName(string lang) { return Loc.T(lang, NameEn, NameTr, NameZh); }
    }

    /// <summary>Authenticode check of a file's embedded signature (WinVerifyTrust, no UI, no network revocation lookup).</summary>
    internal static class Authenticode
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

        private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private const uint WTD_UI_NONE = 2, WTD_REVOKE_NONE = 0, WTD_CHOICE_FILE = 1, WTD_STATEACTION_IGNORE = 0, WTD_REVOCATION_CHECK_NONE = 0x10;

        /// <summary>0 when the file carries a valid embedded signature that chains to a trusted root, else the WinVerifyTrust error.</summary>
        public static int Verify(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return unchecked((int)0x80070002);
            WINTRUST_FILE_INFO fi = new WINTRUST_FILE_INFO();
            fi.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
            fi.pcwszFilePath = path;
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            IntPtr pData = IntPtr.Zero;
            try
            {
                Marshal.StructureToPtr(fi, pFile, false);
                WINTRUST_DATA wd = new WINTRUST_DATA();
                wd.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA));
                wd.dwUIChoice = WTD_UI_NONE;
                wd.fdwRevocationChecks = WTD_REVOKE_NONE;
                wd.dwUnionChoice = WTD_CHOICE_FILE;
                wd.pFile = pFile;
                wd.dwStateAction = WTD_STATEACTION_IGNORE;
                wd.dwProvFlags = WTD_REVOCATION_CHECK_NONE;
                pData = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(wd, pData, false);
                return WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, pData);
            }
            catch (Exception ex) { Log.Write("[SIG] " + path + ": " + ex.Message); return -1; }
            finally
            {
                Marshal.DestroyStructure(pFile, typeof(WINTRUST_FILE_INFO));
                Marshal.FreeHGlobal(pFile);
                if (pData != IntPtr.Zero) Marshal.FreeHGlobal(pData);
            }
        }

        /// <summary>Subject of the certificate that signed the file ("" when unsigned).</summary>
        public static string SignerSubject(string path)
        {
            try { return new X509Certificate2(X509Certificate.CreateFromSignedFile(path)).Subject ?? ""; }
            catch { return ""; }
        }

        /// <summary>True only for a valid signature by Microsoft Corporation.</summary>
        public static bool IsMicrosoftSigned(string path, out string detail)
        {
            int rc = Verify(path);
            string subject = SignerSubject(path);
            bool ms = subject.IndexOf("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) >= 0;
            detail = rc == 0 ? (ms ? "valid Microsoft signature" : "signed by someone else: " + subject)
                             : "no valid signature (0x" + rc.ToString("X8", CultureInfo.InvariantCulture) + ")";
            return rc == 0 && ms;
        }
    }

    /// <summary>WinUtil's "Set Up Autologin": downloads Sysinternals Autologon and starts it. WinForge also checks the file's
    /// Microsoft signature before running it.</summary>
    internal static class AutoLogonTool
    {
        public const string Url = "https://live.sysinternals.com/Autologon.exe";

        public static string ExePath { get { return Path.Combine(Path.Combine(AppInfo.DataDir, "tools"), "Autologon.exe"); } }

        /// <summary>Downloads (when needed) and verifies the tool; returns its path or null.</summary>
        public static string Fetch(Action<string> log, Func<bool> cancel)
        {
            string target = ExePath;
            string detail;
            if (File.Exists(target) && Authenticode.IsMicrosoftSigned(target, out detail))
            {
                if (log != null) log("[AutoLogon] Using the verified copy in " + target);
                return target;
            }
            string dir = Path.GetDirectoryName(target);
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, "Autologon.download");
            try
            {
                if (log != null) log("[AutoLogon] Downloading " + Url + " ...");
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                using (WebClient wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "WinForge/" + AppInfo.Version;
                    wc.DownloadFile(Url, tmp);
                }
                if (cancel != null && cancel()) { File.Delete(tmp); return null; }
                if (!Authenticode.IsMicrosoftSigned(tmp, out detail))
                {
                    if (log != null) log("[AutoLogon] Refused: the download has " + detail + ". Nothing was run.");
                    File.Delete(tmp);
                    return null;
                }
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
                if (log != null) log("[AutoLogon] " + detail + " (" + new FileInfo(target).Length.ToString(CultureInfo.InvariantCulture) + " bytes).");
                return target;
            }
            catch (Exception ex)
            {
                if (log != null) log("[AutoLogon] Download failed: " + ex.Message);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                return null;
            }
        }

        public static bool Run(Action<string> log, Func<bool> cancel)
        {
            string exe = Fetch(log, cancel);
            if (exe == null) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, "/accepteula");
                psi.UseShellExecute = true;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                using (Process p = Process.Start(psi))
                    if (log != null) log("[AutoLogon] Opened Autologon" + (p != null ? " (pid " + p.Id.ToString(CultureInfo.InvariantCulture) + ")" : "") +
                                         ": enter the account and password there, then click Enable. Disable in the same window undoes it.");
                return true;
            }
            catch (Exception ex)
            {
                if (log != null) log("[AutoLogon] Could not start Autologon: " + ex.Message);
                return false;
            }
        }
    }

    internal static class UpdatesAndRepairEngine
    {
        private const RegistryHive LM = RegistryHive.LocalMachine;
        private const string WuKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        private const string WuAuKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
        private const string DriverSearchPol = @"SOFTWARE\Policies\Microsoft\Windows\DriverSearching";
        private const string DoConfig = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config";

        internal static readonly string[] UpdateTaskFolders = new string[]
        {
            @"\Microsoft\Windows\InstallService", @"\Microsoft\Windows\UpdateOrchestrator", @"\Microsoft\Windows\UpdateAssistant",
            @"\Microsoft\Windows\WaaSMedic", @"\Microsoft\Windows\WindowsUpdate", @"\Microsoft\WindowsUpdate"
        };

        // ---------- Windows Update op-sets (exact originals are recorded, so every mode is fully reversible) ----------
        internal static TweakDefinition OpsRecommended()
        {
            return TweaksEngine.MakeOpSet("wu_recommended", "Windows Update: Recommended (security) mode",
                TweaksEngine.Dw(LM, WuKey, "DeferFeatureUpdates", 1, null),
                TweaksEngine.Dw(LM, WuKey, "DeferFeatureUpdatesPeriodInDays", 365, null),
                TweaksEngine.Dw(LM, WuKey, "DeferQualityUpdates", 1, null),
                TweaksEngine.Dw(LM, WuKey, "DeferQualityUpdatesPeriodInDays", 4, null));
        }

        internal static TweakDefinition OpsNoDrivers()
        {
            return TweaksEngine.MakeOpSet("wu_no_drivers", "Windows Update: no driver updates",
                TweaksEngine.Dw(LM, WuKey, "ExcludeWUDriversInQualityUpdate", 1, null),
                TweaksEngine.Dw(LM, DriverSearchPol, "DontPromptForWindowsUpdate", 1, null),
                TweaksEngine.Dw(LM, DriverSearchPol, "DontSearchWindowsUpdate", 1, null),
                TweaksEngine.Dw(LM, DriverSearchPol, "DriverUpdateWizardWuSearchEnabled", 0, null));
        }

        internal static TweakDefinition OpsNoReboot()
        {
            return TweaksEngine.MakeOpSet("wu_no_reboot", "Windows Update: no forced restart while signed in",
                TweaksEngine.Dw(LM, WuAuKey, "NoAutoRebootWithLoggedOnUsers", 1, null),
                TweaksEngine.Dw(LM, WuAuKey, "AUPowerManagement", 0, null));
        }

        internal static TweakDefinition OpsDisable()
        {
            List<TweakOp> ops = new List<TweakOp>();
            ops.Add(TweaksEngine.Dw(LM, WuAuKey, "NoAutoUpdate", 1, null));
            ops.Add(TweaksEngine.Dw(LM, WuAuKey, "AUOptions", 1, null));
            ops.Add(TweaksEngine.Dw(LM, DoConfig, "DODownloadMode", 0, null));
            ops.Add(TweaksEngine.Svc("BITS", 4, 3, true));
            ops.Add(TweaksEngine.Svc("wuauserv", 4, 3, true));
            SvcOp uso = TweaksEngine.Svc("UsoSvc", 4, 2, true); uso.DefaultDelayed = true; ops.Add(uso);
            // Update Medic / Update Health can switch Windows Update back on; Windows protects them, so best effort
            SvcOp medic = TweaksEngine.Svc("WaaSMedicSvc", 4, 3, false); medic.Optional = true; ops.Add(medic);
            SvcOp health = TweaksEngine.Svc("uhssvc", 4, 3, false); health.Optional = true; ops.Add(health);
            foreach (string folder in UpdateTaskFolders)
                foreach (string task in TaskCtl.ListTasks(folder))
                {
                    TaskOp t = TweaksEngine.Task(task); t.Optional = true; ops.Add(t);
                }
            return TweaksEngine.MakeOpSet("wu_disable", "Windows Update: disabled", ops.ToArray());
        }

        public static UpdatePolicyState ReadUpdatePolicy()
        {
            UpdatePolicyState s = new UpdatePolicyState();
            s.FeatureDeferDays = RegHelper.ReadDword(Registry.LocalMachine, WuKey, "DeferFeatureUpdatesPeriodInDays", 0);
            s.QualityDeferDays = RegHelper.ReadDword(Registry.LocalMachine, WuKey, "DeferQualityUpdatesPeriodInDays", 0);
            s.IsSecurityDeferred = RegHelper.ReadDword(Registry.LocalMachine, WuKey, "DeferFeatureUpdates", 0) == 1 && s.FeatureDeferDays >= 30;
            s.ExcludeDrivers = RegHelper.ReadDword(Registry.LocalMachine, WuKey, "ExcludeWUDriversInQualityUpdate", 0) == 1;
            s.PreventAutoReboot = RegHelper.ReadDword(Registry.LocalMachine, WuAuKey, "NoAutoRebootWithLoggedOnUsers", 0) == 1;
            bool d;
            s.IsDisabled = RegHelper.ReadDword(Registry.LocalMachine, WuAuKey, "NoAutoUpdate", 0) == 1 || ServiceCtl.GetStart("wuauserv", out d) == 4;
            if (s.IsDisabled) s.Mode = UpdateMode.Disabled;
            else if (s.IsSecurityDeferred) s.Mode = UpdateMode.Recommended;
            else if (!s.ExcludeDrivers && !s.PreventAutoReboot && s.FeatureDeferDays == 0 && s.QualityDeferDays == 0) s.Mode = UpdateMode.Default;
            else s.Mode = UpdateMode.Custom;
            return s;
        }

        private static bool Run(TweakDefinition set, bool apply, Action<string> log)
        {
            bool ok = apply ? set.ApplyAction() : set.RevertAction();
            if (!ok && log != null) log("[ERROR] " + set.NameEn + (apply ? " could not be applied" : " could not be fully reverted") + " (details: " + Log.CurrentFile + ")");
            return ok;
        }

        /// <summary>Microsoft defaults: restores everything WinForge changed (exact originals), then removes any leftover
        /// deferral/disable policies and makes sure the update services and tasks are back to their Windows defaults.</summary>
        public static bool ApplyDefaultUpdates(Action<string> log)
        {
            if (!WinNative.IsAdministrator()) { if (log != null) log("[ERROR] Administrator privileges required."); return false; }
            bool ok = true;
            ok &= Run(OpsDisable(), false, log);
            ok &= Run(OpsRecommended(), false, log);
            ok &= Run(OpsNoDrivers(), false, log);
            ok &= Run(OpsNoReboot(), false, log);
            string[] wuVals = { "DeferFeatureUpdates", "DeferFeatureUpdatesPeriodInDays", "DeferQualityUpdates", "DeferQualityUpdatesPeriodInDays", "ExcludeWUDriversInQualityUpdate", "DisableWindowsUpdateAccess" };
            foreach (string v in wuVals) ok &= RegHelper.DeleteValueSafe(Registry.LocalMachine, WuKey, v);
            string[] auVals = { "NoAutoUpdate", "AUOptions", "NoAutoRebootWithLoggedOnUsers", "AUPowerManagement" };
            foreach (string v in auVals) ok &= RegHelper.DeleteValueSafe(Registry.LocalMachine, WuAuKey, v);
            RegHelper.DeleteValueSafe(Registry.LocalMachine, DoConfig, "DODownloadMode");
            bool dl;
            if (ServiceCtl.GetStart("BITS", out dl) == 4) ServiceCtl.SetStart("BITS", 3, false);
            if (ServiceCtl.GetStart("wuauserv", out dl) == 4) ServiceCtl.SetStart("wuauserv", 3, false);
            if (ServiceCtl.GetStart("UsoSvc", out dl) == 4) ServiceCtl.SetStart("UsoSvc", 2, true);
            if (ServiceCtl.GetStart("WaaSMedicSvc", out dl) == 4) ServiceCtl.SetStart("WaaSMedicSvc", 3, false);
            if (log != null) log(ok ? "[OK] Windows Update is back to Microsoft defaults." : "[WARN] Windows Update defaults restored with warnings (see log).");
            return ok;
        }

        /// <summary>WinUtil "Security (Recommended)": feature updates +365 days, quality updates +4 days, no driver updates, no forced restart.</summary>
        public static bool ApplySecurityFocusedUpdates(Action<string> log)
        {
            if (!WinNative.IsAdministrator()) { if (log != null) log("[ERROR] Administrator privileges required."); return false; }
            bool ok = Run(OpsDisable(), false, log);
            ok &= Run(OpsRecommended(), true, log);
            ok &= Run(OpsNoDrivers(), true, log);
            ok &= Run(OpsNoReboot(), true, log);
            if (log != null) log(ok ? "[OK] Recommended update policy applied: feature updates +365 days, security updates +4 days, no driver updates, no forced restart."
                                    : "[WARN] Recommended policy applied with warnings.");
            return ok;
        }

        /// <summary>WinUtil "Disable all updates" (NOT recommended). Fully reversible with Default.</summary>
        public static bool DisableUpdates(Action<string> log)
        {
            if (!WinNative.IsAdministrator()) { if (log != null) log("[ERROR] Administrator privileges required."); return false; }
            bool ok = Run(OpsDisable(), true, log);
            if (log != null) log(ok ? "[OK] Windows Update disabled (policy + BITS/wuauserv/UsoSvc disabled + update tasks off). Use 'Default' to turn it back on. Windows Update Medic may re-enable parts of it."
                                    : "[ERROR] Windows Update could not be disabled — nothing was left half-done (changes were rolled back).");
            return ok;
        }

        public static bool SetExcludeDrivers(bool exclude, Action<string> log)
        {
            if (!WinNative.IsAdministrator()) { if (log != null) log("[ERROR] Administrator privileges required."); return false; }
            bool ok = Run(OpsNoDrivers(), exclude, log);
            if (ok && !exclude) RegHelper.DeleteValueSafe(Registry.LocalMachine, WuKey, "ExcludeWUDriversInQualityUpdate");
            if (log != null && ok) log(exclude ? "[OK] Driver updates excluded from Windows Update." : "[OK] Driver updates restored to the Windows default.");
            return ok;
        }

        public static bool SetPreventAutoReboot(bool prevent, Action<string> log)
        {
            if (!WinNative.IsAdministrator()) { if (log != null) log("[ERROR] Administrator privileges required."); return false; }
            bool ok = Run(OpsNoReboot(), prevent, log);
            if (ok && !prevent) RegHelper.DeleteValueSafe(Registry.LocalMachine, WuAuKey, "NoAutoRebootWithLoggedOnUsers");
            if (log != null && ok) log(prevent ? "[OK] No forced restart while you are signed in." : "[OK] Restart policy restored to the Windows default.");
            return ok;
        }

        // ==================== RESTORE POINT ====================

        private const string SrKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";

        /// <summary>Creates a restore point even if one was created in the last 24 h (temporarily lifts the frequency limit, then restores it).</summary>
        public static bool CreateRestorePoint(string description, Action<string> log, Func<bool> cancel)
        {
            if (!WinNative.IsAdministrator()) { if (log != null) log("[Restore point] Skipped: administrator rights required."); return false; }
            RegistryValueKind k; object orig;
            bool had = RegRoot.TryRead(LM, SrKey, "SystemRestorePointCreationFrequency", out k, out orig);
            RegRoot.Write(LM, SrKey, "SystemRestorePointCreationFrequency", RegistryValueKind.DWord, 0);
            try
            {
                string desc = (description ?? "WinForge").Replace("'", "''");
                StringBuilder sb = new StringBuilder();
                int rc = WinNative.RunPowerShellEncoded(
                    "$before = @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue).Count; " +
                    "Enable-ComputerRestore -Drive ($env:SystemDrive + '\\') -ErrorAction SilentlyContinue; " +
                    "try { Checkpoint-Computer -Description '" + desc + "' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop } catch { Write-Output ('ERR: ' + $_.Exception.Message) }; " +
                    "$after = @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue).Count; Write-Output ('RP ' + $before + ' -> ' + $after); if ($after -gt $before) { exit 0 } else { exit 3 }",
                    delegate(string l) { sb.AppendLine(l); if (log != null) log(l); }, cancel, 600000);
                if (log != null) log(rc == 0 ? "[Restore point] Created: " + description : "[Restore point] Could not be created (System Protection may be off or blocked by policy).");
                return rc == 0;
            }
            finally
            {
                if (had) RegRoot.Write(LM, SrKey, "SystemRestorePointCreationFrequency", k, orig);
                else RegRoot.Delete(LM, SrKey, "SystemRestorePointCreationFrequency");
            }
        }

        // ==================== REPAIR TOOLS ====================

        private static int Tool(string exe, string args, Action<string> log, Func<bool> cancel, int timeoutMs)
        {
            if (log != null) log("> " + exe + " " + args);
            return WinNative.RunProcessStreaming(exe, args, log, cancel, timeoutMs);
        }

        private static bool Cancelled(Func<bool> c) { return c != null && c(); }

        public static List<RepairActionItem> BuildRepairActions()
        {
            List<RepairActionItem> list = new List<RepairActionItem>();

            list.Add(MakeRepair("restore_point", true,
                "Create System Restore Point", "Sistem Geri Yükleme Noktası Oluştur", "创建系统还原点",
                "Creates a Windows restore point now (works even if one was made in the last 24 hours).",
                "Şimdi bir Windows geri yükleme noktası oluşturur (son 24 saatte oluşturulmuş olsa bile).",
                "立即创建 Windows 还原点（即使 24 小时内已创建过）。",
                "Checkpoint-Computer",
                delegate(Action<string> log, Func<bool> c) { return CreateRestorePoint("WinForge manual restore point", log, c); }));

            list.Add(MakeRepair("system_repair", true,
                "Full System Corruption Scan & Repair", "Tam Sistem Bozulma Taraması ve Onarımı", "完整系统损坏扫描与修复",
                "Runs CHKDSK scan, SFC, DISM RestoreHealth and SFC again (can take 30+ minutes).",
                "CHKDSK taraması, SFC, DISM RestoreHealth ve tekrar SFC çalıştırır (30+ dakika sürebilir).",
                "依次运行 CHKDSK 扫描、SFC、DISM RestoreHealth，再次 SFC（可能需要 30 分钟以上）。",
                "chkdsk /scan /perf → sfc → DISM → sfc",
                delegate(Action<string> log, Func<bool> c)
                {
                    int chk = Tool("chkdsk.exe", Environment.GetEnvironmentVariable("SystemDrive") + " /scan /perf", log, c, 3600000);
                    if (Cancelled(c)) return false;
                    int s1 = Tool("sfc.exe", "/scannow", log, c, 3600000);
                    if (Cancelled(c)) return false;
                    int dism = Tool("dism.exe", "/Online /Cleanup-Image /RestoreHealth", log, c, 7200000);
                    if (Cancelled(c)) return false;
                    int s2 = Tool("sfc.exe", "/scannow", log, c, 3600000);
                    if (log != null) log("Results: chkdsk=" + chk + " sfc=" + s1 + " dism=" + dism + " sfc=" + s2);
                    return chk >= 0 && chk <= 3 && (dism == 0 || dism == 3010) && s2 >= 0;
                }));

            list.Add(MakeRepair("sfc_scan", true,
                "System File Checker (SFC)", "Sistem Dosyası Denetleyicisi (SFC)", "系统文件检查 (SFC)",
                "Scans and repairs protected Windows system files.",
                "Korunan Windows sistem dosyalarını tarar ve onarır.",
                "扫描并修复受保护的 Windows 系统文件。",
                "sfc /scannow",
                delegate(Action<string> log, Func<bool> c) { return Tool("sfc.exe", "/scannow", log, c, 3600000) >= 0; }));

            list.Add(MakeRepair("dism_restore", true,
                "DISM Component Store Repair", "DISM Bileşen Deposu Onarımı", "DISM 组件存储修复",
                "Repairs the Windows component store from Windows Update.",
                "Windows bileşen deposunu Windows Update üzerinden onarır.",
                "通过 Windows 更新修复组件存储。",
                "DISM /Online /Cleanup-Image /RestoreHealth",
                delegate(Action<string> log, Func<bool> c) { int rc = Tool("dism.exe", "/Online /Cleanup-Image /RestoreHealth", log, c, 7200000); return rc == 0 || rc == 3010; }));

            list.Add(MakeRepair("net_reset", true,
                "Reset Network Stack", "Ağ Yığınını Sıfırla", "重置网络协议栈",
                "Flushes DNS, resets Winsock, TCP/IP and the WinHTTP proxy. Restart Windows afterwards.",
                "DNS'i temizler; Winsock, TCP/IP ve WinHTTP proxy'yi sıfırlar. Sonra Windows'u yeniden başlatın.",
                "刷新 DNS，重置 Winsock、TCP/IP 和 WinHTTP 代理。完成后请重启。",
                "ipconfig /flushdns · netsh winsock/int ip/winhttp reset",
                delegate(Action<string> log, Func<bool> c)
                {
                    Tool("ipconfig.exe", "/flushdns", log, c, 60000);
                    int a = Tool("netsh.exe", "winsock reset", log, c, 120000);
                    Tool("netsh.exe", "int ip reset", log, c, 120000);
                    Tool("netsh.exe", "winhttp reset proxy", log, c, 60000);
                    return a == 0;
                }));

            list.Add(MakeRepair("wu_reset", true,
                "Reset Windows Update Components", "Windows Update Bileşenlerini Sıfırla", "重置 Windows 更新组件",
                "Stops update services, renames SoftwareDistribution & catroot2, re-registers update DLLs, removes BITS jobs and WSUS ids, then restarts everything.",
                "Güncelleme servislerini durdurur, SoftwareDistribution ve catroot2'yi yeniden adlandırır, DLL'leri kaydeder, BITS işlerini ve WSUS kimliklerini siler, her şeyi yeniden başlatır.",
                "停止更新服务，重命名 SoftwareDistribution 与 catroot2，重新注册 DLL，清除 BITS 任务与 WSUS ID，然后重启服务。",
                "full Windows Update reset",
                ResetWindowsUpdate));

            list.Add(MakeRepair("temp_cleanup", false,
                "Clean Temporary Files", "Geçici Dosyaları Temizle", "清理临时文件",
                "Deletes files in %TEMP% (and C:\\Windows\\Temp as admin) that are not in use.",
                "%TEMP% (ve yönetici olarak C:\\Windows\\Temp) içindeki kullanılmayan dosyaları siler.",
                "删除 %TEMP%（管理员时还包括 C:\\Windows\\Temp）中未被占用的文件。",
                "%TEMP%, %WINDIR%\\Temp",
                delegate(Action<string> log, Func<bool> c)
                {
                    long freed = CleanFolder(Path.GetTempPath(), c);
                    if (WinNative.IsAdministrator()) freed += CleanFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), c);
                    if (log != null) log("Freed " + (freed / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB (files in use were skipped).");
                    return true;
                }));

            list.Add(MakeRepair("disk_cleanup", true,
                "Disk Cleanup + Component Store Cleanup", "Disk Temizleme + Bileşen Deposu Temizliği", "磁盘清理 + 组件存储清理",
                "Silent Disk Cleanup of system caches and logs + DISM StartComponentCleanup. Downloads, Recycle Bin and Windows.old are never touched.",
                "Sistem önbellekleri ve günlükleri için sessiz Disk Temizleme + DISM StartComponentCleanup. İndirilenler, Geri Dönüşüm Kutusu ve Windows.old'a dokunulmaz.",
                "静默清理系统缓存与日志 + DISM StartComponentCleanup，绝不触碰“下载”文件夹、回收站和 Windows.old。",
                "cleanmgr /sagerun (system caches & logs) · DISM /StartComponentCleanup",
                delegate(Action<string> log, Func<bool> c)
                {
                    CleanupOutcome cm = DiskCleanupSafeCategories(log, c);
                    if (Cancelled(c)) return false;
                    int rc = Tool("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup", log, c, 3600000);
                    bool dismOk = rc == 0 || rc == 3010;
                    // a Disk Cleanup that had to be closed is reported as a failure, after the component store was still cleaned
                    return dismOk && (cm == CleanupOutcome.Finished || cm == CleanupOutcome.NothingSelected);
                }));

            list.Add(MakeRepair("ntp_sync", true,
                "Sync System Clock (NTP)", "Sistem Saatini Eşitle (NTP)", "同步系统时间 (NTP)",
                "Starts Windows Time and forces a resync; adds pool.ntp.org as a fallback only if the sync fails.",
                "Windows Saat hizmetini başlatır ve eşitlemeyi zorlar; yalnızca başarısız olursa yedek olarak pool.ntp.org ekler.",
                "启动 Windows 时间服务并强制同步；仅在失败时添加 pool.ntp.org 作为备用。",
                "w32tm /resync /force",
                delegate(Action<string> log, Func<bool> c)
                {
                    bool d;
                    if (ServiceCtl.GetStart("W32Time", out d) == 4) ServiceCtl.SetStart("W32Time", 3, false);
                    ServiceCtl.StartSvc("W32Time", 15000);
                    int rc = Tool("w32tm.exe", "/resync /force", log, c, 120000);
                    if (rc == 0) return true;
                    if (log != null) log("Resync failed — adding pool.ntp.org as a fallback time server...");
                    Tool("w32tm.exe", "/config /update /manualpeerlist:\"time.windows.com,0x9 pool.ntp.org,0x8\" /syncfromflags:MANUAL", log, c, 60000);
                    ServiceCtl.Stop("W32Time", 15000);
                    ServiceCtl.StartSvc("W32Time", 15000);
                    return Tool("w32tm.exe", "/resync /force", log, c, 120000) == 0;
                }));

            list.Add(MakeRepair("winget_repair", true,
                "Install / Repair WinGet", "WinGet'i Kur / Onar", "安装/修复 WinGet",
                "Re-registers App Installer; if WinGet is missing, installs it with Microsoft.WinGet.Client (Repair-WinGetPackageManager).",
                "Uygulama Yükleyici'yi yeniden kaydeder; WinGet yoksa Microsoft.WinGet.Client ile kurar (Repair-WinGetPackageManager).",
                "重新注册应用安装程序；若缺少 WinGet，则通过 Microsoft.WinGet.Client 安装。",
                "Add-AppxPackage -RegisterByFamilyName · Repair-WinGetPackageManager",
                delegate(Action<string> log, Func<bool> c)
                {
                    WinNative.RunPowerShellEncoded("Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe -ErrorAction SilentlyContinue", log, c, 300000);
                    string v;
                    if (!WingetEngine.IsWingetAvailable(out v) && !Cancelled(c)) WingetEngine.BootstrapWinget(log, c);
                    if (!WingetEngine.IsWingetAvailable(out v)) return false;
                    Tool("winget.exe", "source reset --force" + (WingetEngine.CommonArgs(false).Contains("disable-interactivity") ? " --disable-interactivity" : ""), log, c, 300000);
                    Tool("winget.exe", "source update", log, c, 300000);
                    if (log != null) log("WinGet " + v);
                    return true;
                }));

            list.Add(MakeRepair("choco_install", true,
                "Install Chocolatey", "Chocolatey'yi Kur", "安装 Chocolatey",
                "Installs the Chocolatey package manager with its official script (alternative to WinGet on the Apps tab).",
                "Chocolatey paket yöneticisini resmi betiğiyle kurar (Uygulamalar sekmesinde WinGet'e alternatif).",
                "使用官方脚本安装 Chocolatey 包管理器（应用页可替代 WinGet）。",
                "community.chocolatey.org/install.ps1",
                delegate(Action<string> log, Func<bool> c) { return WingetEngine.InstallChocolatey(log, c); }));

            list.Add(MakeRepair("autologon", true,
                "Set Up AutoLogon (Sysinternals)", "Otomatik Oturum Açmayı Ayarla (Sysinternals)", "设置自动登录（Sysinternals）",
                "Downloads Microsoft's Sysinternals Autologon, checks its Microsoft signature, then opens it to sign in without a password.",
                "Microsoft Sysinternals Autologon'u indirir, Microsoft imzasını doğrular ve parolasız oturum açmayı ayarlamak için açar.",
                "下载微软 Sysinternals Autologon，校验微软签名后打开，用于设置免密码自动登录。",
                "live.sysinternals.com/Autologon.exe",
                delegate(Action<string> log, Func<bool> c) { return AutoLogonTool.Run(log, c); }));

            list.Add(MakeRepair("restart_explorer", false,
                "Restart Windows Explorer", "Windows Gezgini'ni Yeniden Başlat", "重启 Windows 资源管理器",
                "Restarts the taskbar and desktop so UI changes take effect.",
                "Arayüz değişikliklerinin görünmesi için görev çubuğunu ve masaüstünü yeniden başlatır.",
                "重启任务栏与桌面，使界面修改生效。",
                "explorer.exe",
                delegate(Action<string> log, Func<bool> c) { WinNative.RestartExplorerSafely(log); return true; }));

            return list;
        }

        private const string VolumeCaches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
        private const string SageFlag = "StateFlags0099";

        /// <summary>Disk Cleanup categories that only hold system caches, logs and leftovers Windows rebuilds or no longer needs.
        /// Only these are selected; a category not listed here (including ones other programs register) is never run.</summary>
        internal static readonly string[] SafeCleanupCategories = new string[]
        {
            "Active Setup Temp Folders", "BranchCache", "Content Indexer Cleaner", "D3D Shader Cache", "Delivery Optimization Files",
            "Diagnostic Data Viewer database files", "Downloaded Program Files", "Feedback Hub Archive log files", "GameNewsFiles",
            "GameStatisticsFiles", "GameUpdateFiles", "Internet Cache Files", "Memory Dump Files", "Offline Pages Files", "Old ChkDsk Files",
            "RetailDemo Offline Content", "Service Pack Cleanup", "Setup Log Files", "System error memory dump files",
            "System error minidump files", "Temporary Files", "Temporary Setup Files", "Temporary Sync Files", "Thumbnail Cache",
            "Update Cleanup", "Upgrade Discarded Files", "Windows Defender", "Windows Error Reporting Archive Files",
            "Windows Error Reporting Files", "Windows Error Reporting Queue Files", "Windows Error Reporting System Archive Files",
            "Windows Error Reporting System Queue Files", "Windows Error Reporting Temp Files", "Windows Reset Log Files",
            "Windows Upgrade Log Files"
        };

        /// <summary>Categories that hold the user's files or what Windows needs to roll back, reset or reinstall drivers.</summary>
        internal static readonly string[] ProtectedCleanupCategories = new string[]
        {
            "DownloadsFolder", "Recycle Bin", "User file versions", "Previous Installations", "Windows ESD installation files",
            "Device Driver Packages", "Language Pack"
        };

        internal static bool IsSafeCleanupCategory(string key)
        {
            foreach (string s in SafeCleanupCategories) if (string.Equals(s, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Runs Disk Cleanup silently (cleanmgr /sagerun:99, no final dialog to dismiss, unlike /VERYLOWDISK) for the
        /// SafeCleanupCategories only. Profile 99 is cleared on every other category first, so an earlier /sageset:99 cannot add
        /// Downloads or the Recycle Bin. Every StateFlags0099 value touched is restored exactly afterwards.</summary>
        internal enum CleanupOutcome { Finished, NothingSelected, Stalled, TimedOut, Cancelled, Failed }

        /// <summary>The result of the last Disk Cleanup run (tests read it).</summary>
        internal static CleanupOutcome LastCleanupOutcome = CleanupOutcome.Finished;

        /// <summary>How long cleanmgr, DismHost and TiWorker may show no activity at all before Disk Cleanup counts as hung.</summary>
        internal static int CleanupStallMs = 240000;

        internal static CleanupOutcome DiskCleanupSafeCategories(Action<string> log, Func<bool> c)
        {
            CleanupOutcome outcome = DiskCleanupRun(log, c);
            LastCleanupOutcome = outcome;
            return outcome;
        }

        /// <summary>One look at Disk Cleanup's processes (cleanmgr, and DismHost / TiWorker, which do the "Windows Update Cleanup"
        /// work): which ones run, their CPU time and cleanmgr's file operations.</summary>
        internal sealed class CleanupSample
        {
            public string Pids = "";
            public long CpuTicks;
            public long IoOps;
        }

        internal static CleanupSample SampleCleanup()
        {
            CleanupSample s = new CleanupSample();
            List<int> pids = new List<int>();
            foreach (string name in new string[] { "cleanmgr", "DismHost", "TiWorker" })
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        pids.Add(p.Id);
                        s.CpuTicks += p.TotalProcessorTime.Ticks;
                        if (name == "cleanmgr")
                        {
                            WinNative.IoCounters io;
                            if (WinNative.GetProcessIoCounters(p.Handle, out io)) s.IoOps += (long)(io.ReadOperationCount + io.WriteOperationCount + io.OtherOperationCount);
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            pids.Sort();
            List<string> ids = new List<string>();
            foreach (int id in pids) ids.Add(id.ToString(CultureInfo.InvariantCulture));
            s.Pids = string.Join(",", ids.ToArray());
            return s;
        }

        /// <summary>True when Disk Cleanup did no measurable work between two looks ms apart: the same processes, under 1 % of one
        /// CPU core and under one file operation per second. A dialog nobody can answer or an idle servicing worker stays below
        /// that; scanning, deleting or component clean-up is far above it.</summary>
        internal static bool CleanupIdle(CleanupSample a, CleanupSample b, long ms)
        {
            if (a == null || b == null || ms <= 0 || a.Pids != b.Pids) return false;
            long cpuMs = (b.CpuTicks - a.CpuTicks) / TimeSpan.TicksPerMillisecond;
            long io = b.IoOps - a.IoOps;
            return cpuMs * 100 < ms && io * 1000 < ms;
        }

        /// <summary>Hang check for one Disk Cleanup run: call it often; it looks every 5 s and returns true once the whole last
        /// CleanupStallMs was idle (see CleanupIdle).</summary>
        internal static Func<bool> CleanupStallWatch()
        {
            List<KeyValuePair<long, CleanupSample>> samples = new List<KeyValuePair<long, CleanupSample>>();
            Stopwatch clock = Stopwatch.StartNew();
            long lastLook = 0, pidsChanged = 0;
            samples.Add(new KeyValuePair<long, CleanupSample>(0, SampleCleanup()));
            return delegate
            {
                long t = clock.ElapsedMilliseconds;
                if (t - lastLook < 5000) return false;
                lastLook = t;
                CleanupSample now = SampleCleanup();
                if (now.Pids != samples[samples.Count - 1].Value.Pids) pidsChanged = t;
                samples.Add(new KeyValuePair<long, CleanupSample>(t, now));
                while (samples.Count > 2 && t - samples[1].Key >= CleanupStallMs) samples.RemoveAt(0); // one baseline older than the window
                KeyValuePair<long, CleanupSample> b = samples[0];
                if (t - b.Key < CleanupStallMs || t - pidsChanged < CleanupStallMs) return false;
                return CleanupIdle(b.Value, now, t - b.Key);
            };
        }

        /// <summary>Closes the Disk Cleanup windows this run opened (never one the user started before).</summary>
        private static void CloseCleanupWindows(DateTime runStart)
        {
            foreach (Process p in Process.GetProcessesByName("cleanmgr"))
            {
                try { if (p.StartTime >= runStart) p.Kill(); } catch { }
                finally { p.Dispose(); }
            }
        }

        private static CleanupOutcome DiskCleanupRun(Action<string> log, Func<bool> c)
        {
            Dictionary<string, string> previous = new Dictionary<string, string>();
            int selected = 0;
            try
            {
                using (RegistryKey root = RegRoot.Open(RegistryHive.LocalMachine))
                using (RegistryKey vc = root.OpenSubKey(VolumeCaches, false))
                {
                    if (vc != null)
                        foreach (string sub in vc.GetSubKeyNames())
                        {
                            string path = VolumeCaches + "\\" + sub;
                            RegistryValueKind k; object v;
                            bool had = RegRoot.TryRead(RegistryHive.LocalMachine, path, SageFlag, out k, out v);
                            bool safe = IsSafeCleanupCategory(sub);
                            if (!safe && !had) continue;
                            previous[path] = had ? RegRoot.Encode(true, k, v) : null;
                            RegRoot.Write(RegistryHive.LocalMachine, path, SageFlag, RegistryValueKind.DWord, safe ? 2 : 0);
                            if (safe) selected++;
                        }
                }
                if (log != null) log("Disk Cleanup: " + selected.ToString(CultureInfo.InvariantCulture) + " system cache and log categories selected (Downloads, Recycle Bin, file versions, Windows.old, reset files and old drivers are left alone).");
                if (selected == 0) return CleanupOutcome.NothingSelected;
                DateTime runStart = DateTime.Now.AddSeconds(-2);
                Func<bool> stalled = CleanupStallWatch();
                if (log != null) log("> cleanmgr.exe /sagerun:99");
                int rc = WinNative.RunProcessStreaming("cleanmgr.exe", "/sagerun:99", log, c, 3600000, stalled);
                if (rc == WinNative.ExitCancelled) { CloseCleanupWindows(runStart); return CleanupOutcome.Cancelled; }
                if (rc == WinNative.ExitStartFailed) return CleanupOutcome.Failed;
                if (rc == WinNative.ExitTimedOut)
                {
                    CloseCleanupWindows(runStart);
                    if (log != null) log("[WARN] Disk Cleanup did not finish within 60 minutes and was closed.");
                    return CleanupOutcome.TimedOut;
                }
                if (rc == WinNative.ExitStalled)
                {
                    CloseCleanupWindows(runStart);
                    if (log != null) log("[WARN] Disk Cleanup stopped responding (no activity for " + (CleanupStallMs / 60000).ToString(CultureInfo.InvariantCulture) + " minutes) and was closed. Nothing outside the selected system categories was touched.");
                    return CleanupOutcome.Stalled;
                }
                // cleanmgr can hand work to a second instance; wait until every instance has finished (same hang rule)
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalMinutes < 60 && !Cancelled(c))
                {
                    int n = 0;
                    foreach (Process p in Process.GetProcessesByName("cleanmgr"))
                    {
                        try { if (p.StartTime >= runStart) n++; } catch { }
                        finally { p.Dispose(); }
                    }
                    if (n == 0) return CleanupOutcome.Finished;
                    if (stalled())
                    {
                        CloseCleanupWindows(runStart);
                        if (log != null) log("[WARN] Disk Cleanup stopped responding (no activity for " + (CleanupStallMs / 60000).ToString(CultureInfo.InvariantCulture) + " minutes) and was closed.");
                        return CleanupOutcome.Stalled;
                    }
                    System.Threading.Thread.Sleep(1000);
                }
                CloseCleanupWindows(runStart);
                return Cancelled(c) ? CleanupOutcome.Cancelled : CleanupOutcome.TimedOut;
            }
            catch (Exception ex) { Log.Error("disk cleanup", ex); if (log != null) log("[WARN] Disk Cleanup: " + ex.Message); return CleanupOutcome.Failed; }
            finally
            {
                foreach (KeyValuePair<string, string> kv in previous)
                {
                    RegistryValueKind k; object v;
                    if (kv.Value != null && RegRoot.Decode(kv.Value, out k, out v)) RegRoot.Write(RegistryHive.LocalMachine, kv.Key, SageFlag, k, v);
                    else RegRoot.Delete(RegistryHive.LocalMachine, kv.Key, SageFlag);
                }
            }
        }

        internal static long CleanFolder(string dir, Func<bool> cancel)
        {
            long freed = 0;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (Cancelled(cancel)) return freed;
                    try { long len = new FileInfo(f).Length; File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); freed += len; } catch { }
                }
                foreach (string d in Directory.GetDirectories(dir))
                {
                    if (Cancelled(cancel)) return freed;
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) { Directory.Delete(d, false); continue; }
                        freed += CleanFolder(d, cancel);
                        Directory.Delete(d, false);
                    }
                    catch { }
                }
            }
            catch { }
            return freed;
        }

        private static bool ResetWindowsUpdate(Action<string> log, Func<bool> cancel)
        {
            string[] svcs = { "BITS", "wuauserv", "appidsvc", "cryptsvc" };
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            bool ok = true;
            try
            {
                foreach (string s in svcs) { if (log != null) log("Stopping " + s + "..."); ServiceCtl.Stop(s, 30000); }
                string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                try
                {
                    string q = Path.Combine(pd, @"Microsoft\Network\Downloader");
                    if (Directory.Exists(q)) foreach (string f in Directory.GetFiles(q, "qmgr*.dat")) { try { File.Delete(f); } catch { } }
                }
                catch { }
                string stamp = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                string[] dirs = { Path.Combine(win, "SoftwareDistribution"), Path.Combine(win, @"System32\catroot2") };
                foreach (string d in dirs)
                {
                    try
                    {
                        if (Directory.Exists(d)) { Directory.Move(d, d + ".bak-" + stamp); if (log != null) log("Renamed " + d + " -> " + d + ".bak-" + stamp); }
                    }
                    catch (Exception ex) { ok = false; if (log != null) log("[WARN] " + d + ": " + ex.Message); }
                }
                string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
                string[] dlls = { "atl.dll", "urlmon.dll", "mshtml.dll", "shdocvw.dll", "browseui.dll", "jscript.dll", "vbscript.dll", "scrrun.dll", "msxml3.dll", "msxml6.dll",
                                  "actxprxy.dll", "softpub.dll", "wintrust.dll", "dssenh.dll", "rsaenh.dll", "cryptdlg.dll", "oleaut32.dll", "ole32.dll", "shell32.dll",
                                  "wuapi.dll", "wuaueng.dll", "wups.dll", "wups2.dll", "qmgr.dll", "wudriver.dll" };
                if (log != null) log("Re-registering update DLLs...");
                foreach (string dll in dlls)
                {
                    if (Cancelled(cancel)) break;
                    if (File.Exists(Path.Combine(sys, dll))) WinNative.RunProcessStreaming("regsvr32.exe", "/s " + dll, null, null, 60000);
                }
                RegHelper.DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate", "AccountDomainSid");
                RegHelper.DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate", "PingID");
                RegHelper.DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate", "SusClientId");
                RegHelper.DeleteValueSafe(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate", "SusClientIdValidation");
                Tool("netsh.exe", "winsock reset", log, null, 120000);
                Tool("netsh.exe", "winhttp reset proxy", log, null, 60000);
                WinNative.RunPowerShellEncoded("Get-BitsTransfer -AllUsers -ErrorAction SilentlyContinue | Remove-BitsTransfer -ErrorAction SilentlyContinue", log, null, 120000);
            }
            catch (Exception ex) { ok = false; Log.Error("wu reset", ex); if (log != null) log("[ERROR] " + ex.Message); }
            finally
            {
                if (log != null) log("Starting update services again...");
                for (int i = svcs.Length - 1; i >= 0; i--)
                {
                    bool d; int st = ServiceCtl.GetStart(svcs[i], out d);
                    if (st != 4) ServiceCtl.StartSvc(svcs[i], 30000);
                }
            }
            if (!Cancelled(cancel)) Tool("usoclient.exe", "StartScan", log, null, 60000);
            if (log != null) log("Restart Windows to complete the reset.");
            return ok;
        }

        private static RepairActionItem MakeRepair(string id, bool reqAdmin, string nEn, string nTr, string nZh, string dEn, string dTr, string dZh,
            string hint, Func<Action<string>, Func<bool>, bool> run)
        {
            RepairActionItem item = new RepairActionItem();
            item.Id = id; item.RequiresAdmin = reqAdmin;
            item.NameEn = nEn; item.NameTr = nTr; item.NameZh = nZh;
            item.DescEn = dEn; item.DescTr = dTr; item.DescZh = dZh;
            item.CommandHint = hint; item.Run = run;
            return item;
        }

        // ==================== CONTROL PANEL / LEGACY SHORTCUTS ====================

        public static List<ControlPanelShortcut> BuildLegacyShortcuts()
        {
            List<ControlPanelShortcut> l = new List<ControlPanelShortcut>();
            l.Add(new ControlPanelShortcut("Control Panel", "Denetim Masası", "控制面板", "control.exe", ""));
            l.Add(new ControlPanelShortcut("Programs & Features", "Programlar ve Özellikler", "程序和功能", "control.exe", "appwiz.cpl"));
            l.Add(new ControlPanelShortcut("Optional Features", "İsteğe Bağlı Özellikler", "Windows 功能", "optionalfeatures.exe", ""));
            l.Add(new ControlPanelShortcut("Network Connections", "Ağ Bağlantıları", "网络连接", "control.exe", "ncpa.cpl"));
            l.Add(new ControlPanelShortcut("Sound", "Ses", "声音", "control.exe", "mmsys.cpl"));
            l.Add(new ControlPanelShortcut("Power Options", "Güç Seçenekleri", "电源选项", "control.exe", "powercfg.cpl"));
            l.Add(new ControlPanelShortcut("System Properties", "Sistem Özellikleri", "系统属性", "control.exe", "sysdm.cpl"));
            l.Add(new ControlPanelShortcut("Region", "Bölge", "区域", "control.exe", "intl.cpl"));
            l.Add(new ControlPanelShortcut("Date & Time", "Tarih ve Saat", "日期和时间", "control.exe", "timedate.cpl"));
            l.Add(new ControlPanelShortcut("Mouse", "Fare", "鼠标", "control.exe", "main.cpl"));
            l.Add(new ControlPanelShortcut("Printers", "Yazıcılar", "打印机", "explorer.exe", "shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}"));
            l.Add(new ControlPanelShortcut("User Accounts (netplwiz)", "Kullanıcı Hesapları (netplwiz)", "用户帐户 (netplwiz)", "netplwiz.exe", ""));
            l.Add(new ControlPanelShortcut("Security & Maintenance", "Güvenlik ve Bakım", "安全和维护", "control.exe", "wscui.cpl"));
            l.Add(new ControlPanelShortcut("Windows Firewall", "Windows Güvenlik Duvarı", "防火墙", "control.exe", "firewall.cpl"));
            l.Add(new ControlPanelShortcut("Device Manager", "Aygıt Yöneticisi", "设备管理器", "mmc.exe", "devmgmt.msc"));
            l.Add(new ControlPanelShortcut("Disk Management", "Disk Yönetimi", "磁盘管理", "mmc.exe", "diskmgmt.msc"));
            l.Add(new ControlPanelShortcut("Services", "Hizmetler", "服务", "mmc.exe", "services.msc"));
            l.Add(new ControlPanelShortcut("Computer Management", "Bilgisayar Yönetimi", "计算机管理", "mmc.exe", "compmgmt.msc"));
            l.Add(new ControlPanelShortcut("Event Viewer", "Olay Görüntüleyicisi", "事件查看器", "mmc.exe", "eventvwr.msc"));
            l.Add(new ControlPanelShortcut("Task Scheduler", "Görev Zamanlayıcı", "任务计划程序", "mmc.exe", "taskschd.msc"));
            l.Add(new ControlPanelShortcut("Resource Monitor", "Kaynak İzleyicisi", "资源监视器", "resmon.exe", ""));
            l.Add(new ControlPanelShortcut("Registry Editor", "Kayıt Defteri Düzenleyicisi", "注册表编辑器", "regedit.exe", ""));
            l.Add(new ControlPanelShortcut("Startup Apps", "Başlangıç Uygulamaları", "启动应用", "ms-settings:startupapps", ""));
            l.Add(new ControlPanelShortcut("Windows Update", "Windows Update", "Windows 更新", "ms-settings:windowsupdate", ""));
            l.Add(new ControlPanelShortcut("System Restore", "Sistem Geri Yükleme", "系统还原", "rstrui.exe", ""));
            return l;
        }

        public static bool LaunchShortcut(ControlPanelShortcut s)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = s.Target;
                if (!string.IsNullOrEmpty(s.Args)) psi.Arguments = s.Args;
                psi.UseShellExecute = true;
                using (Process.Start(psi)) { }
                return true;
            }
            catch (Exception ex) { Log.Error("shortcut " + s.NameEn, ex); return false; }
        }

        // ==================== WINDOWS FEATURES ====================

        internal static int Dism(string args, Action<string> log, Func<bool> cancel)
        {
            return Tool("dism.exe", "/English /Online " + args + " /NoRestart", log, cancel, 3600000);
        }

        private static bool DismOk(int rc) { return rc == 0 || rc == 3010; }

        private static bool EnableFeatures(Action<string> log, Func<bool> c, bool all, params string[] names)
        {
            bool ok = true;
            foreach (string n in names)
            {
                if (Cancelled(c)) return false;
                ok &= DismOk(Dism("/Enable-Feature /FeatureName:" + n + (all ? " /All" : ""), log, c));
            }
            return ok;
        }

        private static bool DisableFeatures(Action<string> log, Func<bool> c, params string[] names)
        {
            bool ok = true;
            foreach (string n in names)
            {
                if (Cancelled(c)) return false;
                int rc = Dism("/Disable-Feature /FeatureName:" + n, log, c);
                ok &= DismOk(rc);
            }
            return ok;
        }

        public static List<WinFeatureItem> BuildWindowsFeatures()
        {
            List<WinFeatureItem> l = new List<WinFeatureItem>();

            l.Add(MakeFeature("feat_netfx", ".NET Framework 3.5 & 4.8 Advanced", ".NET Framework 3.5 ve 4.8 Gelişmiş", ".NET Framework 3.5 与 4.8 高级服务",
                "Installs .NET 2.0/3.0/3.5 (needed by older apps & games) and .NET 4.8 advanced services.",
                ".NET 2.0/3.0/3.5'i (eski uygulama ve oyunlar için) ve .NET 4.8 gelişmiş hizmetlerini kurar.",
                "安装 .NET 2.0/3.0/3.5（旧软件与游戏需要）及 .NET 4.8 高级服务。",
                "NetFx3 · NetFx4-AdvSrvs", new string[] { "NetFx3", "NetFx4-AdvSrvs" },
                delegate(Action<string> log, Func<bool> c) { return EnableFeatures(log, c, true, "NetFx3", "NetFx4-AdvSrvs"); },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "NetFx3"); }));

            l.Add(MakeFeature("feat_hyperv", "Hyper-V", "Hyper-V", "Hyper-V",
                "Microsoft's hypervisor and Hyper-V Manager (Pro/Enterprise/Education).",
                "Microsoft hipervizörü ve Hyper-V Yöneticisi (Pro/Enterprise/Education).",
                "微软虚拟机平台与 Hyper-V 管理器（专业版/企业版/教育版）。",
                "Microsoft-Hyper-V-All", new string[] { "Microsoft-Hyper-V-All" },
                delegate(Action<string> log, Func<bool> c) { return EnableFeatures(log, c, true, "Microsoft-Hyper-V-All"); },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "Microsoft-Hyper-V-All"); }));

            l.Add(MakeFeature("feat_wsl", "WSL (Windows Subsystem for Linux)", "WSL (Linux için Windows Alt Sistemi)", "WSL（适用于 Linux 的 Windows 子系统）",
                "Enables WSL and the Virtual Machine Platform. Then run 'wsl --install' to add a distro.",
                "WSL ve Sanal Makine Platformunu açar. Ardından dağıtım için 'wsl --install' çalıştırın.",
                "启用 WSL 与虚拟机平台，之后运行 'wsl --install' 安装发行版。",
                "Microsoft-Windows-Subsystem-Linux · VirtualMachinePlatform", new string[] { "Microsoft-Windows-Subsystem-Linux", "VirtualMachinePlatform" },
                delegate(Action<string> log, Func<bool> c) { return EnableFeatures(log, c, true, "Microsoft-Windows-Subsystem-Linux", "VirtualMachinePlatform"); },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "Microsoft-Windows-Subsystem-Linux"); }));

            l.Add(MakeFeature("feat_sandbox", "Windows Sandbox", "Windows Sandbox (Korumalı Alan)", "Windows 沙盒",
                "A disposable, isolated Windows desktop for testing untrusted files (Pro/Enterprise/Education).",
                "Güvenilmeyen dosyaları test etmek için tek kullanımlık, yalıtılmış Windows masaüstü (Pro/Enterprise/Education).",
                "一次性隔离桌面，用于测试不可信文件（专业版/企业版/教育版）。",
                "Containers-DisposableClientVM", new string[] { "Containers-DisposableClientVM" },
                delegate(Action<string> log, Func<bool> c) { return EnableFeatures(log, c, true, "Containers-DisposableClientVM"); },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "Containers-DisposableClientVM"); }));

            l.Add(MakeFeature("feat_legacy_media", "Legacy Media (WMP, DirectPlay)", "Eski Medya (WMP, DirectPlay)", "旧版媒体组件（WMP、DirectPlay）",
                "Windows Media Player (legacy), Media Playback, DirectPlay and Legacy Components for old games.",
                "Eski oyunlar için Windows Media Player (eski), Medya Oynatma, DirectPlay ve Eski Bileşenler.",
                "旧版 Windows Media Player、媒体播放、DirectPlay 与旧版组件（老游戏需要）。",
                "WindowsMediaPlayer · MediaPlayback · DirectPlay · LegacyComponents", new string[] { "WindowsMediaPlayer", "MediaPlayback", "DirectPlay", "LegacyComponents" },
                delegate(Action<string> log, Func<bool> c) { return EnableFeatures(log, c, true, "LegacyComponents", "DirectPlay", "MediaPlayback", "WindowsMediaPlayer"); },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "WindowsMediaPlayer", "DirectPlay"); }));

            l.Add(MakeFeature("feat_nfs", "NFS Client (Network File System)", "NFS İstemcisi (Ağ Dosya Sistemi)", "NFS 客户端（网络文件系统）",
                "Mount Linux/NAS NFS shares. Also sets the default anonymous UID/GID to 0 like WinUtil.",
                "Linux/NAS NFS paylaşımlarını bağlayın. WinUtil gibi varsayılan anonim UID/GID'yi 0 yapar.",
                "挂载 Linux/NAS 的 NFS 共享，并与 WinUtil 一样将匿名 UID/GID 设为 0。",
                "ServicesForNFS-ClientOnly · ClientForNFS-Infrastructure · NFS-Administration",
                new string[] { "ServicesForNFS-ClientOnly", "ClientForNFS-Infrastructure", "NFS-Administration" },
                delegate(Action<string> log, Func<bool> c)
                {
                    bool ok = EnableFeatures(log, c, true, "ServicesForNFS-ClientOnly", "ClientForNFS-Infrastructure", "NFS-Administration");
                    if (ok)
                    {
                        RegHelper.WriteDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\ClientForNFS\CurrentVersion\Default", "AnonymousUid", 0);
                        RegHelper.WriteDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\ClientForNFS\CurrentVersion\Default", "AnonymousGid", 0);
                        string nfsadmin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nfsadmin.exe");
                        if (File.Exists(nfsadmin))
                        {
                            Tool(nfsadmin, "client stop", log, c, 60000);
                            Tool(nfsadmin, "client start", log, c, 60000);
                            Tool(nfsadmin, "client localhost config fileaccess=755 SecFlavors=+sys -krb5 -krb5i", log, c, 60000);
                        }
                    }
                    return ok;
                },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "ServicesForNFS-ClientOnly", "ClientForNFS-Infrastructure", "NFS-Administration"); }));

            WinFeatureItem ssh = MakeFeature("feat_openssh", "OpenSSH Server", "OpenSSH Sunucusu", "OpenSSH 服务器",
                "Installs the OpenSSH Server capability, starts sshd automatically and opens TCP 22 in the firewall.",
                "OpenSSH Sunucusu bileşenini kurar, sshd'yi otomatik başlatır ve güvenlik duvarında TCP 22'yi açar.",
                "安装 OpenSSH 服务器，自动启动 sshd，并在防火墙放行 TCP 22。",
                "OpenSSH.Server capability · sshd · firewall TCP 22", new string[0],
                delegate(Action<string> log, Func<bool> c)
                {
                    int rc = WinNative.RunPowerShellEncoded(
                        "$cap = Get-WindowsCapability -Online | Where-Object Name -like 'OpenSSH.Server*' | Select-Object -First 1; " +
                        "if ($cap -and $cap.State -ne 'Installed') { Add-WindowsCapability -Online -Name $cap.Name -ErrorAction Stop | Out-Null }; " +
                        "Set-Service -Name sshd -StartupType Automatic; Start-Service sshd; " +
                        "if (Get-Service ssh-agent -ErrorAction SilentlyContinue) { Set-Service -Name ssh-agent -StartupType Automatic; Start-Service ssh-agent -ErrorAction SilentlyContinue }; " +
                        "if (-not (Get-NetFirewallRule -Name sshd -ErrorAction SilentlyContinue)) { New-NetFirewallRule -Name sshd -DisplayName 'OpenSSH Server (sshd)' -Enabled True -Direction Inbound -Protocol TCP -Action Allow -LocalPort 22 | Out-Null }; " +
                        "if ((Get-Service sshd).Status -eq 'Running') { Write-Output 'sshd running'; exit 0 } else { exit 2 }", log, c, 1800000);
                    return rc == 0;
                },
                delegate(Action<string> log, Func<bool> c)
                {
                    int rc = WinNative.RunPowerShellEncoded(
                        "Stop-Service sshd -ErrorAction SilentlyContinue; Remove-NetFirewallRule -Name sshd -ErrorAction SilentlyContinue; " +
                        "$cap = Get-WindowsCapability -Online | Where-Object Name -like 'OpenSSH.Server*' | Select-Object -First 1; " +
                        "if ($cap -and $cap.State -eq 'Installed') { Remove-WindowsCapability -Online -Name $cap.Name -ErrorAction Stop | Out-Null }; exit 0", log, c, 1800000);
                    return rc == 0;
                });
            ssh.CustomState = delegate { return ServiceCtl.Exists("sshd") ? FeatureState.Enabled : FeatureState.Disabled; };
            l.Add(ssh);

            WinFeatureItem regBackup = MakeFeature("feat_reg_backup", "Daily Registry Backup", "Günlük Kayıt Defteri Yedeği", "每日注册表备份",
                "Re-enables Windows' periodic registry backup (RegBack) and runs it daily at 00:30.",
                "Windows'un dönemsel kayıt defteri yedeğini (RegBack) yeniden açar ve her gün 00:30'da çalıştırır.",
                "重新启用 Windows 注册表定期备份（RegBack），每天 00:30 运行。",
                "EnablePeriodicBackup=1 · task AutoRegBackup", new string[0],
                delegate(Action<string> log, Func<bool> c)
                {
                    bool ok = RegHelper.WriteDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Configuration Manager", "EnablePeriodicBackup", 1);
                    ok &= RegHelper.WriteDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Configuration Manager", "BackupCount", 2);
                    int rc = Tool("schtasks.exe", "/Create /F /TN \"WinForge\\AutoRegBackup\" /SC DAILY /ST 00:30 /RU SYSTEM /RL HIGHEST /TR \"schtasks.exe /Run /I /TN \\\"\\Microsoft\\Windows\\Registry\\RegIdleBackup\\\"\"", log, c, 60000);
                    return ok && rc == 0;
                },
                delegate(Action<string> log, Func<bool> c)
                {
                    RegHelper.DeleteValueSafe(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Configuration Manager", "EnablePeriodicBackup");
                    RegHelper.DeleteValueSafe(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Configuration Manager", "BackupCount");
                    Tool("schtasks.exe", "/Delete /F /TN \"WinForge\\AutoRegBackup\"", log, c, 60000);
                    return true;
                });
            regBackup.RebootRequired = false;
            regBackup.CustomState = delegate
            {
                return RegHelper.ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Configuration Manager", "EnablePeriodicBackup", 0) == 1 &&
                       TaskCtl.GetState(@"\WinForge\AutoRegBackup") >= 0 ? FeatureState.Enabled : FeatureState.Disabled;
            };
            l.Add(regBackup);

            WinFeatureItem f8 = MakeFeature("feat_f8boot", "Legacy F8 Boot Menu", "Klasik F8 Önyükleme Menüsü", "传统 F8 启动菜单",
                "Press F8 at boot for Safe Mode (Disable restores the standard boot menu).",
                "Açılışta F8 ile Güvenli Mod (Kapat standart önyükleme menüsüne döner).",
                "开机按 F8 进入安全模式（关闭即恢复标准启动菜单）。",
                "bcdedit /set {current} bootmenupolicy Legacy", new string[0],
                delegate(Action<string> log, Func<bool> c) { return Tool("bcdedit.exe", "/set {current} bootmenupolicy Legacy", log, c, 60000) == 0; },
                delegate(Action<string> log, Func<bool> c) { return Tool("bcdedit.exe", "/set {current} bootmenupolicy Standard", log, c, 60000) == 0; });
            f8.CustomState = BootMenuState;
            l.Add(f8);

            WinFeatureItem recall = MakeFeature("feat_recall", "Recall (Copilot+ PCs)", "Recall (Copilot+ PC'ler)", "Recall（Copilot+ 电脑）",
                "Removes or restores the Recall optional component (only present on Copilot+ PCs).",
                "Recall isteğe bağlı bileşenini kaldırır veya geri yükler (yalnızca Copilot+ PC'lerde bulunur).",
                "移除或恢复 Recall 可选组件（仅 Copilot+ 电脑提供）。",
                "Recall", new string[] { "Recall" },
                delegate(Action<string> log, Func<bool> c) { return EnableFeatures(log, c, false, "Recall"); },
                delegate(Action<string> log, Func<bool> c) { return DisableFeatures(log, c, "Recall"); });
            l.Add(recall);

            return l;
        }

        private static FeatureState BootMenuState()
        {
            StringBuilder sb = new StringBuilder();
            int rc = WinNative.RunProcessStreaming("bcdedit.exe", "/enum {current}", delegate(string s) { sb.AppendLine(s); }, null, 30000);
            // Without admin rights bcdedit cannot open the store. With them, a failure means this PC or VM has no editable
            // boot entry (Windows Sandbox, some virtual machines), so the legacy menu cannot be set here at all.
            if (rc != 0) return WinNative.IsAdministrator() ? FeatureState.NotAvailable : FeatureState.Unknown;
            Match m = Regex.Match(sb.ToString(), @"bootmenupolicy\s+(\w+)", RegexOptions.IgnoreCase);
            return m.Success && m.Groups[1].Value.Equals("Legacy", StringComparison.OrdinalIgnoreCase) ? FeatureState.Enabled : FeatureState.Disabled;
        }

        /// <summary>CBS_E_STORE_CORRUPTION: Windows has no feature servicing store (Windows Sandbox, stripped images).</summary>
        internal const uint CbsNoStore = 0x800F0831;

        /// <summary>Parses "dism /Get-Features /Format:Table" into Win32_OptionalFeature InstallState codes (1 on, 2 off).</summary>
        internal static void ParseDismFeatureTable(string output, Dictionary<string, int> states)
        {
            foreach (string line in (output ?? "").Split('\n'))
            {
                Match m = Regex.Match(line, @"^\s*([A-Za-z0-9][\w\.\-]*)\s*\|\s*(Enabled|Disabled|Enable Pending|Disable Pending|Disabled with Payload Removed)\s*$", RegexOptions.IgnoreCase);
                if (m.Success) states[m.Groups[1].Value] = m.Groups[2].Value.StartsWith("Enable", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            }
        }

        private static void ReadDismFeatureTable(Dictionary<string, int> states, out bool noStore)
        {
            StringBuilder sb = new StringBuilder();
            int rc = WinNative.RunProcessStreaming("dism.exe", "/English /Online /Get-Features /Format:Table", delegate(string l) { lock (sb) sb.AppendLine(l); }, null, 180000);
            string o = sb.ToString();
            noStore = unchecked((uint)rc) == CbsNoStore || o.IndexOf("0x800f0831", StringComparison.OrdinalIgnoreCase) >= 0;
            if (rc == 0) ParseDismFeatureTable(o, states);
        }

        /// <summary>Reads all optional feature states in one WMI query (Win32_OptionalFeature, DISM as fallback) plus custom checks. Safe to call off the UI thread.</summary>
        public static void RefreshFeatureStates(List<WinFeatureItem> features)
        {
            Dictionary<string, int> states = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool noStore = false;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\cimv2", "SELECT Name, InstallState FROM Win32_OptionalFeature"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject o in col)
                    {
                        try { states[(string)o["Name"]] = Convert.ToInt32(o["InstallState"], CultureInfo.InvariantCulture); }
                        finally { o.Dispose(); }
                    }
                }
            }
            catch (COMException ex) { noStore = unchecked((uint)ex.ErrorCode) == CbsNoStore; Log.Error("feature states (WMI)", ex); }
            catch (Exception ex) { Log.Error("feature states (WMI)", ex); }
            // A broken WMI repository is common on otherwise healthy PCs: ask DISM (admin only) before giving up
            if (states.Count == 0 && !noStore && WinNative.IsAdministrator()) ReadDismFeatureTable(states, out noStore);
            if (noStore) Log.Write("[FEATURES] This Windows image has no optional-feature store (0x800F0831): features cannot be changed here.");

            foreach (WinFeatureItem f in features)
            {
                try
                {
                    if (f.CustomState != null) { f.State = f.CustomState(); continue; }
                    if (states.Count == 0 || f.DismFeatures.Length == 0) { f.State = noStore && f.DismFeatures.Length > 0 ? FeatureState.NotAvailable : FeatureState.Unknown; continue; }
                    int on = 0, present = 0;
                    foreach (string n in f.DismFeatures)
                    {
                        int st;
                        if (!states.TryGetValue(n, out st) || st == 3) continue; // 3 = absent
                        present++;
                        if (st == 1) on++;
                    }
                    f.State = present == 0 ? FeatureState.NotAvailable : on == 0 ? FeatureState.Disabled : on == present ? FeatureState.Enabled : FeatureState.Partial;
                }
                catch { f.State = FeatureState.Unknown; }
            }
        }

        private static WinFeatureItem MakeFeature(string id, string nEn, string nTr, string nZh, string dEn, string dTr, string dZh, string hint, string[] dismNames,
            Func<Action<string>, Func<bool>, bool> enable, Func<Action<string>, Func<bool>, bool> disable)
        {
            WinFeatureItem f = new WinFeatureItem();
            f.Id = id; f.NameEn = nEn; f.NameTr = nTr; f.NameZh = nZh;
            f.DescEn = dEn; f.DescTr = dTr; f.DescZh = dZh;
            f.FeatureHint = hint; f.DismFeatures = dismNames ?? new string[0];
            f.Enable = enable; f.Disable = disable;
            f.RebootRequired = dismNames != null && dismNames.Length > 0;
            return f;
        }
    }
}
