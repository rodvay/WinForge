// WinForge test runner.
//   WinForgeTests.exe unit  [outDir]                 safe on any PC: catalogs, exact-revert engine (own HKCU test key), parsers
//   WinForgeTests.exe ui    [outDir]                 renders every tab x language x DPI in demo mode, checks hit-zone layout
//   WinForgeTests.exe all   [outDir]                 unit + ui
//   WinForgeTests.exe integration <outDir> <gui.exe> [groups]   DESTRUCTIVE end-to-end run. Refuses to start outside Windows Sandbox.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinForge.Tests
{
    internal static class TestMain
    {
        private static int _pass, _fail, _info;
        private static readonly List<string> Failures = new List<string>();
        private static StreamWriter _report;
        private static string _section = "";

        private const RegistryHive HKCU = RegistryHive.CurrentUser;
        private const RegistryHive HKLM = RegistryHive.LocalMachine;
        private const string TestRoot = @"Software\WinForgeTest";

        // ------------------------------------------------------------------ harness
        private static void Out(string s)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + s;
            try { Console.WriteLine(line); } catch { }
            if (_report != null) { try { _report.WriteLine(line); _report.Flush(); } catch { } }
        }

        private static void Section(string name) { _section = name; Out("=== " + name + " ==="); }

        private static bool Check(string name, bool cond, string detail = null)
        {
            if (cond) { _pass++; return true; }
            _fail++;
            string msg = "FAIL [" + _section + "] " + name + (string.IsNullOrEmpty(detail) ? "" : " -> " + detail);
            Failures.Add(msg);
            Out(msg);
            return false;
        }

        private static void Info(string msg) { _info++; Out("INFO [" + _section + "] " + msg); }

        private static void Guard(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { Check(name + " threw no exception", false, ex.GetType().Name + ": " + ex.Message + " @ " + FirstFrame(ex)); }
        }

        private static string FirstFrame(Exception ex)
        {
            string st = ex.StackTrace ?? "";
            int nl = st.IndexOf('\n');
            return (nl > 0 ? st.Substring(0, nl) : st).Trim();
        }

        private static bool NonEmpty(params string[] v)
        {
            foreach (string s in v) if (string.IsNullOrEmpty(s) || s.Trim().Length == 0) return false;
            return true;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "all";
            string outDir = args.Length > 1 ? args[1] : Path.Combine(Environment.CurrentDirectory, "test-out");
            Directory.CreateDirectory(outDir);
            _report = new StreamWriter(Path.Combine(outDir, "results-" + mode + ".txt"), false, new UTF8Encoding(false));
            Log.SetFile(Path.Combine(outDir, "winforge-" + mode + ".log"));
            Out("WinForge " + AppInfo.Version + " tests, mode=" + mode + ", admin=" + WinNative.IsAdministrator() + ", user=" + Environment.UserName + ", os=" + Environment.OSVersion.Version);
            Stopwatch sw = Stopwatch.StartNew();

            try
            {
                if (mode == "unit" || mode == "all") RunUnit();
                if (mode == "ui" || mode == "all") RunUi(outDir);
                if (mode == "shots") RunShots(outDir);
                if (mode == "integration")
                {
                    if (!string.Equals(Environment.UserName, "WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase))
                    {
                        Out("REFUSED: the integration suite changes system settings and only runs inside Windows Sandbox.");
                        return 4;
                    }
                    Integration.Run(outDir, args.Length > 2 ? args[2] : null, args.Length > 3 ? args[3] : null);
                }
            }
            catch (Exception ex) { Check("runner completed", false, ex.ToString()); }

            Out("");
            Out(string.Format("RESULT: {0} passed, {1} failed, {2} info  ({3:0.0}s)", _pass, _fail, _info, sw.Elapsed.TotalSeconds));
            foreach (string f in Failures) Out("  " + f);
            _report.Dispose();
            return _fail == 0 ? 0 : 1;
        }

        internal static bool C(string name, bool cond, string detail = null) { return Check(name, cond, detail); }
        internal static void I(string msg) { Info(msg); }
        internal static void S(string name) { Section(name); }
        internal static void G(string name, Action a) { Guard(name, a); }
        internal static void O(string s) { Out(s); }

        // ================================================================== UNIT
        private static void RunUnit()
        {
            Guard("tweak catalog", TestTweakCatalog);
            Guard("op overlap", TestNoOverlappingOps);
            Guard("encode/decode", TestEncodeDecode);
            Guard("regop exact revert", TestRegOpExactRevert);
            Guard("transaction rollback", TestTransactionRollback);
            Guard("availability", TestAvailability);
            Guard("Windows settings store (CPSS)", TestCpss);
            Guard("settings pages", TestSettingsPages);
            Guard("config io", TestConfigIo);
            Guard("launch config", TestLaunchConfig);
            Guard("adobe hosts", TestAdobeHosts);
            Guard("app catalog", TestAppCatalog);
            Guard("bloat catalog", TestBloatCatalog);
            Guard("dns presets", TestDnsPresets);
            Guard("repairs/features", TestRepairsFeatures);
            Guard("localization", TestLocalization);
            Guard("exit codes", TestExitCodes);
            Guard("microwin", MicroWinTests.RunUnit);
            CleanupTestKeys();
        }

        private static void TestTweakCatalog()
        {
            Section("Tweak catalog");
            List<TweakDefinition> list = TweaksEngine.BuildCatalog();
            Check("catalog has at least 60 tweaks", list.Count >= 60, list.Count.ToString(CultureInfo.InvariantCulture));
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Regex idRx = new Regex("^[a-z0-9_]+$");
            int desktop = 0, laptop = 0;
            Dictionary<TweakCategory, int> perCat = new Dictionary<TweakCategory, int>();
            foreach (TweakDefinition t in list)
            {
                string n = t.Id ?? "(null id)";
                Check(n + ": unique id", ids.Add(t.Id ?? ""));
                Check(n + ": id format", idRx.IsMatch(t.Id ?? ""));
                Check(n + ": name in EN/TR/ZH", NonEmpty(t.NameEn, t.NameTr, t.NameZh));
                Check(n + ": description in EN/TR/ZH", NonEmpty(t.DescEn, t.DescTr, t.DescZh));
                Check(n + ": target hint", NonEmpty(t.TargetHint));
                Check(n + ": has operations", t.Ops.Count > 0);
                Check(n + ": delegates wired", t.CheckApplied != null && t.ApplyAction != null && t.RevertAction != null);
                bool anyAdmin = false;
                foreach (TweakOp op in t.Ops) { if (op.NeedsAdmin) anyAdmin = true; Check(n + ": op describes itself", NonEmpty(op.Describe())); }
                Check(n + ": RequiresAdmin derived from ops", t.RequiresAdmin == anyAdmin);
                if (t.Caution) Check(n + ": caution tweak is in no preset", !t.InRecommendedPreset && !t.InLaptopPreset);
                if (t.Category == TweakCategory.Advanced) Check(n + ": Advanced category is marked caution", t.Caution);
                if (t.InRecommendedPreset) desktop++;
                if (t.InLaptopPreset) laptop++;
                int c; perCat.TryGetValue(t.Category, out c); perCat[t.Category] = c + 1;
                try { t.CheckApplied(); } catch (Exception ex) { Check(n + ": CheckApplied does not throw", false, ex.Message); }
            }
            Check("desktop preset has >= 10 tweaks", desktop >= 10, desktop.ToString(CultureInfo.InvariantCulture));
            Check("laptop preset has >= 10 tweaks", laptop >= 10, laptop.ToString(CultureInfo.InvariantCulture));
            foreach (TweakCategory cat in Enum.GetValues(typeof(TweakCategory)))
                Check("category " + cat + " not empty", perCat.ContainsKey(cat));

            TweakDefinition hib = Find(list, "disable_hibernation");
            Check("disable_hibernation exists and is desktop-only", hib != null && hib.InRecommendedPreset && !hib.InLaptopPreset);
            TweakDefinition hp = Find(list, "high_perf_power"), up = Find(list, "ultimate_perf_power");
            Check("power plans exist", hp != null && up != null);
            if (hp != null && up != null)
                Check("power plans never both in one preset", !(hp.InRecommendedPreset && up.InRecommendedPreset) && !(hp.InLaptopPreset && up.InLaptopPreset));
            foreach (KeyValuePair<string, string[]> kv in TweaksEngine.IdAliases)
                foreach (string target in kv.Value)
                    Check("alias " + kv.Key + " -> " + target + " exists", Find(list, target) != null);
            foreach (string sv in TweaksEngine.SafeManualServices)
            {
                string l = sv.ToLowerInvariant();
                Check("services_manual never touches " + sv, l != "wuauserv" && l != "bits" && l != "usosvc" && l != "windefend" && l != "mpssvc" && l != "audiosrv" && l != "dhcp" && l != "dnscache");
            }

            Check("demo tweak ids exist", Find(list, "show_file_ext") != null && Find(list, "dark_mode") != null && Find(list, "classic_context_menu") != null &&
                  Find(list, "disable_bing_search") != null && Find(list, "enable_game_mode") != null && Find(list, "disable_ad_id") != null &&
                  Find(list, "services_manual") != null && Find(list, "explorer_this_pc") != null && Find(list, "taskbar_end_task") != null);
        }

        private static List<int[]> Permutations(int n)
        {
            List<int[]> r = new List<int[]>();
            Permute(new List<int>(), n, r);
            return r;
        }

        private static void Permute(List<int> prefix, int n, List<int[]> r)
        {
            if (prefix.Count == n) { r.Add(prefix.ToArray()); return; }
            for (int i = 0; i < n; i++)
                if (!prefix.Contains(i)) { prefix.Add(i); Permute(prefix, n, r); prefix.RemoveAt(prefix.Count - 1); }
        }

        internal static TweakDefinition Find(List<TweakDefinition> list, string id)
        {
            foreach (TweakDefinition t in list) if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        internal static List<TweakDefinition> AllOpSets()
        {
            List<TweakDefinition> sets = TweaksEngine.BuildCatalog();
            sets.Add(UpdatesAndRepairEngine.OpsRecommended());
            sets.Add(UpdatesAndRepairEngine.OpsNoDrivers());
            sets.Add(UpdatesAndRepairEngine.OpsNoReboot());
            sets.Add(UpdatesAndRepairEngine.OpsDisable());
            sets.Add(AdvancedEngine.DefenderOps());
            return sets;
        }

        private static void TestNoOverlappingOps()
        {
            Section("No two tweaks own the same setting");
            List<TweakDefinition> sets = AllOpSets();
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TweakDefinition t in sets) Check("unique id across tweaks and op-sets: " + t.Id, ids.Add(t.Id));

            Dictionary<string, string> regOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<KeyValuePair<string, int>>> bits = new Dictionary<string, List<KeyValuePair<string, int>>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> svcOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> taskOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int regCount = 0;
            foreach (TweakDefinition t in sets)
            {
                HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (TweakOp op in t.Ops)
                {
                    RegOp r = op as RegOp;
                    if (r != null)
                    {
                        regCount++;
                        string key = RegRoot.HiveTag(r.Hive) + "\\" + r.Path.Trim('\\') + "|" + (r.Name ?? "");
                        Check(t.Id + ": registry value listed once in its own op list (" + key + ")", r.Mode == RegOpMode.SettingsPageToken || own.Add(key));
                        if (r.Mode == RegOpMode.SettingsPageToken) key += "|token:" + r.Token;
                        if (r.Mode == RegOpMode.BitsOn)
                        {
                            List<KeyValuePair<string, int>> l;
                            if (!bits.TryGetValue(key, out l)) { l = new List<KeyValuePair<string, int>>(); bits[key] = l; }
                            foreach (KeyValuePair<string, int> e in l)
                                if (e.Key != t.Id && (e.Value & r.Mask) != 0)
                                    Info("shared bits on " + key + ": " + e.Key + " (0x" + e.Value.ToString("X") + ") / " + t.Id + " (0x" + r.Mask.ToString("X") + ") — covered by the overlapping-bitmask revert test");
                            l.Add(new KeyValuePair<string, int>(t.Id, r.Mask));
                            Check("bitmask value not also set whole: " + key, !regOwner.ContainsKey(key));
                            continue;
                        }
                        string owner;
                        if (regOwner.TryGetValue(key, out owner) && owner != t.Id)
                            Check("registry value owned by one tweak: " + key, false, owner + " and " + t.Id);
                        else regOwner[key] = t.Id;
                        Check("whole value not also used as bitmask: " + key, !bits.ContainsKey(key));
                        continue;
                    }
                    SvcOp s = op as SvcOp;
                    if (s != null)
                    {
                        string owner;
                        if (svcOwner.TryGetValue(s.Service, out owner) && owner != t.Id) Check("service owned by one tweak: " + s.Service, false, owner + " and " + t.Id);
                        else svcOwner[s.Service] = t.Id;
                        continue;
                    }
                    TaskOp k = op as TaskOp;
                    if (k != null)
                    {
                        string owner;
                        if (taskOwner.TryGetValue(k.TaskPath, out owner) && owner != t.Id) Check("task owned by one tweak: " + k.TaskPath, false, owner + " and " + t.Id);
                        else taskOwner[k.TaskPath] = t.Id;
                    }
                }
            }
            Info(regCount + " registry ops, " + svcOwner.Count + " services, " + taskOwner.Count + " scheduled tasks across " + sets.Count + " tweaks/op-sets");
        }

        private static void TestEncodeDecode()
        {
            Section("Original-value encoding");
            object[][] cases = new object[][]
            {
                new object[] { RegistryValueKind.DWord, 0 }, new object[] { RegistryValueKind.DWord, -1 }, new object[] { RegistryValueKind.DWord, int.MaxValue },
                new object[] { RegistryValueKind.QWord, long.MaxValue }, new object[] { RegistryValueKind.QWord, -5L },
                new object[] { RegistryValueKind.String, "" }, new object[] { RegistryValueKind.String, "ünïcödé ÇĞİŞ 中文 \"q\" ;:" },
                new object[] { RegistryValueKind.ExpandString, "%SystemRoot%\\x" },
                new object[] { RegistryValueKind.MultiString, new string[0] }, new object[] { RegistryValueKind.MultiString, new string[] { "" } },
                new object[] { RegistryValueKind.MultiString, new string[] { "a", "", "b c" } },
                new object[] { RegistryValueKind.Binary, new byte[0] }, new object[] { RegistryValueKind.Binary, new byte[] { 0, 1, 255 } },
                new object[] { RegistryValueKind.None, new byte[] { 9 } }
            };
            foreach (object[] c in cases)
            {
                RegistryValueKind k = (RegistryValueKind)c[0];
                string payload = RegRoot.Encode(true, k, c[1]);
                RegistryValueKind dk; object dv;
                bool ok = RegRoot.Decode(payload, out dk, out dv);
                Check("roundtrip " + k + " " + Describe(c[1]), ok && dk == k && SameValue(c[1], dv), payload);
            }
            RegistryValueKind ak; object av;
            Check("ABSENT decodes to 'no value'", !RegRoot.Decode(RegRoot.Absent, out ak, out av));
            Check("NOKEY decodes to 'no value'", !RegRoot.Decode(RegRoot.NoKey, out ak, out av) && !RegRoot.Decode(RegRoot.NoKey + ":3", out ak, out av));
            Check("ValuesEqual DWORD -1 == 0xFFFFFFFF", RegRoot.ValuesEqual(-1, 0xFFFFFFFFu));
            Check("ValuesEqual 1 != 2", !RegRoot.ValuesEqual(1, 2));
            Check("ValuesEqual binary", RegRoot.ValuesEqual(new byte[] { 1, 2 }, new byte[] { 1, 2 }) && !RegRoot.ValuesEqual(new byte[] { 1 }, new byte[] { 2 }));
            Check("ParentPath", RegRoot.ParentPath(@"A\B\C") == @"A\B" && RegRoot.ParentPath("A") == "");
        }

        internal static string Describe(object v)
        {
            if (v == null) return "(null)";
            string[] a = v as string[];
            if (a != null) return "[" + string.Join("|", a) + "](" + a.Length + ")";
            byte[] b = v as byte[];
            if (b != null) return "bytes(" + b.Length + ")";
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        internal static bool SameValue(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            string[] sa = a as string[], sb = b as string[];
            if (sa != null || sb != null)
            {
                if (sa == null || sb == null || sa.Length != sb.Length) return false;
                for (int i = 0; i < sa.Length; i++) if (sa[i] != sb[i]) return false;
                return true;
            }
            byte[] ba = a as byte[], bb = b as byte[];
            if (ba != null || bb != null)
            {
                if (ba == null || bb == null || ba.Length != bb.Length) return false;
                for (int i = 0; i < ba.Length; i++) if (ba[i] != bb[i]) return false;
                return true;
            }
            return string.Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        /// <summary>Exact raw state of a value: "<nokey>", "<absent>" or the kind-tagged payload.</summary>
        internal static string Raw(RegistryHive h, string path, string name)
        {
            RegistryValueKind k; object v;
            if (RegRoot.TryRead(h, path, name, out k, out v)) return RegRoot.Encode(true, k, v);
            return RegRoot.KeyExists(h, path) ? "<absent>" : "<nokey>";
        }

        private static void RawSet(RegistryHive h, string path, string name, RegistryValueKind k, object v)
        {
            using (RegistryKey root = RegRoot.Open(h))
            using (RegistryKey key = root.CreateSubKey(path))
                key.SetValue(name, v, k);
        }

        private static RegOp MakeReg(string path, string name, RegistryValueKind kind, object value, object def, RegOpMode mode, int mask)
        {
            RegOp o = new RegOp();
            o.Hive = HKCU; o.Path = path; o.Name = name; o.Kind = kind; o.Value = value; o.Default = def; o.Mode = mode; o.Mask = mask;
            return o;
        }

        private static void TestRegOpExactRevert()
        {
            Section("Exact 1:1 revert (HKCU test key)");
            CleanupTestKeys();
            string deep = TestRoot + @"\A\B\C";

            // nested keys that did not exist are removed again
            RegOp op = MakeReg(deep, "V", RegistryValueKind.DWord, 1, null, RegOpMode.SetValue, 0);
            Check("absent value: not applied", !op.IsApplied());
            Check("apply into 4 missing keys", op.Apply("t_nokey") && op.IsApplied());
            Check("original recorded", Originals.AnyFor("t_nokey"));
            Check("revert", op.Revert("t_nokey"));
            Check("all 4 created keys removed", !RegRoot.KeyExists(HKCU, TestRoot), Raw(HKCU, TestRoot, ""));
            Check("record cleared after revert", !Originals.AnyFor("t_nokey"));

            // value kinds are restored exactly
            object[][] originals = new object[][]
            {
                new object[] { RegistryValueKind.DWord, 5 }, new object[] { RegistryValueKind.String, "x y" },
                new object[] { RegistryValueKind.ExpandString, "%TEMP%\\wf" }, new object[] { RegistryValueKind.QWord, 1234567890123L },
                new object[] { RegistryValueKind.MultiString, new string[0] }, new object[] { RegistryValueKind.MultiString, new string[] { "a", "b" } },
                new object[] { RegistryValueKind.Binary, new byte[] { 1, 2, 3 } }
            };
            int i = 0;
            foreach (object[] o in originals)
            {
                string id = "t_kind" + (i++);
                RawSet(HKCU, TestRoot, "K", (RegistryValueKind)o[0], o[1]);
                string before = Raw(HKCU, TestRoot, "K");
                RegOp w = MakeReg(TestRoot, "K", RegistryValueKind.DWord, 77, 0, RegOpMode.SetValue, 0);
                Check(id + " apply over " + o[0], w.Apply(id) && w.IsApplied());
                Check(id + " revert", w.Revert(id));
                Check(id + " exact original " + o[0] + " restored", Raw(HKCU, TestRoot, "K") == before, before + " vs " + Raw(HKCU, TestRoot, "K"));
            }

            // existing key, absent value -> value removed again, key kept
            RegRoot.Delete(HKCU, TestRoot, "K");
            RegOp a = MakeReg(TestRoot, "K", RegistryValueKind.String, "on", null, RegOpMode.SetValue, 0);
            Check("absent value apply", a.Apply("t_absent"));
            Check("absent value revert", a.Revert("t_absent") && Raw(HKCU, TestRoot, "K") == "<absent>" && RegRoot.KeyExists(HKCU, TestRoot));

            // DeleteValue keeps REG_EXPAND_SZ unexpanded
            RawSet(HKCU, TestRoot, "D", RegistryValueKind.ExpandString, "%USERPROFILE%\\x");
            RegOp d = MakeReg(TestRoot, "D", RegistryValueKind.DWord, null, null, RegOpMode.DeleteValue, 0);
            Check("delete-value apply", d.Apply("t_del") && d.IsApplied() && Raw(HKCU, TestRoot, "D") == "<absent>");
            Check("delete-value revert restores unexpanded REG_EXPAND_SZ", d.Revert("t_del") && Raw(HKCU, TestRoot, "D") == "EX:%USERPROFILE%\\x", Raw(HKCU, TestRoot, "D"));

            // bitmask ops only touch their own bits
            RawSet(HKCU, TestRoot, "B", RegistryValueKind.DWord, 0x10);
            RegOp b = MakeReg(TestRoot, "B", RegistryValueKind.DWord, null, null, RegOpMode.BitsOn, 0x3);
            Check("bits apply", b.Apply("t_bits") && Raw(HKCU, TestRoot, "B") == "DW:19");
            RawSet(HKCU, TestRoot, "B", RegistryValueKind.DWord, 0x13 | 0x100);
            Check("bits revert keeps foreign bits", b.Revert("t_bits") && Raw(HKCU, TestRoot, "B") == "DW:272", Raw(HKCU, TestRoot, "B"));
            RegRoot.Delete(HKCU, TestRoot, "B");
            Check("bits apply on absent", b.Apply("t_bits2") && Raw(HKCU, TestRoot, "B") == "DW:3");
            Check("bits revert to absent", b.Revert("t_bits2") && Raw(HKCU, TestRoot, "B") == "<absent>");

            // overlapping bitmask tweaks (Prefer IPv4 0x20, Disable Teredo 0x01, Disable IPv6 0xFF share DisabledComponents):
            // every apply order x every revert order x 3 starting values must end at the exact original, and tweaks that are
            // still applied must stay applied after each single revert
            int[] masks = { 0x20, 0x01, 0xFF };
            List<int[]> perms = Permutations(3);
            int bitCases = 0, bitBad = 0;
            foreach (int startVal in new int[] { -1, 0x1, 0x40 })
                foreach (int[] ap in perms)
                    foreach (int[] rv in perms)
                    {
                        string bk = TestRoot + @"\Bits";
                        RegRoot.DeleteTree(HKCU, bk);
                        if (startVal >= 0) RawSet(HKCU, bk, "M", RegistryValueKind.DWord, startVal);
                        else RawSet(HKCU, bk, "Other", RegistryValueKind.DWord, 0);
                        string orig = Raw(HKCU, bk, "M");
                        RegOp[] ops = new RegOp[3];
                        for (int q = 0; q < 3; q++) ops[q] = MakeReg(bk, "M", RegistryValueKind.DWord, null, null, RegOpMode.BitsOn, masks[q]);
                        bool good = true;
                        foreach (int q in ap) good &= ops[q].Apply("t_bits_" + q);
                        for (int q = 0; q < 3; q++) good &= ops[q].IsApplied();
                        bool[] active = { true, true, true };
                        foreach (int q in rv)
                        {
                            good &= ops[q].Revert("t_bits_" + q);
                            active[q] = false;
                            for (int z = 0; z < 3; z++) if (active[z]) good &= ops[z].IsApplied();
                        }
                        good &= Raw(HKCU, bk, "M") == orig;
                        for (int q = 0; q < 3; q++) good &= !Originals.AnyFor("t_bits_" + q);
                        bitCases++;
                        if (!good)
                        {
                            bitBad++;
                            if (bitBad <= 5) Check("shared bitmask case start " + orig + " apply " + string.Join("", Array.ConvertAll(ap, x => x.ToString())) +
                                                   " revert " + string.Join("", Array.ConvertAll(rv, x => x.ToString())), false, "ended at " + Raw(HKCU, bk, "M"));
                        }
                    }
            Check("all " + bitCases + " shared-bitmask order cases restore exactly", bitBad == 0, bitBad + " bad");
            for (int q = 0; q < 3; q++) RegRoot.DeleteTree(HKCU, @"Software\WinForge\Originals\t_bits_" + q);

            // reverting a tweak that was never applied by WinForge must not strip bits another applied tweak needs
            RegRoot.DeleteTree(HKCU, TestRoot + @"\Bits");
            RawSet(HKCU, TestRoot + @"\Bits", "Other", RegistryValueKind.DWord, 0);
            RegOp v6 = MakeReg(TestRoot + @"\Bits", "M", RegistryValueKind.DWord, null, null, RegOpMode.BitsOn, 0xFF);
            RegOp p4 = MakeReg(TestRoot + @"\Bits", "M", RegistryValueKind.DWord, null, null, RegOpMode.BitsOn, 0x20);
            v6.Apply("t_bits_0");
            Check("bit of an implied tweak reads as applied", p4.IsApplied());
            Check("reverting the implied tweak keeps the other tweak intact", p4.Revert("t_bits_1") && v6.IsApplied() && Raw(HKCU, TestRoot + @"\Bits", "M") == "DW:255");
            Check("final revert removes the value", v6.Revert("t_bits_0") && Raw(HKCU, TestRoot + @"\Bits", "M") == "<absent>");

            // the first original wins (never overwritten by a second apply)
            RawSet(HKCU, TestRoot, "S", RegistryValueKind.DWord, 7);
            RegOp s = MakeReg(TestRoot, "S", RegistryValueKind.DWord, 1, 0, RegOpMode.SetValue, 0);
            s.Apply("t_once");
            RawSet(HKCU, TestRoot, "S", RegistryValueKind.DWord, 9);
            s.Apply("t_once");
            Check("second apply keeps the first original", s.Revert("t_once") && Raw(HKCU, TestRoot, "S") == "DW:7", Raw(HKCU, TestRoot, "S"));

            // without a record the documented Windows default is used
            RegOp def = MakeReg(TestRoot, "F", RegistryValueKind.DWord, 1, 0, RegOpMode.SetValue, 0);
            RawSet(HKCU, TestRoot, "F", RegistryValueKind.DWord, 1);
            Check("revert without record writes the default", def.Revert("t_def") && Raw(HKCU, TestRoot, "F") == "DW:0");
            RegOp defNull = MakeReg(TestRoot, "G", RegistryValueKind.DWord, 1, null, RegOpMode.SetValue, 0);
            RawSet(HKCU, TestRoot, "G", RegistryValueKind.DWord, 1);
            Check("revert without record and null default deletes", defNull.Revert("t_def2") && Raw(HKCU, TestRoot, "G") == "<absent>");
            // without a record, a value that is not in the tweak's state is never touched by a revert
            RawSet(HKCU, TestRoot, "H", RegistryValueKind.DWord, 5);
            RegOp foreign = MakeReg(TestRoot, "H", RegistryValueKind.DWord, 1, 0, RegOpMode.SetValue, 0);
            Check("revert without record leaves a foreign value alone", foreign.Revert("t_def3") && Raw(HKCU, TestRoot, "H") == "DW:5");
            RawSet(HKCU, TestRoot, "I", RegistryValueKind.String, "keep");
            RegOp delForeign = MakeReg(TestRoot, "I", RegistryValueKind.String, null, "x", RegOpMode.DeleteValue, 0);
            Check("delete-value revert without record keeps an existing value", delForeign.Revert("t_def4") && Raw(HKCU, TestRoot, "I") == "SZ:keep");
            RegOp absentOk = MakeReg(TestRoot, "J", RegistryValueKind.DWord, 0, 1, RegOpMode.SetValue, 0);
            absentOk.AbsentMatches = true;
            Check("absent-matches revert without record writes the default", absentOk.Revert("t_def5") && Raw(HKCU, TestRoot, "J") == "DW:1");
            CleanupTestKeys();
        }

        private static void TestTransactionRollback()
        {
            Section("Transactional apply");
            CleanupTestKeys();
            RegOp first = MakeReg(TestRoot + @"\Txn", "T1", RegistryValueKind.DWord, 1, null, RegOpMode.SetValue, 0);
            CustomOp failing = TweaksEngine.Custom(false, "always fails", delegate { return false; }, delegate(string id) { return false; }, delegate(string id) { return true; });
            TweakDefinition t = TweaksEngine.MakeOpSet("t_txn", "txn", first, failing);
            Check("op-set without admin ops is not admin", !t.RequiresAdmin);
            Check("apply reports failure", !t.ApplyAction());
            Check("first step rolled back", Raw(HKCU, TestRoot + @"\Txn", "T1") == "<nokey>", Raw(HKCU, TestRoot + @"\Txn", "T1"));
            Check("no original left behind", !Originals.AnyFor("t_txn"));

            CustomOp ok = TweaksEngine.Custom(false, "ok", delegate { return true; }, delegate(string id) { return true; }, delegate(string id) { return true; });
            TweakDefinition t2 = TweaksEngine.MakeOpSet("t_txn2", "txn2", MakeReg(TestRoot + @"\Txn", "T2", RegistryValueKind.DWord, 1, null, RegOpMode.SetValue, 0), ok);
            Check("full apply", t2.ApplyAction() && t2.CheckApplied());
            Check("full revert", t2.RevertAction() && !t2.CheckApplied() && !RegRoot.KeyExists(HKCU, TestRoot));

            List<TweakDefinition> one = new List<TweakDefinition>();
            one.Add(TweaksEngine.MakeOpSet("t_txn3", "txn3", MakeReg(TestRoot, "T3", RegistryValueKind.DWord, 1, null, RegOpMode.SetValue, 0)));
            TweaksEngine.RefreshLiveStates(one);
            one[0].DesiredState = true;
            TweakApplyResult r = TweaksEngine.ApplyPendingChanges(one, false, null);
            Check("ApplyPendingChanges applies", r.AppliedCount == 1 && r.FailedCount == 0 && one[0].IsCurrentlyApplied);
            one[0].DesiredState = false;
            r = TweaksEngine.ApplyPendingChanges(one, false, null);
            Check("ApplyPendingChanges reverts", r.RevertedCount == 1 && !one[0].IsCurrentlyApplied && !RegRoot.KeyExists(HKCU, TestRoot));

            TweakDefinition adminOnly = TweaksEngine.MakeOpSet("t_adm", "adm", TweaksEngine.Dw(HKLM, @"SOFTWARE\WinForgeTest", "X", 1, null));
            Check("HKLM op-set requires admin", adminOnly.RequiresAdmin);
            List<TweakDefinition> two = new List<TweakDefinition>(); two.Add(adminOnly);
            adminOnly.DesiredState = true; adminOnly.IsCurrentlyApplied = false;
            r = TweaksEngine.ApplyPendingChanges(two, false, null);
            Check("admin tweak skipped without admin", r.SkippedAdminCount == 1 && r.AppliedCount == 0);
            CleanupTestKeys();
        }

        private static void TestAvailability()
        {
            Section("Tweaks that cannot work on this PC, Sandbox regressions");
            CleanupTestKeys();
            bool applied = false;
            CustomOp marker = TweaksEngine.Custom(false, "marker", delegate { return applied; }, delegate(string id) { applied = true; return true; }, delegate(string id) { applied = false; return true; });
            TweakDefinition na = TweaksEngine.MakeOpSet("t_na", "na", marker);
            na.OnlyIf(delegate { return false; }, "not here", "burada yok", "此处不可用");
            List<TweakDefinition> one = new List<TweakDefinition>(); one.Add(na);
            TweaksEngine.RefreshLiveStates(one);
            Check("unavailable tweak detected", !na.IsAvailable && !na.IsCurrentlyApplied);
            na.DesiredState = true;
            Check("unavailable tweak never counts as pending", !na.IsChangePending);
            TweakApplyResult r = TweaksEngine.ApplyPendingChanges(one, true, null);
            Check("unavailable tweak is skipped, never applied", !applied && r.AppliedCount == 0 && r.FailedCount == 0 && r.SkippedUnavailableCount == 1);
            Check("states re-read after the skip", !na.DesiredState && !na.IsCurrentlyApplied);
            na.Available = delegate { throw new InvalidOperationException("probe"); };
            TweaksEngine.RefreshLiveStates(one);
            Check("a failing availability probe counts as available", na.IsAvailable);
            na.Available = delegate { return true; };
            TweaksEngine.RefreshLiveStates(one);
            na.DesiredState = true;
            r = TweaksEngine.ApplyPendingChanges(one, true, null);
            Check("available again: applied", applied && r.AppliedCount == 1 && na.IsCurrentlyApplied);
            na.DesiredState = false;
            r = TweaksEngine.ApplyPendingChanges(one, true, null);
            Check("available again: reverted", !applied && r.RevertedCount == 1 && !na.IsCurrentlyApplied);

            List<TweakDefinition> cat = TweaksEngine.BuildCatalog();
            TweakDefinition store = Find(cat, "disable_store_search");
            Check("Store search tweak declares when it is unavailable", store.Available != null && NonEmpty(store.NaEn, store.NaTr, store.NaZh));
            Info("Microsoft Store search tweak available here: " + store.Available());
            int withAvail = 0;
            foreach (TweakDefinition tw in cat) if (tw.Available != null) { withAvail++; Check(tw.Id + ": unavailable reason in 3 languages", NonEmpty(tw.NaEn, tw.NaTr, tw.NaZh)); }
            Info(withAvail + " tweak(s) can report 'not available'");

            // Windows Sandbox regressions (see tests\IntegrationTests.cs)
            SpiBoolOp snap = null;
            foreach (TweakOp op in Find(cat, "disable_snap").Ops) if (op is SpiBoolOp) snap = (SpiBoolOp)op;
            Check("SPI_SETWINARRANGING passes its value in uiParam (pvParam is ignored)", snap != null && snap.SetAction == 0x0083 && snap.ViaUiParam);
            TweakDefinition tele = Find(cat, "disable_telemetry");
            int diagIdx = -1, lastPolicy = -1;
            for (int i = 0; i < tele.Ops.Count; i++)
            {
                SvcOp so = tele.Ops[i] as SvcOp; RegOp ro = tele.Ops[i] as RegOp;
                if (so != null && so.Service == "DiagTrack") { diagIdx = i; Check("DiagTrack is started again on revert", so.StartOnRevert); }
                if (ro != null && ro.Name == "AllowTelemetry") lastPolicy = i;
            }
            Check("DiagTrack is reverted (started) before the AllowTelemetry values are removed", diagIdx > lastPolicy && lastPolicy >= 0);
            Check("hibernation: this PC's firmware is queried", true, "S4=" + Hibernation.FirmwareSupports() + " off=" + Hibernation.IsOff());
            if (!Hibernation.IsOff()) Check("hibernation on: restore without a record changes nothing", Hibernation.Restore("t_na"));

            Dictionary<string, int> fs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            UpdatesAndRepairEngine.ParseDismFeatureTable(
                "Feature Name                                | State\r\n" +
                "------------------------------------------- | --------\r\n" +
                "NetFx3                                      | Enabled\r\n" +
                "Microsoft-Windows-Subsystem-Linux           | Disable Pending\r\n" +
                "Containers-DisposableClientVM               | Enable Pending\r\n" +
                "WindowsMediaPlayer                          | Disabled with Payload Removed\r\n" +
                "Printing-PrintToPDFServices-Features        | Disabled\r\n" +
                "The operation completed successfully.\r\n", fs);
            Check("DISM feature table parsed (fallback when WMI is broken)", fs.Count == 5 && fs["NetFx3"] == 1 && fs["Microsoft-Windows-Subsystem-Linux"] == 2 &&
                  fs["Containers-DisposableClientVM"] == 1 && fs["WindowsMediaPlayer"] == 2 && fs["Printing-PrintToPDFServices-Features"] == 2, fs.Count.ToString(CultureInfo.InvariantCulture));
            CleanupTestKeys();
        }

        private static volatile bool _cpssRun, _cpssStubborn;
        private static int _cpssWrites;

        /// <summary>Windows 11's settings store (CPSS) projects some privacy settings into their old registry values. A stand-in
        /// thread behaves like Windows (store value wins; an empty store copies the old value) to prove that a revert puts both
        /// back and that they stay that way.</summary>
        private static void TestCpss()
        {
            Section("Windows settings store (CPSS)");
            Check("CPSS: hive prefixes are stripped", Cpss.Bare(@"HKEY_LOCAL_MACHINE\Software\X\") == @"Software\X" && Cpss.Bare(@"Software\Y") == @"Software\Y" && Cpss.Bare(@"\HKCU\Z") == "Z");
            if (RegRoot.KeyExists(RegistryHive.LocalMachine, Cpss.DefsRoot + @"\DevicePolicy"))
            {
                string tel = Cpss.SettingFor(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry");
                Check("CPSS: diagnostic data level (HKLM) is a store setting", tel == "AllowTelemetry", tel);
                Check("CPSS: advertising ID (HKCU) is a store setting", Cpss.SettingFor(HKCU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled") == "AdvertisingInfo");
                Check("CPSS: typing data (HKCU) is a store setting", Cpss.SettingFor(HKCU, @"Software\Microsoft\Input\TIPC", "Enabled") == "ImproveInkingAndTyping");
                Check("CPSS: an ordinary value is not", Cpss.SettingFor(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt") == null);
                List<string> mapped = new List<string>();
                foreach (TweakDefinition tw in TweaksEngine.BuildCatalog())
                    foreach (TweakOp op in tw.Ops)
                    {
                        RegOp r = op as RegOp;
                        string s = r == null ? null : Cpss.SettingFor(r.Hive, r.Path, r.Name);
                        if (s != null) mapped.Add(tw.Id + "->" + s);
                    }
                Check("CPSS: the telemetry, advertising ID and tailored experience values are recognised", mapped.Count >= 5, string.Join(", ", mapped.ToArray()));
            }
            else Info("CPSS: this Windows has no settings store (it arrived with Windows 11 24H2)");

            RegistryHive oldHive = Cpss.DefsHive; string oldDefs = Cpss.DefsRoot, oldStore = Cpss.StoreRoot; int oldSettle = Cpss.SettleMs;
            string root = TestRoot + @"\cpss";
            string legacy = root + @"\legacy";
            Thread projector = null;
            try
            {
                Cpss.DefsHive = HKCU; Cpss.DefsRoot = root + @"\defs"; Cpss.StoreRoot = root + @"\Store"; Cpss.SettleMs = 600;
                string def = Cpss.DefsRoot + @"\UserPolicy\TestSetting";
                RegRoot.Write(HKCU, def, "LegacyProjection", RegistryValueKind.DWord, 1);
                RegRoot.Write(HKCU, def, "LegacyKeyName", RegistryValueKind.String, "Level");
                RegRoot.Write(HKCU, def, "StaticMigrationPath", RegistryValueKind.String, @"HKEY_CURRENT_USER\" + legacy);
                Check("CPSS sim: mapping found from the definition", Cpss.SettingFor(HKCU, legacy, "Level") == "TestSetting");
                string store = Cpss.StorePath("TestSetting");
                RegRoot.Write(HKCU, legacy, "keep", RegistryValueKind.DWord, 5);
                _cpssRun = true; _cpssStubborn = false; _cpssWrites = 0;
                projector = new Thread(delegate()
                {
                    while (_cpssRun)
                    {
                        try
                        {
                            RegistryValueKind k; object sv, lv;
                            bool hasStore = RegRoot.TryRead(HKCU, store, "Value", out k, out sv);
                            bool hasLegacy = RegRoot.TryRead(HKCU, legacy, "Level", out k, out lv);
                            if (_cpssStubborn) { if (!hasLegacy || !RegRoot.ValuesEqual(lv, 0)) { RegRoot.Write(HKCU, legacy, "Level", RegistryValueKind.DWord, 0); Interlocked.Increment(ref _cpssWrites); } }
                            else if (hasStore && (!hasLegacy || !RegRoot.ValuesEqual(lv, sv))) { RegRoot.Write(HKCU, legacy, "Level", RegistryValueKind.DWord, sv); Interlocked.Increment(ref _cpssWrites); }
                            else if (!hasStore && hasLegacy) { RegRoot.Write(HKCU, store, "Value", RegistryValueKind.DWord, lv); Interlocked.Increment(ref _cpssWrites); }
                        }
                        catch { }
                        Thread.Sleep(15);
                    }
                });
                projector.IsBackground = true;
                projector.Start();
                RegistryValueKind kk; object vv;

                // control: the stand-in really writes a deleted value back from the store, like Windows does
                RegRoot.Write(HKCU, store, "Value", RegistryValueKind.DWord, 0);
                Thread.Sleep(150);
                RegRoot.Delete(HKCU, legacy, "Level");
                Thread.Sleep(250);
                Check("CPSS sim control: a plain delete is written back from the store", RegRoot.TryRead(HKCU, legacy, "Level", out kk, out vv) && (int)vv == 0);
                RegRoot.DeleteTree(HKCU, store); RegRoot.Delete(HKCU, legacy, "Level");
                Thread.Sleep(150);

                // A: nothing set (fresh Windows): Windows copies the tweak's value into the store; revert removes both
                RegOp op = TweaksEngine.Dw(HKCU, legacy, "Level", 0, null);
                Check("CPSS sim A: apply", op.Apply("t_cpss"));
                Thread.Sleep(300);
                Check("CPSS sim A: store recorded as absent", Originals.Get("t_cpss", HKCU, Cpss.RecordName("TestSetting")) == RegRoot.Absent);
                Check("CPSS sim A: Windows copied the value into its store, tweak applied", RegRoot.TryRead(HKCU, store, "Value", out kk, out vv) && (int)vv == 0 && op.IsApplied());
                Check("CPSS sim A: revert", op.Revert("t_cpss"));
                Thread.Sleep(500);
                Check("CPSS sim A: old value stays removed", !RegRoot.TryRead(HKCU, legacy, "Level", out kk, out vv));
                Check("CPSS sim A: store removed again (it did not exist)", !RegRoot.KeyExists(HKCU, store));
                Check("CPSS sim A: other values untouched", RegRoot.TryRead(HKCU, legacy, "keep", out kk, out vv) && (int)vv == 5);
                Check("CPSS sim A: records cleared", !Originals.AnyFor("t_cpss"));

                // B: set before (e.g. by the privacy page of Windows setup): the tweak sticks while applied, revert restores both
                RegRoot.Write(HKCU, store, "Value", RegistryValueKind.DWord, 1);
                RegRoot.Write(HKCU, store + @"\SecurityApplied", "x", RegistryValueKind.String, "keep");
                RegRoot.Write(HKCU, legacy, "Level", RegistryValueKind.DWord, 1);
                Thread.Sleep(150);
                string storeBefore = RegRoot.SnapshotKey(HKCU, store);
                Check("CPSS sim B: apply", op.Apply("t_cpss"));
                Thread.Sleep(400);
                Check("CPSS sim B: the new value sticks (store follows it)", op.IsApplied() && RegRoot.TryRead(HKCU, store, "Value", out kk, out vv) && (int)vv == 0);
                Check("CPSS sim B: revert", op.Revert("t_cpss"));
                Thread.Sleep(500);
                Check("CPSS sim B: old value back to 1", RegRoot.TryRead(HKCU, legacy, "Level", out kk, out vv) && (int)vv == 1);
                Check("CPSS sim B: store back exactly", RegRoot.SameKeySnapshot(RegRoot.SnapshotKey(HKCU, store), storeBefore) && RegRoot.KeyExists(HKCU, store + @"\SecurityApplied"));
                Check("CPSS sim B: records cleared", !Originals.AnyFor("t_cpss"));

                // C: no record (set by an older tool), revert to the Windows default: the store value goes too
                RegRoot.Write(HKCU, store, "Value", RegistryValueKind.DWord, 0);
                RegRoot.Write(HKCU, legacy, "Level", RegistryValueKind.DWord, 0);
                Thread.Sleep(150);
                Check("CPSS sim C: default revert", op.IsApplied() && op.Revert("t_cpss2"));
                Thread.Sleep(400);
                Check("CPSS sim C: old value and store value both gone", !RegRoot.TryRead(HKCU, legacy, "Level", out kk, out vv) && !RegRoot.TryRead(HKCU, store, "Value", out kk, out vv));

                // D: a Windows that keeps writing its value back: the revert reports failure and keeps its records for a retry
                RegRoot.DeleteTree(HKCU, store);
                Thread.Sleep(100);
                Check("CPSS sim D: apply", op.Apply("t_cpss3"));
                Thread.Sleep(300);
                _cpssStubborn = true;
                Stopwatch dsw = Stopwatch.StartNew();
                Check("CPSS sim D: revert reports the failure", !op.Revert("t_cpss3"), dsw.ElapsedMilliseconds + " ms");
                Check("CPSS sim D: records kept for a retry", Originals.AnyFor("t_cpss3"));
                _cpssStubborn = false;
                Thread.Sleep(100);
                RegRoot.DeleteTree(HKCU, store); RegRoot.Delete(HKCU, legacy, "Level");
                Thread.Sleep(100);
                Check("CPSS sim D: the retry succeeds once Windows settles", op.Revert("t_cpss3") && !Originals.AnyFor("t_cpss3"));
                Info("CPSS stand-in wrote " + _cpssWrites + " value(s)");
            }
            finally
            {
                _cpssRun = false;
                if (projector != null) projector.Join(2000);
                Cpss.DefsHive = oldHive; Cpss.DefsRoot = oldDefs; Cpss.StoreRoot = oldStore; Cpss.SettleMs = oldSettle;
                RegRoot.DeleteTree(HKCU, root);
                foreach (string id in new string[] { "t_cpss", "t_cpss2", "t_cpss3" }) RegRoot.DeleteTree(HKCU, @"Software\WinForge\Originals\" + id);
            }
        }

        internal static void CleanupTestKeys()
        {
            RegRoot.DeleteTree(HKCU, TestRoot);
            foreach (string id in new string[] { "t_nokey", "t_absent", "t_del", "t_bits", "t_bits2", "t_once", "t_def", "t_def2", "t_def3", "t_def4", "t_def5", "t_txn", "t_txn2", "t_txn3", "t_bits_0", "t_bits_1", "t_bits_2", "t_kind0", "t_kind1", "t_kind2", "t_kind3", "t_kind4", "t_kind5", "t_kind6", "t_na", "t_doh", "t_cpss", "t_cpss2", "t_cpss3" })
                RegRoot.DeleteTree(HKCU, @"Software\WinForge\Originals\" + id);
            RegRoot.DeleteKeyIfEmpty(HKCU, @"Software\WinForge\Originals");
        }

        private static void TestSettingsPages()
        {
            Section("Settings page visibility tokens");
            string next;
            Check("add to empty", SettingsPages.TryAdd("", "home", out next) && next == "hide:home", next);
            Check("add to existing", SettingsPages.TryAdd("hide:a;b", "home", out next) && SettingsPages.Contains(next, "home") && SettingsPages.Contains(next, "a"), next);
            Check("showonly lists are never modified", !SettingsPages.TryAdd("showonly:display", "home", out next));
            Check("remove last token -> empty", SettingsPages.Remove("hide:home", "home") == "");
            string rem = SettingsPages.Remove("hide:a;home;b", "home");
            Check("remove keeps the rest", SettingsPages.Contains(rem, "a") && SettingsPages.Contains(rem, "b") && !SettingsPages.Contains(rem, "home"), rem);
        }

        private static void TestConfigIo()
        {
            Section("Profile import / export");
            List<WingetAppItem> apps = WingetEngine.BuildVerifiedCatalog();
            List<TweakDefinition> tweaks = TweaksEngine.BuildCatalog();
            foreach (TweakDefinition t in tweaks) t.DesiredState = false;
            apps[0].Selected = true; apps[5].Selected = true;
            Find(tweaks, "dark_mode").DesiredState = true;
            Find(tweaks, "disable_telemetry").DesiredState = true;
            string json = WinForgeConfigIo.SerializeProfile(apps, tweaks);
            Check("export has version", json.Contains("\"winforge_version\": \"" + AppInfo.Version + "\""));

            List<WingetAppItem> apps2 = WingetEngine.BuildVerifiedCatalog();
            List<TweakDefinition> tw2 = TweaksEngine.BuildCatalog();
            foreach (TweakDefinition t in tw2) t.DesiredState = false;
            Find(tw2, "show_file_ext").DesiredState = true; // unrelated pending choice must survive import
            int ac, tc;
            Check("import parses", WinForgeConfigIo.ApplySerializedProfile(json, apps2, tw2, true, out ac, out tc));
            Check("import selects the 2 apps", ac == 2 && apps2[0].Selected && apps2[5].Selected, ac.ToString(CultureInfo.InvariantCulture));
            Check("import queues the 2 tweaks", tc == 2 && Find(tw2, "dark_mode").DesiredState && Find(tw2, "disable_telemetry").DesiredState);
            Check("import never reverts unlisted tweaks", Find(tw2, "show_file_ext").DesiredState);

            List<TweakDefinition> tw3 = TweaksEngine.BuildCatalog();
            foreach (TweakDefinition t in tw3) t.DesiredState = false;
            WinForgeConfigIo.ApplySerializedProfile("{\"tweaks\": [\"reduce_telemetry\", \"verbose_boot_bsod\"]}", null, tw3, true, out ac, out tc);
            Check("v2 aliases map to v3 ids", Find(tw3, "disable_telemetry").DesiredState && Find(tw3, "verbose_logon").DesiredState && Find(tw3, "verbose_bsod").DesiredState);

            List<TweakDefinition> tw4 = TweaksEngine.BuildCatalog();
            foreach (TweakDefinition t in tw4) t.DesiredState = false;
            WinForgeConfigIo.ApplySerializedProfile("{\"tweaks\": [\"disable_telemetry\"]}", null, tw4, false, out ac, out tc);
            Check("admin tweaks are not queued without admin", !Find(tw4, "disable_telemetry").DesiredState || !Find(tw4, "disable_telemetry").RequiresAdmin);

            HashSet<string> parsed = WinForgeConfigIo.ParseJsonStringArray("{ \"apps\" : [ \"a\\\"b\", \"c\\\\d\" , \"e\" ] }", "apps");
            Check("JSON string escapes", parsed.Contains("a\"b") && parsed.Contains("c\\d") && parsed.Contains("e") && parsed.Count == 3, string.Join(",", new List<string>(parsed).ToArray()));
            Check("empty JSON rejected", !WinForgeConfigIo.ApplySerializedProfile("{}", apps2, tw2, true, out ac, out tc));
            Check("garbage rejected", !WinForgeConfigIo.ApplySerializedProfile("not json", apps2, tw2, true, out ac, out tc));
        }

        private static void TestLaunchConfig()
        {
            Section("Command line parsing");
            LaunchConfig c = LaunchConfig.Parse(new string[0]);
            Check("no args -> GUI", !c.IsHeadless && c.Error == null);
            c = LaunchConfig.Parse(new string[] { "--tab", "3", "--lang", "TR" });
            Check("--tab/--lang", c.InitialTab == 3 && c.ForceLang == "tr" && !c.IsHeadless);
            c = LaunchConfig.Parse(new string[] { "--tab", "6" });
            Check("--tab 6 (MicroWin)", c.InitialTab == 6);
            c = LaunchConfig.Parse(new string[] { "--tab", "9" });
            Check("--tab out of range ignored", c.InitialTab == 0 && c.Error == null);
            c = LaunchConfig.Parse(new string[] { "--preset", "Desktop", "--no-restore-point", "--log", "x.log" });
            Check("--preset desktop", c.IsHeadless && c.Preset == "desktop" && c.NoRestorePoint && c.LogFile == "x.log");
            c = LaunchConfig.Parse(new string[] { "--preset", "recommended" });
            Check("--preset recommended alias", c.Preset == "desktop");
            c = LaunchConfig.Parse(new string[] { "--preset", "laptop" });
            Check("--preset laptop", c.Preset == "laptop");
            c = LaunchConfig.Parse(new string[] { "--preset", "turbo" });
            Check("unknown preset is an error", c.Error != null && c.IsHeadless);
            c = LaunchConfig.Parse(new string[] { "--bogus" });
            Check("unknown argument is an error", c.Error != null);
            c = LaunchConfig.Parse(new string[] { "--apply-profile" });
            Check("missing value is an error", c.Error != null);
            c = LaunchConfig.Parse(new string[] { "/?" });
            Check("/? shows help", c.ShowHelp && c.IsHeadless);
            c = LaunchConfig.Parse(new string[] { "--revert-all" });
            Check("--revert-all", c.RevertAll && c.IsHeadless);
            c = LaunchConfig.Parse(new string[] { "--demo" });
            Check("--demo", c.DemoMode && !c.IsHeadless);
        }

        private static void TestAdobeHosts()
        {
            Section("Adobe hosts list");
            string raw = "# comment\r\n0.0.0.0 ic.adobe.io\r\n127.0.0.1 lm.licenses.adobe.com # note\r\n0.0.0.0 ic.adobe.io\r\n" +
                         "0.0.0.0 ocsp.digicert.com\r\n0.0.0.0 1.2.3.4\r\n0.0.0.0 adobe\r\n   0.0.0.0    cc-api-data.adobe.io   \r\nnonsense line\r\n";
            List<string> f = AdobeHosts.FilterList(raw);
            Check("keeps adobe hosts, dedupes, drops others", f.Count == 3 && f.Contains("ic.adobe.io") && f.Contains("lm.licenses.adobe.com") && f.Contains("cc-api-data.adobe.io"),
                string.Join(",", f.ToArray()));
            string text = "127.0.0.1 localhost\r\n" + AdobeHosts.Begin + "\r\n0.0.0.0 ic.adobe.io\r\n" + AdobeHosts.End + "\r\n# tail\r\n";
            string removed = AdobeHosts.RemoveBlock(text);
            Check("block removed exactly", removed == "127.0.0.1 localhost\r\n# tail\r\n", removed.Replace("\r", "\\r").Replace("\n", "\\n"));
            Check("no block -> unchanged", AdobeHosts.RemoveBlock("a\r\nb") == "a\r\nb");
        }

        private static void TestAppCatalog()
        {
            Section("App catalog (WinGet + Chocolatey)");
            List<WingetAppItem> apps = WingetEngine.BuildVerifiedCatalog();
            Check("at least 100 apps", apps.Count >= 100, apps.Count.ToString(CultureInfo.InvariantCulture));
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> choco = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Regex wingetRx = new Regex(@"^[A-Za-z0-9][A-Za-z0-9.\-+_]*\.[A-Za-z0-9.\-+_]+$");
            Regex storeRx = new Regex(@"^[0-9A-Z]{12}$");
            Regex chocoRx = new Regex(@"^[a-z0-9][a-z0-9.\-]*$");
            int chocoCount = 0;
            foreach (WingetAppItem a in apps)
            {
                string n = "app " + a.Id;
                Check(n + ": unique id", ids.Add(a.Id));
                bool store = storeRx.IsMatch(a.Id);
                Check(n + ": id format", store || wingetRx.IsMatch(a.Id));
                Check(n + ": source", store ? a.Source == "msstore" : a.Source == "winget", a.Source);
                Check(n + ": name and tags", NonEmpty(a.Name, a.TagEn, a.TagTr, a.TagZh));
                if (!string.IsNullOrEmpty(a.ChocoId))
                {
                    chocoCount++;
                    Check(n + ": choco id format", chocoRx.IsMatch(a.ChocoId), a.ChocoId);
                    Check(n + ": choco id unique", choco.Add(a.ChocoId), a.ChocoId);
                    Check(n + ": supported by choco", a.SupportedBy(PkgManager.Chocolatey) && a.IdFor(PkgManager.Chocolatey) == a.ChocoId);
                }
                else Check(n + ": not offered on choco", !a.SupportedBy(PkgManager.Chocolatey));
                Check(n + ": always supported by winget", a.SupportedBy(PkgManager.Winget));
                foreach (string verb in new string[] { "install", "uninstall", "upgrade" })
                {
                    string args = WingetEngine.BuildWingetArgs(verb, a);
                    Check(n + ": " + verb + " args exact id", args.StartsWith(verb + " ", StringComparison.Ordinal) && args.Contains("--id \"" + a.Id + "\"") && args.Contains("--exact"), args);
                    if (verb == "install") Check(n + ": install args pin source", args.Contains("--source " + a.Source), args);
                }
            }
            Check("most apps are on Chocolatey too", chocoCount >= apps.Count / 2, chocoCount.ToString(CultureInfo.InvariantCulture));
            foreach (AppGroup g in Enum.GetValues(typeof(AppGroup)))
            {
                int c = 0; foreach (WingetAppItem a in apps) if (a.Group == g) c++;
                Check("group " + g + " not empty", c > 0);
                Check("group " + g + " named in 3 languages", NonEmpty(WingetEngine.GetGroupName(g, "en"), WingetEngine.GetGroupName(g, "tr"), WingetEngine.GetGroupName(g, "zh")));
            }
        }

        private static void TestBloatCatalog()
        {
            Section("Debloat catalog");
            List<BloatAppItem> list = DebloatEngine.BuildCatalog();
            Check("at least 40 entries", list.Count >= 40, list.Count.ToString(CultureInfo.InvariantCulture));
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] never = { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.VCLibs", "Microsoft.UI.Xaml", "Microsoft.NET.Native",
                               "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl",
                               "MicrosoftWindows.Client.CBS", "MicrosoftWindows.Client.Core", "MicrosoftWindows.Client.FileExp", "MicrosoftWindows.Client.LKG",
                               "MicrosoftWindows.Client.OOBE", "MicrosoftWindows.Client.Photon", "Microsoft.Windows.CloudExperienceHost", "Microsoft.WindowsAppRuntime",
                               "Microsoft.Services.Store.Engagement" };
            foreach (BloatAppItem b in list)
            {
                string n = "bloat " + b.PackageName;
                Check(n + ": unique", names.Add(b.PackageName));
                Check(n + ": names and notes", NonEmpty(b.NameEn, b.NameTr, b.NameZh, b.NoteEn, b.NoteTr, b.NoteZh));
                foreach (string p in never) Check(n + ": not a protected system package (" + p + ")", !b.PackageName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                if (b.PackageName.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0 || b.PackageName.IndexOf("WebExperience", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    b.PackageName.IndexOf("GamingApp", StringComparison.OrdinalIgnoreCase) >= 0)
                    Check(n + ": gaming / widgets are never pre-selected", !b.DefaultSafeBloat);
            }
            string script = DebloatEngine.BuildRemoveScript("Pub.App'x", true);
            Check("admin removal covers all users + provisioned", script.Contains("-AllUsers") && script.Contains("Remove-AppxProvisionedPackage"));
            Check("package names are quoted safely", script.Contains("Pub.App''x") && !script.Contains("Pub.App'x'"), script);
            string userScript = DebloatEngine.BuildRemoveScript("Pub.App", false);
            Check("non-admin removal stays per-user", !userScript.Contains("Remove-AppxProvisionedPackage"));
        }

        private static void TestDnsPresets()
        {
            Section("DNS presets");
            List<DnsPreset> list = DnsEngine.BuildPresets();
            Check("10 presets (DHCP, Fastest, 8 providers)", list.Count == 10, list.Count.ToString(CultureInfo.InvariantCulture));
            HashSet<string> ids = new HashSet<string>(), prim = new HashSet<string>();
            int dhcp = 0, fastest = 0;
            List<string> bench = new List<string>();
            foreach (DnsPreset p in list)
            {
                Check(p.Id + ": unique id", ids.Add(p.Id));
                Check(p.Id + ": names/tags", NonEmpty(p.NameEn, p.NameTr, p.NameZh, p.TagEn, p.TagTr, p.TagZh));
                if (p.BenchmarkEligible) bench.Add(p.Id);
                if (p.IsDhcp) { dhcp++; Check("dhcp has no addresses or DoH", p.Addresses().Count == 0 && p.DohTemplate.Length == 0); continue; }
                if (p.IsFastest) { fastest++; Check("fastest has no addresses or DoH of its own", p.Addresses().Count == 0 && p.DohTemplate.Length == 0 && !p.BenchmarkEligible); continue; }
                IPAddress ip;
                Check(p.Id + ": IPv4 valid", IPAddress.TryParse(p.PrimaryV4, out ip) && IPAddress.TryParse(p.SecondaryV4, out ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                Check(p.Id + ": primary IPv4 unique (detection)", prim.Add(p.PrimaryV4));
                Check(p.Id + ": IPv6 valid", IPAddress.TryParse(p.PrimaryV6, out ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 &&
                                             IPAddress.TryParse(p.SecondaryV6, out ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6);
                Check(p.Id + ": 4 canonical addresses", p.Addresses().Count == 4 && p.Addresses()[0] == p.PrimaryV4 && p.Addresses()[2] == DnsEngine.NormalizeIp(p.PrimaryV6));
                Uri u;
                Check(p.Id + ": DoH template is an https URL", Uri.TryCreate(p.DohTemplate, UriKind.Absolute, out u) && u.Scheme == "https" && u.AbsolutePath == "/dns-query", p.DohTemplate);
            }
            Check("exactly one DHCP preset", dhcp == 1);
            Check("exactly one Fastest preset", fastest == 1);
            Check("benchmark candidates are Cloudflare and Google (as in WinUtil)", bench.Count == 2 && bench.Contains("cloudflare") && bench.Contains("google"), string.Join(",", bench.ToArray()));

            // the exact templates WinUtil's dns.json registers
            Dictionary<string, string> winutil = new Dictionary<string, string>();
            winutil["google"] = "https://dns.google/dns-query";
            winutil["cloudflare"] = "https://cloudflare-dns.com/dns-query";
            winutil["cloudflare_sec"] = "https://security.cloudflare-dns.com/dns-query";
            winutil["cloudflare_family"] = "https://family.cloudflare-dns.com/dns-query";
            winutil["opendns"] = "https://doh.opendns.com/dns-query";
            winutil["quad9"] = "https://dns.quad9.net/dns-query";
            winutil["adguard"] = "https://dns.adguard-dns.com/dns-query";
            winutil["adguard_family"] = "https://family.adguard-dns.com/dns-query";
            foreach (KeyValuePair<string, string> kv in winutil)
            {
                DnsPreset p = list.Find(x => x.Id == kv.Key);
                Check("DoH template of " + kv.Key + " matches WinUtil", p != null && p.DohTemplate == kv.Value, p == null ? "missing" : p.DohTemplate);
            }

            Check("normalize IPv6", DnsEngine.NormalizeIp("2606:4700:4700:0:0:0:0:1111") == "2606:4700:4700::1111");
            Check("normalize IPv4 with spaces", DnsEngine.NormalizeIp(" 1.1.1.1 ") == "1.1.1.1");
            Check("normalize rejects junk", DnsEngine.NormalizeIp("dns.google") == "" && DnsEngine.NormalizeIp(null) == "");

            byte[] q = DnsEngine.BuildQuery(0x1234, "www.microsoft.com");
            byte[] expect = new byte[] { 0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0,
                3, (byte)'w', (byte)'w', (byte)'w', 9, (byte)'m', (byte)'i', (byte)'c', (byte)'r', (byte)'o', (byte)'s', (byte)'o', (byte)'f', (byte)'t',
                3, (byte)'c', (byte)'o', (byte)'m', 0, 0x00, 0x01, 0x00, 0x01 };
            bool same = q.Length == expect.Length;
            for (int i = 0; same && i < q.Length; i++) same = q[i] == expect[i];
            Check("DNS query packet is exact", same, BitConverter.ToString(q));
            Stopwatch sw = Stopwatch.StartNew();
            Check("unroutable server = unreachable", DnsEngine.MeasureLatencyMs("192.0.2.1", 1, 300) == DnsEngine.Unreachable);
            Check("invalid server = unreachable at once", DnsEngine.MeasureLatencyMs("not-an-ip", 3, 300) == DnsEngine.Unreachable);
            Check("benchmark timeout is honoured", sw.ElapsedMilliseconds < 3000, sw.ElapsedMilliseconds + " ms");
            Guard("live DNS latency (read-only)", delegate
            {
                int cf = DnsEngine.MeasureLatencyMs("1.1.1.1", 3, 1500), gg = DnsEngine.MeasureLatencyMs("8.8.8.8", 3, 1500);
                Info("latency Cloudflare=" + cf + " ms, Google=" + gg + " ms");
                Check("latency is positive or unreachable", cf > 0 && gg > 0);
                DnsPreset best = DnsEngine.ResolveFastest(null);
                Check("fastest picks a benchmark candidate (or none when blocked)",
                      best == null ? (cf == DnsEngine.Unreachable && gg == DnsEngine.Unreachable) : best.BenchmarkEligible);
            });

            // DoH helpers
            Check("adapter DoH key (IPv4)", DnsEngine.IfDohKey("{G}", "1.1.1.1") == @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\{G}\DohInterfaceSettings\Doh\1.1.1.1");
            Check("adapter DoH key (IPv6)", DnsEngine.IfDohKey("{G}", "2620:fe::fe").EndsWith(@"\DohInterfaceSettings\Doh6\2620:fe::fe", StringComparison.Ordinal));
            DohServerEntry se = new DohServerEntry();
            se.Template = "https://x.example/dns-query?a=1|b"; se.AllowFallbackToUdp = true; se.AutoUpgrade = false;
            DohServerEntry back = DnsEngine.DecodeServer(DnsEngine.EncodeServer(se));
            Check("DoH server record round trip", back != null && back.Template == se.Template && back.AllowFallbackToUdp && !back.AutoUpgrade);
            Check("absent DoH server record", DnsEngine.EncodeServer(null) == RegRoot.Absent && DnsEngine.DecodeServer(RegRoot.Absent) == null);
            se.Template = "https://it's.example/dns-query";
            string add = DnsEngine.PsSetServer("1.2.3.4", se, false), set = DnsEngine.PsSetServer("1.2.3.4", se, true), rem = DnsEngine.PsRemoveServer("1.2.3.4");
            Check("PowerShell add/set/remove commands", add.Contains("Add-DnsClientDohServerAddress -ServerAddress '1.2.3.4'") && set.Contains("Set-DnsClientDohServerAddress") &&
                  add.Contains("-AllowFallbackToUdp $true -AutoUpgrade $false") && rem.Contains("Remove-DnsClientDohServerAddress -ServerAddress '1.2.3.4' -Confirm:$false") &&
                  rem.Contains("if (Get-DnsClientDohServerAddress"), add);
            Check("PowerShell quoting of templates", add.Contains("'https://it''s.example/dns-query'"));

            // exact key snapshot / restore (test key in HKCU)
            string k = TestRoot + @"\doh\1.1.1.1";
            RegRoot.DeleteTree(HKCU, TestRoot + @"\doh");
            Check("snapshot of a missing key", DnsEngine.SerializeKey(HKCU, k) == RegRoot.Absent);
            RawSet(HKCU, k, "DohFlags", RegistryValueKind.QWord, 17L);
            RawSet(HKCU, k, "DohTemplate", RegistryValueKind.String, "https://dns.google/dns-query");
            RawSet(HKCU, k, "odd|name:x", RegistryValueKind.MultiString, new string[] { "a|b", "c:d" });
            RawSet(HKCU, k, "bin", RegistryValueKind.Binary, new byte[] { 1, 2, 255 });
            RawSet(HKCU, k, "exp", RegistryValueKind.ExpandString, "%SystemRoot%\\x");
            RawSet(HKCU, k, "dw", RegistryValueKind.DWord, -1);
            string[] names = new string[] { "DohFlags", "DohTemplate", "odd|name:x", "bin", "exp", "dw" };
            Dictionary<string, string> orig = new Dictionary<string, string>();
            foreach (string n in names) orig[n] = Raw(HKCU, k, n);
            string snap = DnsEngine.SerializeKey(HKCU, k);
            RawSet(HKCU, k, "DohFlags", RegistryValueKind.QWord, 1L);
            RegRoot.Delete(HKCU, k, "DohTemplate");
            RawSet(HKCU, k, "extra", RegistryValueKind.String, "new");
            RawSet(HKCU, k, "dw", RegistryValueKind.String, "type changed");
            Check("restore key", DnsEngine.RestoreKey(HKCU, k, snap));
            bool exact = Raw(HKCU, k, "extra") == "<absent>";
            foreach (string n in names) exact &= Raw(HKCU, k, n) == orig[n];
            Check("restore puts back every value and kind exactly, removes added ones", exact);
            Check("restore of a key that did not exist deletes it", DnsEngine.RestoreKey(HKCU, k, RegRoot.Absent) && !RegRoot.KeyExists(HKCU, k));
            Check("unreadable snapshot is never restored", !DnsEngine.RestoreKey(HKCU, k, null));
            RegRoot.DeleteTree(HKCU, TestRoot + @"\doh");

            // Windows' DoH list keys: the cmdlets' Flags=0 and empty leftover keys are put back exactly
            RegistryHive dlh = DnsEngine.DohListHive; string dlr = DnsEngine.DohListRoot;
            try
            {
                DnsEngine.DohListHive = HKCU; DnsEngine.DohListRoot = TestRoot + @"\dohlist";
                string cfk = DnsEngine.DohListRoot + @"\1.1.1.1";
                RawSet(HKCU, cfk, "Template", RegistryValueKind.String, "https://cloudflare-dns.com/dns-query");
                RawSet(HKCU, DnsEngine.DohListRoot + @"\2A10:50C0::AD1:FF", "Template", RegistryValueKind.String, "x");
                Check("DoH list key found by address (any spelling)", DnsEngine.DohListKey("2a10:50c0::ad1:ff") == DnsEngine.DohListRoot + @"\2A10:50C0::AD1:FF");
                Check("DoH list key of a new address uses the canonical name", DnsEngine.DohListKey("2a10:50c0:0::ad2:ff") == DnsEngine.DohListRoot + @"\2a10:50c0::ad2:ff");
                string cfSnap = RegRoot.SnapshotKey(HKCU, DnsEngine.DohListKey("1.1.1.1"));
                string agSnap = RegRoot.SnapshotKey(HKCU, DnsEngine.DohListKey("94.140.14.14"));
                Check("absent DoH list key recorded as absent", agSnap == RegRoot.Absent);
                RawSet(HKCU, cfk, "Template", RegistryValueKind.String, "https://other/dns-query");
                RawSet(HKCU, cfk, "Flags", RegistryValueKind.QWord, 0L);                 // what Set-DnsClientDohServerAddress leaves
                RegRoot.Write(HKCU, DnsEngine.DohListRoot + @"\94.140.14.14", "Template", RegistryValueKind.String, "ag");
                RegRoot.Delete(HKCU, DnsEngine.DohListRoot + @"\94.140.14.14", "Template"); // what Remove-DnsClientDohServerAddress leaves
                Check("DoH list key restore", DnsEngine.RestoreDohListKey("1.1.1.1", cfSnap) && DnsEngine.RestoreDohListKey("94.140.14.14", agSnap));
                Check("built-in entry exact again (template back, no Flags value)", Raw(HKCU, cfk, "Flags") == "<absent>" && Raw(HKCU, cfk, "Template") == "SZ:https://cloudflare-dns.com/dns-query");
                Check("empty leftover key of a removed entry deleted", !RegRoot.KeyExists(HKCU, DnsEngine.DohListRoot + @"\94.140.14.14"));
                Check("other entries untouched", RegRoot.KeyExists(HKCU, DnsEngine.DohListRoot + @"\2A10:50C0::AD1:FF"));
                Check("unreadable DoH list snapshot never restored", !DnsEngine.RestoreDohListKey("1.1.1.1", null));
            }
            finally { DnsEngine.DohListHive = dlh; DnsEngine.DohListRoot = dlr; RegRoot.DeleteTree(HKCU, TestRoot + @"\dohlist"); }

            // record listing
            Originals.SaveOnce("t_doh", HKCU, "srv|1.1.1.1", "A");
            Originals.SaveOnce("t_doh", HKCU, "ifk|{G}", "0101");
            List<KeyValuePair<string, string>> all = Originals.All("t_doh", HKCU);
            Check("Originals.All lists every record", all.Count == 2 && all.Exists(x => x.Key == "ifk|{G}" && x.Value == "0101"));
            Originals.Remove("t_doh", HKCU, "srv|1.1.1.1");
            Originals.Remove("t_doh", HKCU, "ifk|{G}");
            Check("records removed", Originals.All("t_doh", HKCU).Count == 0);

            Guard("live DNS status", delegate
            {
                LiveDnsStatus st = DnsEngine.ReadLiveDnsStatus(list);
                Info("adapters=" + st.ActiveAdapters.Count + " primary='" + st.PrimaryAdapterName + "' active=" + st.ActivePresetId + " doh supported=" + st.DohSupported + " active=" + st.DohActive);
                Check("adapter ids resolve for every active adapter", DnsEngine.AdapterIds(st.ActiveAdapters).Count == st.ActiveAdapters.Count);
                Check("no DoH record left on this PC", Originals.All(DnsEngine.DohRecordId, RegistryHive.LocalMachine).Count == 0);
            });

            UserPrefs up = UserPrefs.Parse(new string[] { "Language=tr", "Doh=0", "junk", "=x" });
            Check("prefs parse", up.Language == "tr" && !up.Doh);
            UserPrefs up2 = UserPrefs.Parse(up.Serialize().Split(new string[] { Environment.NewLine }, StringSplitOptions.None));
            Check("prefs round trip", up2.Language == "tr" && !up2.Doh);
            Check("DoH is on by default (as in WinUtil)", UserPrefs.Parse(new string[] { "Language=en" }).Doh && new UserPrefs().Doh);
        }

        private static void TestSignatures()
        {
            string detail;
            string self = Assembly.GetExecutingAssembly().Location;
            Check("unsigned file is refused", !Authenticode.IsMicrosoftSigned(self, out detail) && Authenticode.Verify(self) != 0, detail);
            Check("missing file is refused", !Authenticode.IsMicrosoftSigned(Path.Combine(Path.GetTempPath(), "wf-none-" + Guid.NewGuid().ToString("N") + ".exe"), out detail));
            string signed = null;
            foreach (string c in new string[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "MRT.exe") })
                if (File.Exists(c) && Authenticode.SignerSubject(c).Length > 0) { signed = c; break; }
            if (signed == null) { Info("no embedded-signed Microsoft file found here; the positive case runs in the Sandbox (Autologon)"); return; }
            Check("embedded Microsoft signature accepted: " + Path.GetFileName(signed), Authenticode.IsMicrosoftSigned(signed, out detail), detail);
            if (new FileInfo(signed).Length > 64L * 1024 * 1024) return;
            string dir = Path.Combine(Path.GetTempPath(), "WinForgeTest-sig-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string copy = Path.Combine(dir, Path.GetFileName(signed));
                File.Copy(signed, copy);
                Check("an exact copy is still trusted", Authenticode.Verify(copy) == 0);
                byte[] b = File.ReadAllBytes(copy);
                b[b.Length / 3] ^= 0x5A;
                File.WriteAllBytes(copy, b);
                Check("a tampered copy is refused", !Authenticode.IsMicrosoftSigned(copy, out detail) && Authenticode.Verify(copy) != 0, detail);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        private static void TestRepairsFeatures()
        {
            Section("Repairs, features, shortcuts");
            List<RepairActionItem> reps = UpdatesAndRepairEngine.BuildRepairActions();
            HashSet<string> ids = new HashSet<string>();
            bool hasRp = false;
            foreach (RepairActionItem r in reps)
            {
                Check("repair " + r.Id + ": unique", ids.Add(r.Id));
                Check("repair " + r.Id + ": texts", NonEmpty(r.NameEn, r.NameTr, r.NameZh, r.DescEn, r.DescTr, r.DescZh, r.CommandHint));
                Check("repair " + r.Id + ": runnable", r.Run != null);
                if (r.Id == "restore_point") { hasRp = true; Check("restore point needs admin", r.RequiresAdmin); }
            }
            Check("restore_point repair exists", hasRp);
            Check(">= 13 repairs", reps.Count >= 13, reps.Count.ToString(CultureInfo.InvariantCulture));
            RepairActionItem al = reps.Find(x => x.Id == "autologon");
            Check("AutoLogon (Sysinternals) repair exists, needs admin", al != null && al.RequiresAdmin && al.CommandHint.Contains("live.sysinternals.com"));
            Check("AutoLogon downloads Microsoft's official tool", AutoLogonTool.Url == "https://live.sysinternals.com/Autologon.exe");
            Check("AutoLogon is kept in WinForge's own folder", AutoLogonTool.ExePath.StartsWith(AppInfo.DataDir, StringComparison.OrdinalIgnoreCase));
            TestSignatures();

            // Disk Cleanup: only system caches and logs, never the user's files or what Windows needs to roll back or reset
            foreach (string pc in UpdatesAndRepairEngine.ProtectedCleanupCategories)
                Check("disk cleanup never selects " + pc, !UpdatesAndRepairEngine.IsSafeCleanupCategory(pc));
            Check("disk cleanup selects Update Cleanup and Temporary Files (any case)", UpdatesAndRepairEngine.IsSafeCleanupCategory("Update Cleanup") && UpdatesAndRepairEngine.IsSafeCleanupCategory("temporary files"));
            Check("disk cleanup: an unknown category is not selected", !UpdatesAndRepairEngine.IsSafeCleanupCategory("Some App Cache"));
            UpdatesAndRepairEngine.CleanupSample cs0 = UpdatesAndRepairEngine.SampleCleanup();
            Check("disk cleanup activity can be measured", cs0 != null && cs0.CpuTicks >= 0 && cs0.IoOps >= 0, "pids=" + cs0.Pids);
            Func<string, long, long, UpdatesAndRepairEngine.CleanupSample> smp = delegate(string pids, long cpuMs, long ioOps)
            {
                UpdatesAndRepairEngine.CleanupSample x = new UpdatesAndRepairEngine.CleanupSample();
                x.Pids = pids; x.CpuTicks = cpuMs * TimeSpan.TicksPerMillisecond; x.IoOps = ioOps; return x;
            };
            Check("hang: no work for 4 minutes is idle", UpdatesAndRepairEngine.CleanupIdle(smp("8044", 500, 900), smp("8044", 500, 900), 240000));
            Check("hang: a little background noise (1 s CPU, 100 file ops in 4 min) is still idle", UpdatesAndRepairEngine.CleanupIdle(smp("8044,4524", 500, 900), smp("8044,4524", 1500, 1000), 240000));
            Check("work: steady 1.5 % CPU (component clean-up) is not idle", !UpdatesAndRepairEngine.CleanupIdle(smp("8044,4524", 0, 0), smp("8044,4524", 3600, 0), 240000));
            Check("work: deleting files (1,000 file ops) is not idle", !UpdatesAndRepairEngine.CleanupIdle(smp("8044", 0, 0), smp("8044", 0, 1000), 240000));
            Check("work: a process starting or ending is not idle", !UpdatesAndRepairEngine.CleanupIdle(smp("8044", 0, 0), smp("8044,5724", 0, 0), 240000));
            Check("hang check: nothing decided before the first look", !UpdatesAndRepairEngine.CleanupStallWatch()());
            Check("disk cleanup waits 4 minutes without activity before it counts as hung", UpdatesAndRepairEngine.CleanupStallMs == 240000);
            Stopwatch stw = Stopwatch.StartNew();
            int src = WinNative.RunProcessStreaming("ping.exe", "-n 30 127.0.0.1", null, null, 60000, delegate { return stw.ElapsedMilliseconds > 1000; });
            Check("a tool that stops responding is closed and reported (-4)", src == WinNative.ExitStalled && stw.ElapsedMilliseconds < 8000, src + " after " + stw.ElapsedMilliseconds + " ms");
            RepairActionItem dc = reps.Find(x => x.Id == "disk_cleanup");
            Check("disk cleanup text says what is never touched", dc != null && dc.DescEn.Contains("Downloads") && dc.DescTr.Contains("İndirilenler") && dc.DescZh.Contains("回收站") && !dc.CommandHint.Contains("all categories"));
            using (RegistryKey vcKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches", false))
            {
                if (vcKey != null)
                {
                    int safeHere = 0;
                    List<string> left = new List<string>();
                    foreach (string sub in vcKey.GetSubKeyNames())
                    {
                        if (UpdatesAndRepairEngine.IsSafeCleanupCategory(sub)) safeHere++;
                        else left.Add(sub);
                    }
                    Check("this PC: Disk Cleanup system categories found", safeHere >= 10, safeHere.ToString(CultureInfo.InvariantCulture));
                    Info("this PC: Disk Cleanup categories left alone: " + string.Join(", ", left.ToArray()));
                }
            }

            List<WinFeatureItem> feats = UpdatesAndRepairEngine.BuildWindowsFeatures();
            ids.Clear();
            foreach (WinFeatureItem f in feats)
            {
                Check("feature " + f.Id + ": unique", ids.Add(f.Id));
                Check("feature " + f.Id + ": texts", NonEmpty(f.NameEn, f.NameTr, f.NameZh, f.DescEn, f.DescTr, f.DescZh, f.FeatureHint));
                Check("feature " + f.Id + ": enable+disable", f.Enable != null && f.Disable != null);
                Check("feature " + f.Id + ": has a state source", f.DismFeatures.Length > 0 || f.CustomState != null);
            }
            Check(">= 10 features", feats.Count >= 10);
            Guard("feature state query", delegate
            {
                UpdatesAndRepairEngine.RefreshFeatureStates(feats);
                List<string> st = new List<string>();
                foreach (WinFeatureItem f in feats) st.Add(f.Id + "=" + f.State);
                Info(string.Join(", ", st.ToArray()));
            });

            List<ControlPanelShortcut> sc = UpdatesAndRepairEngine.BuildLegacyShortcuts();
            Check(">= 20 shortcuts", sc.Count >= 20, sc.Count.ToString(CultureInfo.InvariantCulture));
            foreach (ControlPanelShortcut s in sc) Check("shortcut " + s.NameEn + ": names + target", NonEmpty(s.NameEn, s.NameTr, s.NameZh, s.Target));

            Guard("update policy read", delegate { UpdatePolicyState u = UpdatesAndRepairEngine.ReadUpdatePolicy(); Info("WU mode=" + u.Mode); });
            Guard("advanced fast status", delegate { AdvancedStatus a = AdvancedEngine.ReadFastStatus(); Info("edge=" + a.EdgeInstalled + " defenderPolicyOff=" + a.DefenderPolicyDisabled); });
            Guard("registry scan (read-only)", delegate { RegistryScanResult r = AdvancedEngine.ScanSafeRegistry(); Info("stale HKCU entries=" + r.TotalCount); });
        }

        private static void TestLocalization()
        {
            Section("Localization");
            Check("en", Loc.T("en", "a", "b", "c") == "a");
            Check("tr", Loc.T("tr", "a", "b", "c") == "b");
            Check("zh", Loc.T("zh", "a", "b", "c") == "c");
            Check("unknown -> en", Loc.T("xx", "a", "b", "c") == "a");
            Check("Turkish upper-case dotted I", "gizlilik".ToUpper(Loc.Culture("tr")) == "GİZLİLİK");
            Check("fonts", NonEmpty(Loc.FontFamily("en"), Loc.FontFamily("tr"), Loc.FontFamily("zh")));
            Encoding cp857 = Encoding.GetEncoding(857), gbk = Encoding.GetEncoding(936), cp437 = Encoding.GetEncoding(437);
            string tr = "Başka veri var: ğüşıöç İĞÜŞÖÇ", zh = "部署映像服务和管理工具 版本: 10.0", en = "Deployment Image Servicing";
            Check("console: UTF-8 line (Edge setup) decoded", WinNative.DecodeConsoleBytes(Encoding.UTF8.GetBytes(tr), cp857) == tr);
            Check("console: OEM 857 line (DISM tr-TR) decoded", WinNative.DecodeConsoleBytes(cp857.GetBytes(tr), cp857) == tr);
            Check("console: GBK line (DISM zh-CN) decoded", WinNative.DecodeConsoleBytes(gbk.GetBytes(zh), gbk) == zh);
            Check("console: UTF-8 Chinese line decoded", WinNative.DecodeConsoleBytes(Encoding.UTF8.GetBytes(zh), gbk) == zh);
            Check("console: ASCII line", WinNative.DecodeConsoleBytes(cp437.GetBytes(en), cp437) == en);
            List<string> lines = new List<string>();
            int rcIp = WinNative.RunProcessStreaming("ipconfig.exe", "", delegate(string l) { lock (lines) lines.Add(l); }, null, 30000);
            string joined = string.Join("\n", lines.ToArray());
            bool mojibake = false;
            foreach (char ch in joined) if (ch == '\uFFFD' || (ch >= '\u2500' && ch <= '\u257F')) mojibake = true;
            Check("console: live OEM tool (ipconfig) decodes cleanly", rcIp == 0 && lines.Count > 0 && !mojibake, joined.Length > 200 ? joined.Substring(0, 200) : joined);
            Info("ipconfig first line: " + (lines.Count > 0 ? lines[0] : "(none)"));
            Check("console: UTF-8 BOM stripped", WinNative.DecodeConsoleBytes(new byte[] { 0xEF, 0xBB, 0xBF, 0x41, 0xC3, 0xA7 }, cp437) == "A\u00E7");
        }

        private static void TestExitCodes()
        {
            Section("Package manager exit codes");
            Check("winget 0", WingetEngine.IsWingetSuccess(0));
            Check("winget already installed", WingetEngine.IsWingetSuccess(unchecked((int)WingetEngine.WG_ALREADY_INSTALLED)));
            Check("winget no upgrade", WingetEngine.IsWingetSuccess(unchecked((int)WingetEngine.WG_NO_APPLICABLE_UPGRADE)));
            Check("winget reboot", WingetEngine.IsWingetSuccess(unchecked((int)WingetEngine.WG_REBOOT_TO_FINISH)));
            Check("winget failure", !WingetEngine.IsWingetSuccess(1) && !WingetEngine.IsWingetSuccess(unchecked((int)WingetEngine.WG_NO_PACKAGE_FOUND)));
            Check("choco 0/1641/3010", WingetEngine.IsChocoSuccess(0) && WingetEngine.IsChocoSuccess(1641) && WingetEngine.IsChocoSuccess(3010) && !WingetEngine.IsChocoSuccess(1));
        }

        // ================================================================== UI
        private static readonly BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

        internal static T Field<T>(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, NP | BindingFlags.Public);
            return (T)f.GetValue(o);
        }

        internal static void SetField(object o, string name, object v)
        {
            o.GetType().GetField(name, NP | BindingFlags.Public).SetValue(o, v);
        }

        internal static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo m in o.GetType().GetMethods(NP | BindingFlags.Public))
                if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(o, args);
            throw new MissingMethodException(o.GetType().Name, name);
        }

        internal static void CheckZones(string ctx, List<ClickZone> zones, float width, float height)
        {
            for (int i = 0; i < zones.Count; i++)
            {
                RectangleF a = zones[i].Rect;
                Check(ctx + ": zone '" + zones[i].ActionKey + "' has size", a.Width > 2 && a.Height > 2);
                Check(ctx + ": zone '" + zones[i].ActionKey + "' inside width", a.X >= -1 && a.Right <= width + 1, a.ToString());
                for (int j = i + 1; j < zones.Count; j++)
                {
                    RectangleF b = zones[j].Rect;
                    RectangleF x = RectangleF.Intersect(a, b);
                    if (x.Width > 1.5f && x.Height > 1.5f)
                        Check(ctx + ": zones do not overlap", false, zones[i].ActionKey + " " + a + " / " + zones[j].ActionKey + " " + b);
                }
            }
        }

        private static void RunUi(string outDir)
        {
            Section("UI rendering (demo data)");
            string shots = Path.Combine(outDir, "ui");
            Directory.CreateDirectory(shots);
            string[] langs = { "en", "tr", "zh" };
            float[] dpis = { 96f, 120f, 144f, 192f };
            int renders = 0;
            for (int tab = 0; tab < 7; tab++)
                foreach (string lang in langs)
                    foreach (float dpi in dpis)
                    {
                        int t = tab; string l = lang; float d = dpi;
                        Guard("render tab " + t + " " + l + " @" + d, delegate { RenderCase(shots, t, l, d, false, true, true); renders++; });
                    }
            // standard user and busy states
            for (int tab = 0; tab < 7; tab++)
            {
                int t = tab;
                Guard("render non-admin tab " + t, delegate { RenderCase(shots, t, "en", 96f, false, false, false); });
                Guard("render busy tab " + t, delegate { RenderCase(shots, t, "tr", 96f, true, true, false); });
            }
            Guard("minimum window size", delegate { RenderMinSize(shots); });
            Guard("demo interactions", DemoInteractions);
            Guard("microwin ui", MicroWinTests.RunUi);
            Info(renders + " full-page renders; screenshots in " + shots);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        /// <summary>README screenshots: the real window (demo data) rendered off-screen through DWM, 960x700 client area.</summary>
        private static void RunShots(string outDir)
        {
            Section("README screenshots");
            string[][] specs = {
                new string[] { "0", "en", "apps-en" }, new string[] { "1", "en", "tweaks-en" }, new string[] { "1", "tr", "tweaks-tr" },
                new string[] { "1", "zh", "tweaks-zh" }, new string[] { "2", "en", "debloat-en" }, new string[] { "2", "zh", "debloat-zh" },
                new string[] { "3", "en", "updates-en" }, new string[] { "4", "en", "repair-en" }, new string[] { "5", "en", "advanced-en" },
                new string[] { "5", "tr", "advanced-tr" }, new string[] { "5", "zh", "advanced-zh" }, new string[] { "6", "en", "microwin-en" },
                new string[] { "6", "tr", "microwin-tr" }, new string[] { "6", "zh", "microwin-zh" }, new string[] { "6", "zh", "banner-zh" },
                new string[] { "6", "en", "banner-en" } };
            foreach (string[] sp in specs)
            {
                string[] spec = sp;
                Guard("shot " + spec[2], delegate
                {
                    using (MainForm f = NewForm(int.Parse(spec[0], CultureInfo.InvariantCulture), spec[1], 96f))
                    {
                        f.StartPosition = FormStartPosition.Manual;
                        f.ShowInTaskbar = false;
                        f.Location = new Point(-32000, -32000);
                        f.ClientSize = new Size(960, 700);
                        if (spec[2] == "apps-en") Field<ForgeContentPanel>(f, "_content").SetAppSearch("");
                        f.Show();
                        Call(f, "UpdateDpiScale", 96f);
                        f.ClientSize = new Size(960, 700);
                        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
                        f.Refresh();
                        Application.DoEvents();
                        ForgeContentPanel cp = Field<ForgeContentPanel>(f, "_content");
                        using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                        {
                            bool ok;
                            using (Graphics g = Graphics.FromImage(bmp))
                            {
                                IntPtr hdc = g.GetHdc();
                                ok = PrintWindow(f.Handle, hdc, 2);
                                g.ReleaseHdc(hdc);
                                // an off-screen window gets no WM_PAINT, so draw the content panel into the captured frame explicitly
                                Point o = f.PointToScreen(Point.Empty);
                                using (Bitmap cb = new Bitmap(cp.Width, cp.Height))
                                {
                                    cp.DrawToBitmap(cb, new Rectangle(0, 0, cb.Width, cb.Height));
                                    g.DrawImage(cb, o.X - f.Left + cp.Left, o.Y - f.Top + cp.Top);
                                }
                            }
                            Check(spec[2] + ": PrintWindow", ok);
                            bmp.Save(Path.Combine(outDir, "screenshot-" + spec[2] + ".png"), ImageFormat.Png);
                            Info(spec[2] + " " + bmp.Width + "x" + bmp.Height);
                        }
                        f.Hide();
                    }
                });
            }
        }

        internal static MainForm NewForm(int tab, string lang, float dpi)
        {
            LaunchConfig cfg = new LaunchConfig();
            cfg.DemoMode = true; cfg.ForceLang = lang; cfg.InitialTab = tab;
            MainForm f = new MainForm(cfg);
            IntPtr h = f.Handle;  // handle exists before forcing the DPI under test
            Call(f, "UpdateDpiScale", dpi);
            return f;
        }

        private static void RenderCase(string shots, int tab, string lang, float dpi, bool busy, bool admin, bool savePng)
        {
            using (MainForm f = NewForm(tab, lang, dpi))
            {
                float sc = dpi / 96f;
                if (!admin) SetField(f, "_isAdmin", false);
                f.ClientSize = new Size((int)(960 * sc), (int)(700 * sc));
                ForgeContentPanel p = Field<ForgeContentPanel>(f, "_content");
                if (busy) { SetField(f, "_isBusy", true); SetField(f, "_progressRatio", 0.4f); }
                p.Configure(sc, lang, tab, admin, busy);
                string ctx = "tab" + tab + "-" + lang + "-" + (int)dpi + (busy ? "-busy" : "") + (admin ? "" : "-user");

                // window chrome
                bool clamped = f.ClientSize.Width < (int)(960 * sc) || f.ClientSize.Height < (int)(700 * sc);
                using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    if (!clamped) CheckZones(ctx + " chrome", Field<List<ClickZone>>(f, "_chromeZones"), f.ClientSize.Width, f.ClientSize.Height);
                    if (savePng && (dpi == 96f || (dpi == 144f && lang == "en")))
                        bmp.Save(Path.Combine(shots, "window-" + ctx + ".png"), ImageFormat.Png);
                }

                // whole scrollable page
                using (Bitmap b1 = new Bitmap(Math.Max(1, p.Width), Math.Max(1, p.Height))) p.DrawToBitmap(b1, new Rectangle(0, 0, b1.Width, b1.Height));
                int full = Field<int>(p, "_contentHeight");
                Check(ctx + ": content height sane", full > 50 && full < 40000, full.ToString(CultureInfo.InvariantCulture));
                p.Height = Math.Min(Math.Max(p.Height, full + 4), 30000);
                using (Bitmap b2 = new Bitmap(p.Width, p.Height))
                {
                    p.DrawToBitmap(b2, new Rectangle(0, 0, b2.Width, b2.Height));
                    float scrollW = (float)Math.Round(10f * sc);
                    CheckZones(ctx + " page", Field<List<ClickZone>>(p, "_zones"), p.ClientSize.Width - scrollW + 1, p.Height);
                    if (savePng && dpi == 96f) b2.Save(Path.Combine(shots, "page-" + ctx + ".png"), ImageFormat.Png);
                }
            }
        }

        private static void RenderMinSize(string shots)
        {
            for (int tab = 0; tab < 7; tab++)
                foreach (string lang in new string[] { "en", "tr", "zh" })
                    using (MainForm f = NewForm(tab, lang, 96f))
                    {
                        f.Size = f.MinimumSize; // the smallest window a user can drag to
                        using (Bitmap bmp = new Bitmap(f.Width, f.Height))
                        {
                            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                            CheckZones("min-size tab" + tab + "-" + lang + " chrome", Field<List<ClickZone>>(f, "_chromeZones"), f.ClientSize.Width, f.ClientSize.Height);
                            ForgeContentPanel p = Field<ForgeContentPanel>(f, "_content");
                            CheckZones("min-size tab" + tab + "-" + lang + " page", Field<List<ClickZone>>(p, "_zones"), p.ClientSize.Width - 9, p.Height);
                            if (lang == "tr") bmp.Save(Path.Combine(shots, "minsize-tab" + tab + "-tr.png"), ImageFormat.Png);
                        }
                    }
        }

        private static void DemoInteractions()
        {
            Section("UI interactions (demo, no system changes)");
            using (MainForm f = NewForm(1, "en", 96f))
            {
                ForgeContentPanel p = Field<ForgeContentPanel>(f, "_content");
                int pending = 0;
                Call(f, "OnContentAction", "tweak_preset", null);
                foreach (TweakDefinition t in p.Tweaks) if (t.DesiredState != t.IsCurrentlyApplied) pending++;
                Check("desktop preset queues changes", pending > 0, pending.ToString(CultureInfo.InvariantCulture));
                foreach (TweakDefinition t in p.Tweaks) if (t.Caution) Check("preset never queues caution tweak " + t.Id, t.DesiredState == t.IsCurrentlyApplied);

                Call(f, "OnContentAction", "tweak_revert_all", null);
                foreach (TweakDefinition t in p.Tweaks) Check("revert-all queues the Windows default for " + t.Id, t.DesiredState == t.DefaultWindowsState);

                TweakDefinition hp = Find(p.Tweaks, "high_perf_power"), up = Find(p.Tweaks, "ultimate_perf_power");
                hp.DesiredState = false; up.DesiredState = false;
                Call(f, "OnContentAction", "tweak_toggle", hp);
                Call(f, "OnContentAction", "tweak_toggle", up);
                Check("power plans are mutually exclusive", up.DesiredState && !hp.DesiredState);

                WingetAppItem noChoco = null, withChoco = null;
                foreach (WingetAppItem a in p.Apps) { if (string.IsNullOrEmpty(a.ChocoId)) noChoco = a; else withChoco = a; }
                Check("catalog has apps with and without a Chocolatey package", noChoco != null && withChoco != null);
                if (noChoco != null && withChoco != null)
                {
                    noChoco.Selected = true; withChoco.Selected = true;
                    Call(f, "OnContentAction", "pm_choco", null);
                    Check("switching to Chocolatey drops unsupported selections", p.Manager == PkgManager.Chocolatey && !noChoco.Selected && withChoco.Selected);
                    Call(f, "OnContentAction", "app_toggle", noChoco);
                    Check("unsupported app cannot be selected on Chocolatey", !noChoco.Selected);
                    Call(f, "OnContentAction", "pm_winget", null);
                    Call(f, "OnContentAction", "app_toggle", noChoco);
                    Check("back on WinGet it can", noChoco.Selected && p.Manager == PkgManager.Winget);
                }

                p.SetAppSearch("chrome");
                Call(f, "SwitchTab", 0);
                p.Configure(1f, "en", 0, true, false);
                using (Bitmap b = new Bitmap(p.Width, Math.Max(1, p.Height))) p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                int shown = 0;
                foreach (ClickZone z in Field<List<ClickZone>>(p, "_zones")) if (z.ActionKey == "app_toggle") shown++;
                int expect = 0;
                foreach (WingetAppItem a in p.Apps)
                    if (a.Name.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0 || a.Id.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.GetTag("en").IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0) expect++;
                Check("search filters the app list", shown == expect && shown > 0, shown + " vs " + expect);

                // a tweak that cannot work on this PC: shown as not available, no click zone, never queued
                TweakDefinition ss = Find(p.Tweaks, "disable_store_search");
                ss.IsAvailable = false; ss.IsCurrentlyApplied = false; ss.DesiredState = false;
                Call(f, "SwitchTab", 1);
                foreach (string lang in new string[] { "en", "tr", "zh" })
                {
                    p.Configure(1f, lang, 1, true, false);
                    using (Bitmap b = new Bitmap(p.Width, Math.Max(1, p.Height))) p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                }
                bool zoneForNa = false;
                foreach (ClickZone z in Field<List<ClickZone>>(p, "_zones")) if (z.ActionKey == "tweak_toggle" && z.Payload == ss) zoneForNa = true;
                Check("unavailable tweak has no click zone", !zoneForNa);
                Call(f, "OnContentAction", "tweak_toggle", ss);
                Check("unavailable tweak cannot be toggled", !ss.DesiredState && !ss.IsChangePending);
                Call(f, "OnContentAction", "tweak_preset", null);
                Check("presets never queue an unavailable tweak", !ss.IsChangePending);
                Call(f, "OnContentAction", "tweak_revert_all", null);
                ss.IsAvailable = true;

                // DNS: encrypted DNS switch and the Fastest card (demo: nothing changes on the PC). The panel is made tall
                // enough to show the whole tab, because click zones only exist for cards on screen.
                Call(f, "SwitchTab", 3);
                Size keep = p.Size;
                p.Size = new Size(keep.Width, 4000);
                foreach (string lang in new string[] { "en", "tr", "zh" })
                {
                    p.Configure(1f, lang, 3, true, false);
                    using (Bitmap b = new Bitmap(p.Width, Math.Max(1, p.Height))) p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                }
                bool dohZone = false, fastestZone = false;
                int presetZones = 0;
                foreach (ClickZone z in Field<List<ClickZone>>(p, "_zones"))
                {
                    if (z.ActionKey == "dns_doh_toggle") dohZone = true;
                    DnsPreset dp = z.Payload as DnsPreset;
                    if (z.ActionKey == "dns_apply" && dp != null) { presetZones++; if (dp.IsFastest) fastestZone = true; }
                }
                Check("encrypted DNS switch is clickable", dohZone);
                Check("Fastest card is clickable", fastestZone);
                Check("every DNS card is clickable once", presetZones == p.DnsPresets.Count, presetZones + " of " + p.DnsPresets.Count);
                bool dohBefore = p.DohPreference;
                Call(f, "OnContentAction", "dns_doh_toggle", null);
                Check("DoH switch flips the preference", p.DohPreference == !dohBefore && p.DnsStatus.DohActive == p.DohPreference);
                Call(f, "OnContentAction", "dns_doh_toggle", null);
                Check("and back", p.DohPreference == dohBefore && p.DnsStatus.DohActive == dohBefore);
                p.DnsStatus.DohSupported = false;
                p.Configure(1f, "en", 3, true, false);
                using (Bitmap b = new Bitmap(p.Width, Math.Max(1, p.Height))) p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                bool zoneWhenNa = false;
                foreach (ClickZone z in Field<List<ClickZone>>(p, "_zones")) if (z.ActionKey == "dns_doh_toggle") zoneWhenNa = true;
                Check("no DoH switch where Windows cannot do DoH", !zoneWhenNa);
                Call(f, "OnContentAction", "dns_doh_toggle", null);
                Check("unsupported DoH cannot be toggled", p.DohPreference == dohBefore);
                p.DnsStatus.DohSupported = true;
                // narrow window: Fastest moves into the grid, DoH takes a full row
                p.Size = new Size(560, 4000);
                p.Configure(1f, "en", 3, true, false);
                using (Bitmap b = new Bitmap(p.Width, Math.Max(1, p.Height))) p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                fastestZone = false; dohZone = false;
                foreach (ClickZone z in Field<List<ClickZone>>(p, "_zones"))
                {
                    if (z.ActionKey == "dns_doh_toggle") dohZone = true;
                    DnsPreset dp = z.Payload as DnsPreset;
                    if (z.ActionKey == "dns_apply" && dp != null && dp.IsFastest) fastestZone = true;
                }
                Check("narrow layout keeps the DoH switch and Fastest card", dohZone && fastestZone);
                p.Size = keep;

                foreach (string lang in new string[] { "tr", "zh", "en" }) Call(f, "SetLanguage", lang);
                Check("language switch keeps working", (string)Call(f, "T", "a", "b", "c") == "a");
            }
        }
    }
}
