// End-to-end tests that really change Windows. Started only by TestMain inside Windows Sandbox.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinForge.Tests
{
    internal static class Integration
    {
        private const RegistryHive HKCU = RegistryHive.CurrentUser;
        private const RegistryHive HKLM = RegistryHive.LocalMachine;
        private static readonly Action<string> L = delegate(string s) { Log.Write("    " + s); };
        private static readonly HashSet<string> PreApplied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Stuck = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static HashSet<string> _only;

        private static void Step(string name, Action a)
        {
            if (_only != null && !_only.Contains(name)) return;
            Stopwatch sw = Stopwatch.StartNew();
            TestMain.G(name, a);
            TestMain.O("  [group " + name + " finished in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s]");
        }

        /// <summary>only: optional comma-separated group list (e.g. "cli,ui") to re-run selected groups.</summary>
        public static void Run(string outDir, string guiExe, string only)
        {
            if (!string.IsNullOrEmpty(only)) _only = new HashSet<string>(only.Split(','), StringComparer.OrdinalIgnoreCase);
            // diagnostics that only run when asked for by name (groups.txt)
            if (_only != null && _only.Contains("teldiag")) Step("teldiag", TelemetryDiag);
            // fast, central groups first; long-running system repairs last so a slow step cannot hide other results
            Step("tweaks", TweaksRoundTrip);
            Step("wu", UpdateModes);
            Step("defender", Defender);
            Step("bitlocker", BitLocker);
            Step("dns", Dns);
            Step("onedrive", OneDrive);
            Step("winget", Winget);
            Step("debloat", Debloat); // after WinGet: an empty image gets a real Store-style package to remove
            Step("edge", Edge);
            Step("choco", Choco);
            Step("cli", delegate { CommandLine(guiExe, outDir); });
            Step("ui", delegate { LiveUi(outDir); });
            Step("features", Features);
            Step("repairs", Repairs);
            Step("autologon", AutoLogon);
            Step("slowrepairs", SlowRepairs);
            Step("store", Store);
            Step("leftovers", Leftovers);
            Step("netreset", NetReset);
            Step("microwin", delegate { MicroWinTests.RunIntegration(outDir, guiExe); });
        }

        private static string Raw(RegistryHive h, string p, string n) { return TestMain.Raw(h, p, n); }

        // ------------------------------------------------------------------ tweaks
        private static void TweaksRoundTrip()
        {
            TestMain.S("Every tweak: apply -> verify -> revert -> exact original");
            foreach (TweakDefinition t in TweaksEngine.BuildCatalog())
            {
                TweakDefinition tw = t;
                TestMain.G("tweak " + t.Id, delegate { RoundTrip(tw); });
            }
        }

        private static string HostsHash()
        {
            try
            {
                using (SHA1 sha = SHA1.Create())
                    return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(AdobeHosts.HostsPath)));
            }
            catch { return "<none>"; }
        }

        private static Dictionary<string, string> Snapshot(TweakDefinition t)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (TweakOp op in t.Ops)
            {
                RegOp r = op as RegOp;
                if (r != null)
                {
                    d["reg " + RegRoot.HiveTag(r.Hive) + "\\" + r.Path + " [" + r.Name + "]"] = Raw(r.Hive, r.Path, r.Name);
                    // Windows 11's settings store (CPSS) behind this value must come back exactly too
                    string cs = Cpss.SettingFor(r.Hive, r.Path, r.Name);
                    if (cs != null) d["cpss " + RegRoot.HiveTag(r.Hive) + " " + cs] = StoreState(r.Hive, Cpss.StorePath(cs));
                    continue;
                }
                SvcOp s = op as SvcOp;
                if (s != null) { bool del; int st = ServiceCtl.GetStart(s.Service, out del); d["svc " + s.Service] = st + (del ? " delayed" : ""); continue; }
                TaskOp k = op as TaskOp;
                if (k != null) { d["task " + k.TaskPath] = TaskCtl.GetState(k.TaskPath).ToString(CultureInfo.InvariantCulture); continue; }
                SpiBoolOp sb = op as SpiBoolOp;
                if (sb != null) { bool v; d["spi " + sb.GetAction] = Spi.GetBool(sb.GetAction, out v) ? v.ToString() : "?"; continue; }
                if (op is SpiMinAnimateOp) { bool v; d["spi minanimate"] = Spi.GetMinAnimate(out v) ? v.ToString() : "?"; continue; }
                if (op is SpiMouseAccelOp) { int[] v; d["spi mouse"] = Spi.GetMouse(out v) ? string.Join(",", Array.ConvertAll(v, x => x.ToString(CultureInfo.InvariantCulture))) : "?"; continue; }
                if (op is SpiStickyHotkeyOp) { uint v; d["spi sticky"] = Spi.GetStickyFlags(out v) ? v.ToString(CultureInfo.InvariantCulture) : "?"; continue; }
            }
            d["power hibernate"] = Raw(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
            d["power active scheme"] = PowerApi.GetActive().ToString();
            d["power scheme count"] = PowerApi.ListSchemes().Count.ToString(CultureInfo.InvariantCulture);
            d["hosts file"] = HostsHash();
            return d;
        }

        /// <summary>Readable, order-independent state of one key's values ("&lt;no store key&gt;" when it does not exist).</summary>
        private static string StoreState(RegistryHive h, string path)
        {
            string snap = RegRoot.SnapshotKey(h, path);
            if (snap == null) return "?";
            if (snap == RegRoot.Absent) return "<no store key>";
            List<string> items = new List<string>();
            foreach (string part in snap.Split('|'))
            {
                int c = part.IndexOf(':');
                if (part == "KEY" || c <= 0) continue;
                items.Add(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(part.Substring(0, c))) + "=" +
                          System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(part.Substring(c + 1))));
            }
            items.Sort(StringComparer.OrdinalIgnoreCase);
            return "{" + string.Join(", ", items.ToArray()) + "}";
        }

        private static void RoundTrip(TweakDefinition t)
        {
            Stopwatch sw = Stopwatch.StartNew();
            if (t.Available != null && !t.Available())
            {
                TestMain.I(t.Id + ": not available in this image (" + t.NaEn + ")");
                List<TweakDefinition> one = new List<TweakDefinition>(); one.Add(t);
                TweaksEngine.RefreshLiveStates(one);
                bool st = t.IsCurrentlyApplied;
                t.DesiredState = !st;
                TweakApplyResult r = TweaksEngine.ApplyPendingChanges(one, true, null);
                TestMain.C(t.Id + " (not available): skipped without error", r.FailedCount == 0 && r.SkippedUnavailableCount == 1 && t.IsCurrentlyApplied == st);
                TestMain.C(t.Id + " (not available): nothing recorded", !Originals.AnyFor(t.Id));
                return;
            }
            Dictionary<string, string> before = Snapshot(t);
            bool was = t.CheckApplied();
            if (!was)
            {
                bool ok = t.ApplyAction();
                if (!TestMain.C(t.Id + ": apply succeeds", ok, "see " + Log.CurrentFile)) { t.RevertAction(); return; }
                TestMain.C(t.Id + ": detected as applied", t.CheckApplied());
                bool rv = t.RevertAction();
                TestMain.C(t.Id + ": revert succeeds", rv);
                TestMain.C(t.Id + ": detected as not applied after revert", !t.CheckApplied());
                Dictionary<string, string> after = Snapshot(t);
                foreach (KeyValuePair<string, string> kv in before)
                {
                    string a;
                    after.TryGetValue(kv.Key, out a);
                    TestMain.C(t.Id + ": exact original " + kv.Key, a == kv.Value, kv.Value + " -> " + a);
                }
                TestMain.C(t.Id + ": original records cleared", !Originals.AnyFor(t.Id));
                bool cpssTweak = false;
                foreach (TweakOp op in t.Ops) { RegOp r = op as RegOp; if (r != null && Cpss.SettingFor(r.Hive, r.Path, r.Name) != null) cpssTweak = true; }
                if (cpssTweak)
                {
                    // Windows writes store values back within milliseconds; make sure nothing comes back later either
                    Thread.Sleep(3000);
                    Dictionary<string, string> later = Snapshot(t);
                    foreach (KeyValuePair<string, string> kv in before)
                    {
                        string a;
                        later.TryGetValue(kv.Key, out a);
                        TestMain.C(t.Id + ": still original 3 s later " + kv.Key, a == kv.Value, kv.Value + " -> " + a);
                    }
                }
            }
            else
            {
                PreApplied.Add(t.Id);
                bool rv = t.RevertAction();
                TestMain.C(t.Id + " (already on in this image): revert succeeds", rv);
                if (t.CheckApplied())
                {
                    Stuck.Add(t.Id);
                    TestMain.I(t.Id + ": the Windows default already equals this tweak here (nothing to undo)");
                }
                bool ok = t.ApplyAction();
                TestMain.C(t.Id + " (already on): re-apply succeeds", ok && t.CheckApplied());
            }
            TestMain.O("  " + t.Id + " ok-path done in " + sw.ElapsedMilliseconds + " ms");
        }

        // ------------------------------------------------------------------ telemetry diagnostics (on request)
        private static readonly string[] TelemetryWatchKeys =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection",
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            @"SOFTWARE\Microsoft\PolicyManager\current\device",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Diagnostics\DiagTrack",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy",
            @"SYSTEM\CurrentControlSet\Services\DiagTrack",
            @"SOFTWARE\Microsoft\DataCollection",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Perception\Privacy",
        };

        private static void DumpKey(RegistryKey root, string path, Dictionary<string, string> d, int depth)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path))
                {
                    if (k == null) return;
                    d[path + "\\"] = "KEY";
                    foreach (string n in k.GetValueNames())
                    {
                        object v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        string s = v is byte[] ? BitConverter.ToString((byte[])v) : v is string[] ? string.Join("|", (string[])v) : Convert.ToString(v, CultureInfo.InvariantCulture);
                        if (s != null && s.Length > 120) s = s.Substring(0, 120) + "...";
                        d[path + " [" + n + "]"] = k.GetValueKind(n) + ":" + s;
                    }
                    if (depth > 0) foreach (string sub in k.GetSubKeyNames()) DumpKey(root, path + "\\" + sub, d, depth - 1);
                }
            }
            catch { }
        }

        private static Dictionary<string, string> TelemetrySnap()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                foreach (string p in TelemetryWatchKeys) DumpKey(lm, p, d, 4);
            return d;
        }

        private static void LogDiff(string label, Dictionary<string, string> a, Dictionary<string, string> b)
        {
            int n = 0;
            foreach (KeyValuePair<string, string> kv in b)
            {
                string o;
                if (!a.TryGetValue(kv.Key, out o) || o != kv.Value) { TestMain.I(label + ": " + kv.Key + " " + (o ?? "<absent>") + " -> " + kv.Value); n++; }
            }
            foreach (KeyValuePair<string, string> kv in a) if (!b.ContainsKey(kv.Key)) { TestMain.I(label + ": " + kv.Key + " " + kv.Value + " -> <absent>"); n++; }
            TestMain.I(label + ": " + n + " change(s)");
        }

        private static void WatchCv(string label, int ms)
        {
            const string Cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection";
            string last = Raw(RegistryHive.LocalMachine, Cv, "AllowTelemetry");
            TestMain.I(label + " t=0 cv=" + last + " DiagTrack running=" + ServiceCtl.IsRunning("DiagTrack"));
            for (int i = 1; i <= ms / 100; i++)
            {
                Thread.Sleep(100);
                string c = Raw(RegistryHive.LocalMachine, Cv, "AllowTelemetry");
                if (c != last) { TestMain.I(label + " t=" + (i * 100) + "ms cv CHANGED -> " + c); last = c; }
            }
        }

        private static void TelemetryDiag()
        {
            TestMain.S("Telemetry revert diagnostics");
            TweakDefinition t = TestMain.Find(TweaksEngine.BuildCatalog(), "disable_telemetry");
            Dictionary<string, string> s0 = TelemetrySnap();
            TestMain.I("before: " + s0.Count + " values watched, DiagTrack running=" + ServiceCtl.IsRunning("DiagTrack"));
            TestMain.C("apply", t.ApplyAction());
            Thread.Sleep(3000);
            Dictionary<string, string> s1 = TelemetrySnap();
            LogDiff("after apply", s0, s1);
            Stopwatch sw = Stopwatch.StartNew();
            TestMain.C("revert", t.RevertAction());
            TestMain.I("revert took " + sw.ElapsedMilliseconds + " ms");
            WatchCv("after revert", 15000);
            Dictionary<string, string> s2 = TelemetrySnap();
            LogDiff("after revert vs before apply", s0, s2);

            // second cycle: is the value re-created again after it is removed by hand while DiagTrack runs?
            RegRoot.Delete(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry");
            WatchCv("manual delete", 8000);
            ServiceCtl.Stop("DiagTrack", 10000);
            ServiceCtl.StartSvc("DiagTrack", 10000);
            WatchCv("after DiagTrack restart", 8000);
            Dictionary<string, string> s3 = TelemetrySnap();
            LogDiff("end vs before apply", s0, s3);
        }

        // ------------------------------------------------------------------ windows update
        private static readonly string[] WuServices = { "BITS", "wuauserv", "UsoSvc" };
        private static readonly string[] WuBestEffort = { "WaaSMedicSvc", "uhssvc" };

        private static Dictionary<string, string> WuSnapshot()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string s in WuServices) { bool del; d["svc " + s] = ServiceCtl.GetStart(s, out del) + (del ? "d" : ""); }
            foreach (string s in WuBestEffort) { bool del; d["svc " + s] = ServiceCtl.GetStart(s, out del) + (del ? "d" : ""); }
            foreach (string folder in UpdatesAndRepairEngine.UpdateTaskFolders)
                foreach (string task in TaskCtl.ListTasks(folder)) d["task " + task] = TaskCtl.GetState(task).ToString(CultureInfo.InvariantCulture);
            foreach (TweakDefinition set in new TweakDefinition[] { UpdatesAndRepairEngine.OpsRecommended(), UpdatesAndRepairEngine.OpsNoDrivers(), UpdatesAndRepairEngine.OpsNoReboot(), UpdatesAndRepairEngine.OpsDisable() })
                foreach (TweakOp op in set.Ops)
                {
                    RegOp r = op as RegOp;
                    if (r != null) d["reg " + r.Path + " [" + r.Name + "]"] = Raw(r.Hive, r.Path, r.Name);
                }
            return d;
        }

        private static void CompareSnap(string ctx, Dictionary<string, string> before, Dictionary<string, string> after)
        {
            foreach (KeyValuePair<string, string> kv in before)
            {
                string a;
                after.TryGetValue(kv.Key, out a);
                string expect = kv.Value;
                // "Windows Default" / "Recommended" turn disabled update services back on with the Microsoft start type
                // (Windows Sandbox ships UsoSvc disabled); every other service keeps its exact original start type
                if ((kv.Key == "svc BITS" || kv.Key == "svc wuauserv" || kv.Key == "svc UsoSvc" || kv.Key == "svc WaaSMedicSvc") && (kv.Value == "4" || kv.Value == "4d"))
                    expect = kv.Key == "svc UsoSvc" ? "2d" : "3";
                TestMain.C(ctx + ": " + kv.Key + " restored", a == expect, kv.Value + " (expected " + expect + ") -> " + a);
            }
        }

        private static void UpdateModes()
        {
            TestMain.S("Windows Update modes");
            Dictionary<string, string> before = WuSnapshot();
            UpdatePolicyState s = UpdatesAndRepairEngine.ReadUpdatePolicy();
            TestMain.C("sandbox starts at Default", s.Mode == UpdateMode.Default, s.Mode.ToString());

            TestMain.C("Recommended applies", UpdatesAndRepairEngine.ApplySecurityFocusedUpdates(L));
            s = UpdatesAndRepairEngine.ReadUpdatePolicy();
            TestMain.C("mode reads Recommended", s.Mode == UpdateMode.Recommended && s.FeatureDeferDays == 365 && s.QualityDeferDays == 4 && s.ExcludeDrivers && s.PreventAutoReboot, s.Mode.ToString());
            TestMain.C("Default after Recommended", UpdatesAndRepairEngine.ApplyDefaultUpdates(L) && UpdatesAndRepairEngine.ReadUpdatePolicy().Mode == UpdateMode.Default);
            CompareSnap("after Recommended -> Default", before, WuSnapshot());

            TestMain.C("Disable applies", UpdatesAndRepairEngine.DisableUpdates(L));
            s = UpdatesAndRepairEngine.ReadUpdatePolicy();
            TestMain.C("mode reads Disabled", s.Mode == UpdateMode.Disabled && s.IsDisabled, s.Mode.ToString());
            foreach (string svc in WuServices) { bool del; TestMain.C(svc + " disabled", ServiceCtl.GetStart(svc, out del) == 4); }
            foreach (string svc in WuBestEffort) { bool del; int st = ServiceCtl.GetStart(svc, out del); TestMain.I(svc + " start after Disable: " + (st < 0 ? "not present" : st.ToString(CultureInfo.InvariantCulture)) + " (best effort, protected by Windows)"); }
            TestMain.C("Default after Disable", UpdatesAndRepairEngine.ApplyDefaultUpdates(L) && UpdatesAndRepairEngine.ReadUpdatePolicy().Mode == UpdateMode.Default);
            CompareSnap("after Disable -> Default", before, WuSnapshot());
            TestMain.C("Windows Update service can start again", ServiceCtl.StartSvc("wuauserv", 30000) || ServiceCtl.IsRunning("wuauserv"));

            TestMain.C("exclude drivers on", UpdatesAndRepairEngine.SetExcludeDrivers(true, L) && UpdatesAndRepairEngine.ReadUpdatePolicy().ExcludeDrivers);
            TestMain.C("mode reads Custom", UpdatesAndRepairEngine.ReadUpdatePolicy().Mode == UpdateMode.Custom);
            TestMain.C("exclude drivers off", UpdatesAndRepairEngine.SetExcludeDrivers(false, L) && !UpdatesAndRepairEngine.ReadUpdatePolicy().ExcludeDrivers);
            TestMain.C("no forced reboot on", UpdatesAndRepairEngine.SetPreventAutoReboot(true, L) && UpdatesAndRepairEngine.ReadUpdatePolicy().PreventAutoReboot);
            TestMain.C("no forced reboot off", UpdatesAndRepairEngine.SetPreventAutoReboot(false, L) && !UpdatesAndRepairEngine.ReadUpdatePolicy().PreventAutoReboot);
            TestMain.C("back to Default", UpdatesAndRepairEngine.ReadUpdatePolicy().Mode == UpdateMode.Default);
            CompareSnap("after toggles", before, WuSnapshot());
            foreach (string id in new string[] { "wu_recommended", "wu_no_drivers", "wu_no_reboot", "wu_disable" })
                TestMain.C(id + ": original records cleared", !Originals.AnyFor(id));
        }

        // ------------------------------------------------------------------ defender / bitlocker
        private static void Defender()
        {
            TestMain.S("Defender real-time policy");
            TweakDefinition set = AdvancedEngine.DefenderOps();
            Dictionary<string, string> before = new Dictionary<string, string>();
            foreach (TweakOp op in set.Ops) { RegOp r = op as RegOp; if (r != null) before[r.Path + " [" + r.Name + "]"] = Raw(r.Hive, r.Path, r.Name); }
            bool blocked;
            bool ok = AdvancedEngine.DisableDefenderPolicy(L, out blocked);
            if (blocked) TestMain.I("Tamper Protection is on in this image: disable correctly refused");
            else TestMain.C("disable policy applied", ok && set.CheckApplied());
            TestMain.C("restore defender", AdvancedEngine.RestoreDefenderPolicy(L));
            Dictionary<string, string> after = new Dictionary<string, string>();
            foreach (TweakOp op in set.Ops) { RegOp r = op as RegOp; if (r != null) after[r.Path + " [" + r.Name + "]"] = Raw(r.Hive, r.Path, r.Name); }
            CompareSnap("defender", before, after);
            TestMain.C("defender records cleared", !Originals.AnyFor(set.Id));
        }

        private static void BitLocker()
        {
            TestMain.S("BitLocker / device encryption policy");
            const string key = @"SYSTEM\CurrentControlSet\Control\BitLocker";
            string before = Raw(HKLM, key, "PreventDeviceEncryption");
            TestMain.C("turn off BitLocker", AdvancedEngine.DisableBitLocker(L, null));
            TestMain.C("auto device encryption blocked", Raw(HKLM, key, "PreventDeviceEncryption") == "DW:1", Raw(HKLM, key, "PreventDeviceEncryption"));
            AdvancedStatus st = new AdvancedStatus();
            AdvancedEngine.ReadBitLocker(st);
            TestMain.I("system drive conversion=" + st.BitLockerConversion + " protection=" + st.BitLockerProtection + " blocked=" + st.BitLockerAutoEncryptBlocked);
            TestMain.C("status shows the block", st.BitLockerAutoEncryptBlocked);
            TestMain.C("allow BitLocker again", AdvancedEngine.AllowBitLocker(L));
            TestMain.C("original policy value restored", Raw(HKLM, key, "PreventDeviceEncryption") == before, before + " -> " + Raw(HKLM, key, "PreventDeviceEncryption"));
            CloseWindows("control", "SystemSettings");
        }

        private static void CloseWindows(params string[] names)
        {
            Thread.Sleep(3000);
            foreach (string n in names)
                foreach (Process p in Process.GetProcessesByName(n)) { try { p.Kill(); } catch { } finally { p.Dispose(); } }
        }

        // ------------------------------------------------------------------ dns
        private static bool CanResolve(string host)
        {
            try { return System.Net.Dns.GetHostAddresses(host).Length > 0; } catch { return false; }
        }

        private static Dictionary<string, string> DnsSnap()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                DumpKey(lm, @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", d, 6);
                DumpKey(lm, @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters", d, 6);
            }
            Dictionary<string, DohServerEntry> doh = DnsEngine.ReadDohServers(null);
            if (doh == null) d["DOH list"] = "unreadable";
            else foreach (KeyValuePair<string, DohServerEntry> kv in doh) d["DOH " + kv.Key] = DnsEngine.EncodeServer(kv.Value);
            return d;
        }

        private static int SnapDiff(string label, Dictionary<string, string> a, Dictionary<string, string> b, bool asFailures)
        {
            List<string> diffs = new List<string>();
            foreach (KeyValuePair<string, string> kv in b)
            {
                string o;
                if (!a.TryGetValue(kv.Key, out o)) diffs.Add(kv.Key + " <absent> -> " + kv.Value);
                else if (o != kv.Value) diffs.Add(kv.Key + " " + o + " -> " + kv.Value);
            }
            foreach (KeyValuePair<string, string> kv in a) if (!b.ContainsKey(kv.Key)) diffs.Add(kv.Key + " " + kv.Value + " -> <absent>");
            foreach (string s in diffs)
                if (asFailures) TestMain.C(label + ": " + s, false); else TestMain.I(label + ": " + s);
            return diffs.Count;
        }

        private static bool DohEntryIs(Dictionary<string, DohServerEntry> list, string ip, string template, bool autoUpgrade)
        {
            DohServerEntry e;
            return list != null && list.TryGetValue(ip, out e) && e.Template == template && e.AutoUpgrade == autoUpgrade && !e.AllowFallbackToUdp;
        }

        private static void Dns()
        {
            TestMain.S("DNS switcher");
            List<DnsPreset> ps = DnsEngine.BuildPresets();
            LiveDnsStatus st = DnsEngine.ReadLiveDnsStatus(ps);
            if (!TestMain.C("network adapter detected (VM NICs included)", st.ActiveAdapters.Count > 0)) return;
            string start = st.ActivePresetId;
            List<string> ids = DnsEngine.AdapterIds(st.ActiveAdapters);
            TestMain.C("adapter ids found", ids.Count == st.ActiveAdapters.Count, string.Join(",", ids.ToArray()));
            bool doh = st.DohSupported;
            if (!doh) TestMain.I("this Windows has no DNS over HTTPS: DoH checks skipped");
            Dictionary<string, string> before = DnsSnap();
            Dictionary<string, DohServerEntry> list0 = DnsEngine.ReadDohServers(L);
            if (doh) TestMain.C("Windows' DoH server list readable", list0 != null, list0 == null ? "null" : list0.Count + " entries");
            DnsPreset cf = ps.Find(x => x.Id == "cloudflare"), ag = ps.Find(x => x.Id == "adguard"), q9 = ps.Find(x => x.Id == "quad9");
            DnsPreset applied;

            // 1) Cloudflare with DoH: Windows' built-in entries are updated
            TestMain.C("apply cloudflare + DoH", DnsEngine.ApplyDnsPreset(cf, st.ActiveAdapters, true, L, out applied) && applied == cf);
            Thread.Sleep(1500);
            LiveDnsStatus now = DnsEngine.ReadLiveDnsStatus(ps);
            TestMain.C("detected as cloudflare", now.ActivePresetId == "cloudflare", now.ActivePresetId + " / " + now.CurrentDnsDisplay);
            TestMain.C("name resolution works with cloudflare + DoH", CanResolve("www.microsoft.com"));
            if (doh)
            {
                Dictionary<string, DohServerEntry> l1 = DnsEngine.ReadDohServers(L);
                foreach (string ip in cf.Addresses())
                    TestMain.C("DoH template registered with auto-upgrade: " + ip, DohEntryIs(l1, ip, cf.DohTemplate, true));
                foreach (string id in ids)
                    foreach (string ip in cf.Addresses())
                        TestMain.C("adapter entry encrypted: " + ip, DnsEngine.IsDohOn(id, ip));
                TestMain.C("live status shows DoH active", now.DohActive);
                TestMain.C("original DoH state recorded", Originals.All(DnsEngine.DohRecordId, HKLM).Count >= 4);
            }

            // 2) AdGuard with DoH: its entries are added, Cloudflare's go back to exactly what they were
            TestMain.C("apply adguard + DoH", DnsEngine.ApplyDnsPreset(ag, st.ActiveAdapters, true, L, out applied));
            Thread.Sleep(1500);
            now = DnsEngine.ReadLiveDnsStatus(ps);
            TestMain.C("detected as adguard", now.ActivePresetId == "adguard", now.ActivePresetId + " / " + now.CurrentDnsDisplay);
            TestMain.C("name resolution works with adguard + DoH", CanResolve("www.microsoft.com"));
            if (doh)
            {
                Dictionary<string, DohServerEntry> l2 = DnsEngine.ReadDohServers(L);
                foreach (string ip in ag.Addresses())
                    TestMain.C("DoH template added: " + ip, DohEntryIs(l2, ip, ag.DohTemplate, true));
                foreach (string ip in cf.Addresses())
                {
                    DohServerEntry o, n;
                    bool had = list0 != null && list0.TryGetValue(ip, out o);
                    bool has = l2 != null && l2.TryGetValue(ip, out n);
                    TestMain.C("previous provider's DoH entry back as before: " + ip, had == has &&
                               (!had || DnsEngine.EncodeServer(list0[ip]) == DnsEngine.EncodeServer(l2[ip])));
                    foreach (string id in ids) TestMain.C("previous provider's adapter entry back as before: " + ip, !DnsEngine.IsDohOn(id, ip));
                }
                TestMain.C("live status shows DoH active", now.DohActive);

                // 3) encryption switched off while on AdGuard: everything back, servers kept
                TestMain.C("DoH off", DnsEngine.RestoreDoh(null, L));
                now = DnsEngine.ReadLiveDnsStatus(ps);
                TestMain.C("servers kept when DoH is turned off", now.ActivePresetId == "adguard" && !now.DohActive, now.ActivePresetId);
                TestMain.C("no DoH record left after DoH off", Originals.All(DnsEngine.DohRecordId, HKLM).Count == 0);
                TestMain.C("DoH settings exactly as before after DoH off", SnapDiff("DoH off", before, DnsSnap(), true) == 0);
                TestMain.C("name resolution works after DoH off", CanResolve("www.microsoft.com"));

                // 4) DoH back on for AdGuard, then Quad9 without DoH: WinForge's DoH is removed again
                TestMain.C("DoH on again", DnsEngine.ApplyDoh(ag, ids, L));
                TestMain.C("apply quad9 without DoH", DnsEngine.ApplyDnsPreset(q9, st.ActiveAdapters, false, L, out applied));
                Thread.Sleep(1500);
                now = DnsEngine.ReadLiveDnsStatus(ps);
                TestMain.C("detected as quad9 without DoH", now.ActivePresetId == "quad9" && !now.DohActive, now.ActivePresetId);
                TestMain.C("no DoH record left without DoH", Originals.All(DnsEngine.DohRecordId, HKLM).Count == 0);
                TestMain.C("name resolution works with quad9", CanResolve("www.microsoft.com"));
            }

            // 5) Fastest: measures Cloudflare and Google, applies the winner
            DnsPreset fast = ps.Find(x => x.IsFastest);
            bool fok = DnsEngine.ApplyDnsPreset(fast, st.ActiveAdapters, true, L, out applied);
            if (applied == null)
                TestMain.I("Fastest: no DNS server answered over UDP 53 here; DNS left unchanged (" + DnsEngine.ReadLiveDnsStatus(ps).ActivePresetId + ")");
            else
            {
                TestMain.C("fastest applied a benchmark candidate", fok && applied.BenchmarkEligible, applied.Id);
                Thread.Sleep(1500);
                now = DnsEngine.ReadLiveDnsStatus(ps);
                TestMain.C("detected as " + applied.Id, now.ActivePresetId == applied.Id, now.ActivePresetId);
                if (doh) TestMain.C("fastest provider encrypted", now.DohActive);
                TestMain.C("name resolution works with the fastest provider", CanResolve("www.microsoft.com"));
            }

            // 6) Automatic (DHCP): servers and every DoH setting exactly as at the start
            TestMain.C("apply dhcp", DnsEngine.ApplyDnsPreset(ps.Find(x => x.IsDhcp), st.ActiveAdapters, true, L, out applied));
            Thread.Sleep(1500);
            now = DnsEngine.ReadLiveDnsStatus(ps);
            TestMain.C("sandbox back on DHCP like at start", start == "dhcp" && now.ActivePresetId == "dhcp", start + " -> " + now.ActivePresetId);
            TestMain.C("no DoH record left", Originals.All(DnsEngine.DohRecordId, HKLM).Count == 0);
            TestMain.C("DNS and DoH registry + DoH list exactly as at the start", SnapDiff("DHCP", before, DnsSnap(), true) == 0);
            TestMain.C("name resolution works on DHCP", CanResolve("www.microsoft.com"));
        }

        // ------------------------------------------------------------------ features / repairs
        private static WinFeatureItem FindFeature(List<WinFeatureItem> fs, string id)
        {
            foreach (WinFeatureItem f in fs) if (f.Id == id) return f;
            return null;
        }

        private static void Features()
        {
            TestMain.S("Windows features");
            List<WinFeatureItem> fs = UpdatesAndRepairEngine.BuildWindowsFeatures();
            UpdatesAndRepairEngine.RefreshFeatureStates(fs);
            List<string> states = new List<string>();
            foreach (WinFeatureItem f in fs) states.Add(f.Id + "=" + f.State);
            TestMain.I(string.Join(", ", states.ToArray()));
            foreach (WinFeatureItem f in fs) TestMain.C(f.Id + ": state detected", f.State != FeatureState.Unknown, f.State.ToString());

            foreach (string id in new string[] { "feat_reg_backup", "feat_f8boot", "feat_legacy_media", "feat_nfs" })
            {
                WinFeatureItem f = FindFeature(fs, id);
                if (f == null) { TestMain.C(id + " exists", false); continue; }
                if (f.State == FeatureState.NotAvailable) { TestMain.I(id + " is not available in this image"); continue; }
                FeatureState s0 = f.State;
                Stopwatch sw = Stopwatch.StartNew();
                TestMain.C(id + ": enable", f.EnableAction(L, null));
                UpdatesAndRepairEngine.RefreshFeatureStates(fs);
                TestMain.C(id + ": reads Enabled", f.State == FeatureState.Enabled || (f.RebootRequired && f.State == FeatureState.Partial), f.State.ToString());
                TestMain.C(id + ": disable", f.DisableAction(L, null));
                UpdatesAndRepairEngine.RefreshFeatureStates(fs);
                TestMain.C(id + ": reads Disabled", f.State == FeatureState.Disabled || (f.RebootRequired && f.State == FeatureState.Partial), f.State.ToString());
                if (s0 == FeatureState.Enabled) f.EnableAction(L, null);
                TestMain.O("  " + id + " in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            }
        }

        private static RepairActionItem FindRepair(string id)
        {
            foreach (RepairActionItem r in UpdatesAndRepairEngine.BuildRepairActions()) if (r.Id == id) return r;
            return null;
        }

        private static void Repairs()
        {
            TestMain.S("Repairs");
            RepairActionItem rp = FindRepair("restore_point");
            bool rpOk = rp.Execute(L, null);
            TestMain.I("restore point: " + (rpOk ? "created" : "not possible here (Windows Sandbox has no System Restore) - handled without error"));
            RunRepairs(new string[] { "temp_cleanup", "ntp_sync", "restart_explorer" });
            Thread.Sleep(4000);
            TestMain.C("explorer is running after restart", Process.GetProcessesByName("explorer").Length > 0);
        }

        private static void AutoLogon()
        {
            TestMain.S("AutoLogon (Sysinternals)");
            RepairActionItem al = FindRepair("autologon");
            if (!TestMain.C("autologon repair exists", al != null)) return;
            foreach (Process x in Process.GetProcesses()) { try { if (x.ProcessName.StartsWith("Autologon", StringComparison.OrdinalIgnoreCase)) x.Kill(); } catch { } finally { x.Dispose(); } }
            Stopwatch sw = Stopwatch.StartNew();
            bool ok = al.Execute(L, null);
            if (!ok && !CanResolve("live.sysinternals.com")) { TestMain.I("live.sysinternals.com not reachable from here: download skipped"); return; }
            TestMain.C("Autologon downloaded, verified and opened", ok, "see " + Log.CurrentFile);
            string detail;
            TestMain.C("tool kept in WinForge's folder with a valid Microsoft signature",
                       File.Exists(AutoLogonTool.ExePath) && Authenticode.IsMicrosoftSigned(AutoLogonTool.ExePath, out detail), AutoLogonTool.ExePath);
            bool running = false;
            for (int i = 0; i < 40 && !running; i++)
            {
                foreach (Process x in Process.GetProcesses()) { try { if (x.ProcessName.StartsWith("Autologon", StringComparison.OrdinalIgnoreCase)) running = true; } catch { } finally { x.Dispose(); } }
                if (!running) Thread.Sleep(250);
            }
            TestMain.C("Autologon window is open", running);
            TestMain.O("  autologon in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            foreach (Process x in Process.GetProcesses()) { try { if (x.ProcessName.StartsWith("Autologon", StringComparison.OrdinalIgnoreCase)) x.Kill(); } catch { } finally { x.Dispose(); } }

            // a tampered copy of the real download is refused
            string tmp = Path.Combine(Path.GetTempPath(), "wf-autologon-tampered.exe");
            File.Copy(AutoLogonTool.ExePath, tmp, true);
            byte[] b = File.ReadAllBytes(tmp);
            b[b.Length / 2] ^= 0x5A;
            File.WriteAllBytes(tmp, b);
            TestMain.C("tampered Autologon is refused", !Authenticode.IsMicrosoftSigned(tmp, out detail), detail);
            File.Delete(tmp);
            // the second run uses the verified copy instead of downloading again
            List<string> lines = new List<string>();
            TestMain.C("second run reuses the verified copy", AutoLogonTool.Fetch(delegate(string s) { lines.Add(s); }, null) == AutoLogonTool.ExePath &&
                       lines.Exists(x => x.Contains("verified copy")), string.Join(" | ", lines.ToArray()));
            TestMain.C("Edge (embedded Microsoft signature) is trusted",
                       Authenticode.IsMicrosoftSigned(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"), out detail) ||
                       !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe")), detail);
        }

        private static void SlowRepairs()
        {
            TestMain.S("Slow repairs (disk cleanup, Windows Update reset, WinGet repair, SFC, DISM)");
            const string vc = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
            // user data that must survive: an old file in Downloads, an item in the Recycle Bin, and an earlier "/sageset:99"
            // profile that ticked Downloads (WinForge must clear it for its run and put it back afterwards)
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Directory.CreateDirectory(downloads);
            string keepFile = Path.Combine(downloads, "winforge-keep.txt");
            File.WriteAllText(keepFile, "user file");
            DateTime old = DateTime.Now.AddDays(-90);
            File.SetCreationTime(keepFile, old); File.SetLastWriteTime(keepFile, old); File.SetLastAccessTime(keepFile, old);
            string binFile = Path.Combine(Path.GetTempPath(), "winforge-recycled.txt");
            File.WriteAllText(binFile, "recycled user file");
            long binBefore = RecycleBinCount();
            bool recycled = SendToRecycleBin(binFile) && RecycleBinCount() > binBefore;
            TestMain.C("test setup: a file was moved to the Recycle Bin", recycled, "items " + binBefore + " -> " + RecycleBinCount());
            bool dlKey = RegRoot.KeyExists(HKLM, vc + @"\DownloadsFolder");
            if (dlKey) RegRoot.Write(HKLM, vc + @"\DownloadsFolder", "StateFlags0099", RegistryValueKind.DWord, 2);
            Dictionary<string, string> flags = new Dictionary<string, string>();
            using (RegistryKey root = RegRoot.Open(HKLM))
            using (RegistryKey k = root.OpenSubKey(vc, false))
                foreach (string sub in k.GetSubKeyNames()) flags[sub] = Raw(HKLM, vc + "\\" + sub, "StateFlags0099");
            RepairActionItem dcr = FindRepair("disk_cleanup");
            Stopwatch dcw = Stopwatch.StartNew();
            bool dcOk = dcr != null && dcr.Execute(L, null);
            UpdatesAndRepairEngine.CleanupOutcome oc = UpdatesAndRepairEngine.LastCleanupOutcome;
            TestMain.O("  disk_cleanup in " + dcw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s, cleanmgr: " + oc);
            if (oc == UpdatesAndRepairEngine.CleanupOutcome.Stalled)
            {
                TestMain.I("Disk Cleanup (cleanmgr) does not respond inside Windows Sandbox: WinForge closed it after " +
                           (UpdatesAndRepairEngine.CleanupStallMs / 60000) + " minutes without activity and still ran the component-store clean-up");
                TestMain.C("a hung Disk Cleanup is reported as a failure, not hidden", !dcOk);
            }
            else TestMain.C("disk_cleanup succeeds", dcOk, "cleanmgr: " + oc + ", see " + Log.CurrentFile);
            int changed = 0;
            foreach (KeyValuePair<string, string> kv in flags) if (Raw(HKLM, vc + "\\" + kv.Key, "StateFlags0099") != kv.Value) changed++;
            TestMain.C("disk cleanup restored all " + flags.Count + " category flags", changed == 0, changed + " changed");
            TestMain.C("no cleanmgr left running", Process.GetProcessesByName("cleanmgr").Length == 0);
            TestMain.C("disk cleanup kept the old file in Downloads", File.Exists(keepFile));
            if (recycled) TestMain.C("disk cleanup kept the Recycle Bin", RecycleBinCount() >= binBefore + 1, "items " + RecycleBinCount());
            if (dlKey) RegRoot.Delete(HKLM, vc + @"\DownloadsFolder", "StateFlags0099");
            try { File.Delete(keepFile); } catch { }
            RunRepairs(new string[] { "wu_reset", "winget_repair", "sfc_scan" });
            RepairActionItem dism = FindRepair("dism_restore");
            Stopwatch dsw = Stopwatch.StartNew();
            bool dok = dism.Execute(L, null);
            TestMain.I("DISM RestoreHealth: " + (dok ? "succeeded" : "reported an error (Windows Sandbox's dynamic image has no repair source)") + " in " + dsw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            TestMain.C("network still works after WU reset", CanResolve("www.microsoft.com"));
            bool del;
            TestMain.C("Windows Update service back to its default start after reset", ServiceCtl.GetStart("wuauserv", out del) == 3);
        }

        // shellapi.h packs its structs to 1 byte only in 32-bit builds; 64-bit uses natural alignment
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT64
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public int fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        private struct SHFILEOPSTRUCT32
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public int fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SHQUERYRBINFO64 { public int cbSize; public long i64Size; public long i64NumItems; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct SHQUERYRBINFO32 { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] private static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin64(string root, ref SHQUERYRBINFO64 info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin32(string root, ref SHQUERYRBINFO32 info);

        private static bool SendToRecycleBin(string path)
        {
            const uint FO_DELETE = 3;
            const ushort flags = 0x0040 | 0x0010 | 0x0400 | 0x0004; // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT
            int rc, aborted;
            if (IntPtr.Size == 8)
            {
                SHFILEOPSTRUCT64 op = new SHFILEOPSTRUCT64(); op.wFunc = FO_DELETE; op.pFrom = path + "\0\0"; op.fFlags = flags;
                rc = SHFileOperation64(ref op); aborted = op.fAnyOperationsAborted;
            }
            else
            {
                SHFILEOPSTRUCT32 op = new SHFILEOPSTRUCT32(); op.wFunc = FO_DELETE; op.pFrom = path + "\0\0"; op.fFlags = flags;
                rc = SHFileOperation32(ref op); aborted = op.fAnyOperationsAborted;
            }
            return rc == 0 && aborted == 0 && !File.Exists(path);
        }

        private static long RecycleBinCount()
        {
            if (IntPtr.Size == 8)
            {
                SHQUERYRBINFO64 i = new SHQUERYRBINFO64(); i.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO64));
                return SHQueryRecycleBin64(null, ref i) == 0 ? i.i64NumItems : -1;
            }
            SHQUERYRBINFO32 j = new SHQUERYRBINFO32(); j.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO32));
            return SHQueryRecycleBin32(null, ref j) == 0 ? j.i64NumItems : -1;
        }

        private static void RunRepairs(string[] ids)
        {
            foreach (string id in ids)
            {
                RepairActionItem r = FindRepair(id);
                if (!TestMain.C(id + " exists", r != null)) continue;
                Stopwatch sw = Stopwatch.StartNew();
                TestMain.C(id + " succeeds", r.Execute(L, null), "see " + Log.CurrentFile);
                TestMain.O("  " + id + " in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            }
        }

        private static void NetReset()
        {
            TestMain.S("Network reset (runs last: takes effect after reboot)");
            RepairActionItem r = FindRepair("net_reset");
            TestMain.C("net_reset succeeds", r != null && r.Execute(L, null));
        }

        // ------------------------------------------------------------------ debloat / onedrive
        private static void Debloat()
        {
            TestMain.S("Debloat");
            List<BloatAppItem> cat = DebloatEngine.BuildCatalog();
            int n = DebloatEngine.ScanInstalledBloat(cat);
            List<string> names = new List<string>();
            foreach (BloatAppItem b in cat) if (b.IsInstalled) names.Add(b.PackageName);
            TestMain.I(n + " catalog packages present: " + string.Join(", ", names.ToArray()));
            List<BloatAppItem> sel = new List<BloatAppItem>();
            foreach (BloatAppItem b in cat) if (b.IsInstalled && sel.Count < 3) sel.Add(b);
            if (sel.Count == 0)
            {
                // Windows Sandbox ships almost no Store apps: exercise the same removal path on harmless inbox apps that are present
                List<BloatAppItem> stand = new List<BloatAppItem>();
                foreach (string pkg in new string[] { "Microsoft.WindowsCalculator", "Microsoft.Paint", "Microsoft.ScreenSketch", "Microsoft.WindowsNotepad", "Microsoft.Windows.Photos" })
                    stand.Add(new BloatAppItem(pkg, pkg, pkg, pkg, "test", "test", "test", false));
                DebloatEngine.ScanInstalledBloat(stand);
                foreach (BloatAppItem b in stand) if (b.IsInstalled && sel.Count < 2) sel.Add(b);
                string wv;
                if (sel.Count == 0 && WingetEngine.IsWingetAvailable(out wv))
                {
                    // nothing preinstalled at all (Windows Sandbox): install a real MSIX package, then remove it like bloat
                    int irc = WinNative.RunProcessStreaming("winget.exe", "install --id Microsoft.WindowsTerminal --exact --source winget --silent" + WingetEngine.CommonArgs(true), L, null, 900000);
                    TestMain.I("installed Microsoft.WindowsTerminal (MSIX) to have a package to remove: winget rc=" + irc);
                    BloatAppItem term = new BloatAppItem("Microsoft.WindowsTerminal", "Windows Terminal", "Windows Terminal", "Windows Terminal", "test", "test", "test", false);
                    stand.Add(term);
                    DebloatEngine.ScanInstalledBloat(stand);
                    if (term.IsInstalled) sel.Add(term);
                }
                TestMain.I("no catalog bloat in this image; removal tested on: " + string.Join(", ", sel.ConvertAll(x => x.PackageName).ToArray()));
                cat = stand;
            }
            if (!TestMain.C("something to remove", sel.Count > 0)) return;
            int rem, fail;
            DebloatEngine.RemoveSelectedBloat(sel, L, null, out rem, out fail);
            TestMain.C("removed " + sel.Count + " packages", rem == sel.Count && fail == 0, rem + " removed / " + fail + " failed");
            DebloatEngine.ScanInstalledBloat(cat);
            foreach (BloatAppItem b in sel) TestMain.C(b.PackageName + " gone after rescan (all users + provisioned)", !b.IsInstalled);
        }

        private static void OneDrive()
        {
            TestMain.S("OneDrive");
            if (!DebloatEngine.IsOneDriveInstalled())
            {
                TestMain.C("install OneDrive (OneDriveSetup.exe / winget)", DebloatEngine.ReinstallOneDrive(L, null));
                TestMain.C("OneDrive detected after install", DebloatEngine.IsOneDriveInstalled());
            }
            OneDriveRemoveResult r = DebloatEngine.RemoveOneDrive(L, null);
            TestMain.C("remove OneDrive", r == OneDriveRemoveResult.Removed, r.ToString());
            TestMain.C("OneDrive gone", !DebloatEngine.IsOneDriveInstalled());
            TestMain.C("startup entry gone", Raw(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive").StartsWith("<", StringComparison.Ordinal));
            TestMain.C("reinstall OneDrive", DebloatEngine.ReinstallOneDrive(L, null) && DebloatEngine.IsOneDriveInstalled());
            TestMain.C("remove again", DebloatEngine.RemoveOneDrive(L, null) == OneDriveRemoveResult.Removed);
        }

        // ------------------------------------------------------------------ package managers
        private static WingetAppItem FindApp(List<WingetAppItem> apps, string id)
        {
            foreach (WingetAppItem a in apps) if (a.Id == id) return a;
            return null;
        }

        private static void Winget()
        {
            TestMain.S("WinGet");
            string v;
            bool have = WingetEngine.IsWingetAvailable(out v);
            if (!have)
            {
                Stopwatch sw = Stopwatch.StartNew();
                TestMain.C("bootstrap WinGet", WingetEngine.BootstrapWinget(L, null));
                have = WingetEngine.IsWingetAvailable(out v);
                TestMain.C("winget available after bootstrap", have, v);
                TestMain.O("  bootstrap in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            }
            if (!have) return;
            TestMain.I("winget " + v);
            List<WingetAppItem> apps = WingetEngine.BuildVerifiedCatalog();
            PackageCycle(apps, PkgManager.Winget, "7zip.7zip");
            PackageCycle(apps, PkgManager.Winget, "Notepad++.Notepad++");
            int rc = WingetEngine.UpgradeAllApps(PkgManager.Winget, L, null);
            TestMain.C("upgrade --all ends cleanly", WingetEngine.IsWingetSuccess(rc) || rc == 0, "rc=0x" + unchecked((uint)rc).ToString("X8"));
        }

        private static void PackageCycle(List<WingetAppItem> apps, PkgManager mgr, string id)
        {
            WingetAppItem app = FindApp(apps, id);
            if (!TestMain.C(id + " in catalog", app != null)) return;
            string tag = (mgr == PkgManager.Winget ? "winget " : "choco ") + app.IdFor(mgr);
            List<WingetAppItem> one = new List<WingetAppItem>(); one.Add(app);
            int ok, fail;
            WingetEngine.RunBatch(mgr, "install", one, L, null, null, out ok, out fail);
            TestMain.C(tag + ": install", ok == 1 && fail == 0);
            foreach (WingetAppItem a in apps) a.IsInstalled = false;
            WingetEngine.DetectInstalledApps(apps, mgr, null);
            TestMain.C(tag + ": detected as installed", app.IsInstalled);
            WingetEngine.RunBatch(mgr, "install", one, L, null, null, out ok, out fail);
            TestMain.C(tag + ": second install is a no-op success", ok == 1 && fail == 0);
            WingetEngine.RunBatch(mgr, "upgrade", one, L, null, null, out ok, out fail);
            TestMain.C(tag + ": upgrade (nothing newer) succeeds", ok == 1 && fail == 0);
            WingetEngine.RunBatch(mgr, "uninstall", one, L, null, null, out ok, out fail);
            TestMain.C(tag + ": uninstall", ok == 1 && fail == 0);
            WingetEngine.DetectInstalledApps(apps, mgr, null);
            TestMain.C(tag + ": gone after uninstall", !app.IsInstalled);
        }

        private static void Choco()
        {
            TestMain.S("Chocolatey");
            string v;
            if (!WingetEngine.IsChocoAvailableQuick()) TestMain.C("install Chocolatey", WingetEngine.InstallChocolatey(L, null));
            if (!TestMain.C("choco available", WingetEngine.IsChocoAvailable(out v), v)) return;
            TestMain.I("choco " + v);
            PackageCycle(WingetEngine.BuildVerifiedCatalog(), PkgManager.Chocolatey, "7zip.7zip");
        }

        // ------------------------------------------------------------------ edge / store
        private static void Edge()
        {
            TestMain.S("Microsoft Edge");
            string webview = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\EdgeWebView\Application");
            bool hadWebView = Directory.Exists(webview);
            string blocked = EdgeDeleteProbe();
            if (string.IsNullOrEmpty(AdvancedEngine.FindEdgeExePath())) { TestMain.I("Edge not present in this image"); }
            else if (blocked != null)
            {
                TestMain.I("Edge removal not testable here: Windows Sandbox's preinstalled Edge files cannot be deleted (" + blocked + ")");
            }
            else
            {
                TestMain.C("remove Edge", AdvancedEngine.RemoveEdge(L, null));
                TestMain.C("Edge gone", string.IsNullOrEmpty(AdvancedEngine.FindEdgeExePath()));
                TestMain.C("WebView2 untouched", !hadWebView || Directory.Exists(webview));
                TestMain.C("uninstall stub removed", !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SystemApps\Microsoft.MicrosoftEdge_8wekyb3d8bbwe\MicrosoftEdge.exe")) ||
                                                    Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SystemApps\Microsoft.MicrosoftEdge_8wekyb3d8bbwe")));
            }
            string v;
            if (WingetEngine.IsWingetAvailable(out v))
            {
                TestMain.C("reinstall Edge", AdvancedEngine.ReinstallEdge(L, null));
                TestMain.C("Edge back", !string.IsNullOrEmpty(AdvancedEngine.FindEdgeExePath()));
            }
            else TestMain.I("no winget: Edge reinstall not testable");
        }

        /// <summary>
        /// Windows Sandbox backs the preinstalled Edge files with the host's own copy: they cannot be renamed or deleted, so
        /// Microsoft's uninstaller retries every file for 10 minutes and fails. Returns why, or null when Edge can be removed.
        /// </summary>
        private static string EdgeDeleteProbe()
        {
            string exe = AdvancedEngine.FindEdgeExePath();
            if (string.IsNullOrEmpty(exe)) return null;
            string[] files;
            try { files = Directory.GetFiles(Path.GetDirectoryName(exe), "*", SearchOption.AllDirectories); } catch (Exception ex) { return ex.Message; }
            foreach (string f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".exe" || ext == ".dll") continue;
                string tmp = f + ".wfprobe";
                try { File.Move(f, tmp); File.Move(tmp, f); return null; }
                catch (Exception ex) { return Path.GetFileName(f) + ": " + ex.Message; }
            }
            return null;
        }

        private static void Store()
        {
            TestMain.S("Microsoft Store");
            bool inst = AdvancedEngine.IsStoreInstalled();
            TestMain.I("store installed=" + inst);
            Stopwatch sw = Stopwatch.StartNew();
            bool ok = AdvancedEngine.ReinstallStore(L, null);
            TestMain.I("store reinstall in sandbox: " + (ok ? "succeeded" : "not possible without Store infrastructure") + " in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            TestMain.C("store reinstall finishes in time", sw.Elapsed.TotalMinutes < 10);
            CloseWindows("WinStore.App");
        }

        // ------------------------------------------------------------------ command line
        private static int RunGui(string exe, string args, string outDir, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false; psi.RedirectStandardOutput = true; psi.CreateNoWindow = true;
            using (Process p = Process.Start(psi))
            {
                output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(30 * 60 * 1000)) { try { p.Kill(); } catch { } output += "\n<timeout>"; return -999; }
                return p.ExitCode;
            }
        }

        private static void CommandLine(string guiExe, string outDir)
        {
            TestMain.S("Command line");
            if (string.IsNullOrEmpty(guiExe) || !File.Exists(guiExe)) { TestMain.C("GUI exe given", false, guiExe); return; }
            string o;
            int rc = RunGui(guiExe, "--help", outDir, out o);
            TestMain.C("--help exits 0 and prints usage", rc == 0 && o.Contains("Usage:"), "rc=" + rc);
            rc = RunGui(guiExe, "--bogus", outDir, out o);
            TestMain.C("bad argument exits 2", rc == 2, "rc=" + rc);
            rc = RunGui(guiExe, "--apply-profile C:\\nope.json", outDir, out o);
            TestMain.C("missing profile exits 2", rc == 2, "rc=" + rc);

            rc = RunGui(guiExe, "--preset desktop --no-restore-point --log \"" + Path.Combine(outDir, "cli-preset.log") + "\"", outDir, out o);
            File.WriteAllText(Path.Combine(outDir, "cli-preset.txt"), o);
            TestMain.C("--preset desktop exits 0/3010", rc == 0 || rc == 3010, "rc=" + rc);
            List<TweakDefinition> list = TweaksEngine.BuildCatalog();
            ReservedStorage.Invalidate();
            TweaksEngine.RefreshLiveStates(list);
            foreach (TweakDefinition t in list)
                if (t.InRecommendedPreset && t.IsAvailable) TestMain.C("preset applied " + t.Id, t.IsCurrentlyApplied);

            rc = RunGui(guiExe, "--preset desktop", outDir, out o);
            TestMain.C("same preset again: nothing to do, exit 0", rc == 0 && o.Contains("Nothing to do"), "rc=" + rc);

            string profile = Path.Combine(outDir, "profile.json");
            File.WriteAllText(profile, "{ \"apps\": [], \"tweaks\": [\"clock_seconds\", \"reduce_telemetry\"] }");
            rc = RunGui(guiExe, "--apply-profile \"" + profile + "\" --no-restore-point", outDir, out o);
            TestMain.C("--apply-profile exits 0/3010", rc == 0 || rc == 3010, "rc=" + rc + " " + o);
            ReservedStorage.Invalidate();
            TweaksEngine.RefreshLiveStates(list);
            TestMain.C("profile tweak applied", TestMain.Find(list, "clock_seconds").IsCurrentlyApplied);

            rc = RunGui(guiExe, "--revert-all --log \"" + Path.Combine(outDir, "cli-revert.log") + "\"", outDir, out o);
            File.WriteAllText(Path.Combine(outDir, "cli-revert.txt"), o);
            TestMain.C("--revert-all exits 0/3010", rc == 0 || rc == 3010, "rc=" + rc);
            ReservedStorage.Invalidate(); // the CLI ran DISM in another process: do not trust this process's cached answer
            TweaksEngine.RefreshLiveStates(list);
            foreach (TweakDefinition t in list)
            {
                if (Stuck.Contains(t.Id) || !t.IsAvailable) continue;
                bool atDefault = t.IsCurrentlyApplied == t.DefaultWindowsState;
                // Settings this image ships "on" (e.g. Advertising ID off in Windows Sandbox) can be re-applied by Windows itself
                if (!atDefault && PreApplied.Contains(t.Id) && !Originals.AnyFor(t.Id))
                    TestMain.I("revert-all: " + t.Id + " is back at this image's own default (re-applied by Windows; WinForge holds no record)");
                else
                    TestMain.C("revert-all reached the Windows default: " + t.Id, atDefault);
            }
        }

        // ------------------------------------------------------------------ live ui
        private static void LiveUi(string outDir)
        {
            TestMain.S("Live window (real data, admin)");
            string shots = Path.Combine(outDir, "live");
            Directory.CreateDirectory(shots);
            using (MainForm f = new MainForm(new LaunchConfig()))
            {
                f.Show();
                ForgeContentPanel p = TestMain.Field<ForgeContentPanel>(f, "_content");
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < 180 && !(p.TweaksReady && p.FeaturesReady && p.WingetState >= 0))
                {
                    Application.DoEvents();
                    Thread.Sleep(50);
                }
                TestMain.C("background checks finish", p.TweaksReady && p.FeaturesReady && p.WingetState >= 0, sw.Elapsed.TotalSeconds + " s");
                for (int tab = 0; tab < 7; tab++)
                {
                    TestMain.Call(f, "SwitchTab", tab);
                    Application.DoEvents();
                    using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                        bmp.Save(Path.Combine(shots, "live-tab" + tab + ".png"), ImageFormat.Png);
                    }
                    TestMain.CheckZones("live tab" + tab, TestMain.Field<List<ClickZone>>(p, "_zones"), p.ClientSize.Width - 9, p.ClientSize.Height);
                }
                f.Close();
            }
        }

        private static void Leftovers()
        {
            TestMain.S("No WinForge original records left behind");
            TestMain.C("no DNS-over-HTTPS record", Originals.All(DnsEngine.DohRecordId, HKLM).Count == 0);
            foreach (TweakDefinition t in TestMain.AllOpSets())
            {
                if (PreApplied.Contains(t.Id) || t.DefaultWindowsState) continue;
                TestMain.C("no record for " + t.Id, !Originals.AnyFor(t.Id));
            }
        }
    }
}
