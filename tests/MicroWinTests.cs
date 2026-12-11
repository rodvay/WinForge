// MicroWin tests: unit (safe on any PC: temp files only), UI (demo data) and the end-to-end ISO build (Windows Sandbox only).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using Microsoft.Win32;

namespace WinForge.Tests
{
    internal static class MicroWinTests
    {
        private static bool C(string n, bool c, string d = null) { return TestMain.C(n, c, d); }
        private static void I(string m) { TestMain.I(m); }

        internal const string SampleXml =
            "<WIM><TOTALBYTES>123</TOTALBYTES>" +
            "<IMAGE INDEX=\"1\"><TOTALBYTES>19000000000</TOTALBYTES><WINDOWS><ARCH>9</ARCH><EDITIONID>Core</EDITIONID><INSTALLATIONTYPE>Client</INSTALLATIONTYPE>" +
            "<LANGUAGES><LANGUAGE>tr-TR</LANGUAGE><DEFAULT>tr-TR</DEFAULT></LANGUAGES><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD><SPBUILD>4349</SPBUILD></VERSION></WINDOWS>" +
            "<NAME>Windows 11 Home</NAME><DISPLAYNAME>Windows 11 Ev</DISPLAYNAME></IMAGE>" +
            "<IMAGE INDEX=\"3\"><WINDOWS><ARCH>12</ARCH><EDITIONID>Professional</EDITIONID><INSTALLATIONTYPE>Client</INSTALLATIONTYPE><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD></VERSION></WINDOWS><NAME>Windows 11 Pro</NAME></IMAGE>" +
            "<IMAGE INDEX=\"2\"><WINDOWS><ARCH>9</ARCH><EDITIONID>Professional</EDITIONID><INSTALLATIONTYPE>Client</INSTALLATIONTYPE><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>19045</BUILD></VERSION></WINDOWS><NAME>Windows 10 Pro</NAME></IMAGE>" +
            "<IMAGE INDEX=\"4\"><WINDOWS><ARCH>9</ARCH><EDITIONID>ServerStandard</EDITIONID><INSTALLATIONTYPE>Server</INSTALLATIONTYPE><VERSION><MAJOR>10</MAJOR><MINOR>0</MINOR><BUILD>26100</BUILD></VERSION></WINDOWS><NAME>Server</NAME></IMAGE>" +
            "</WIM>";

        private static string NewTemp(string tag)
        {
            string d = Path.Combine(Path.GetTempPath(), "wf-mw-" + tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        private static void Rm(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }

        // ============================================================ UNIT
        public static void RunUnit()
        {
            TestMain.S("MicroWin: image metadata, answer file, registry plan, parsers");
            TestMain.G("wim xml", WimXml);
            TestMain.G("wim header", WimHeader);
            TestMain.G("unattend", Unattend);
            TestMain.G("account names", AccountNames);
            TestMain.G("registry plan", RegistryPlan);
            TestMain.G("dism parsers", DismParsers);
            TestMain.G("app/capability selection", Selection);
            TestMain.G("inf class", InfClass);
            TestMain.G("work folder & validation", WorkFolderAndValidation);
            TestMain.G("options state", OptionsState);
            TestMain.G("shortcut", Shortcut);
            TestMain.S("MicroWin: bootable ISO writer (IMAPI2)");
            TestMain.G("iso writer", IsoWriter);
        }

        private static void WimXml()
        {
            List<WimImageInfo> l = WimInfo.ParseXml(SampleXml);
            C("4 images, sorted by index", l.Count == 4 && l[0].Index == 1 && l[1].Index == 2 && l[2].Index == 3 && l[3].Index == 4);
            WimImageInfo a = l[0];
            C("image fields", a.EditionId == "Core" && a.Arch == 9 && a.IsClient && a.Build == 26100 && a.SpBuild == 4349 && a.DefaultLanguage == "tr-TR" && a.TotalBytes == 19000000000L,
                a.EditionId + " " + a.Arch + " " + a.Build + " " + a.DefaultLanguage + " " + a.TotalBytes);
            C("display name preferred", a.Title == "Windows 11 Ev");
            C("version text", a.VersionText == "10.0.26100.4349", a.VersionText);
            C("Windows 11 x64 client is supported", a.Supported && a.ArchName == "x64");
            C("Windows 10 is not supported", !l[1].Supported && !l[1].IsWindows11);
            C("ARM64 is not supported", !l[2].Supported && l[2].ArchName == "ARM64");
            C("Server is not supported", !l[3].Supported);
            C("name used when there is no display name", l[2].Title == "Windows 11 Pro");
            bool threw = false;
            try { WimInfo.ParseXml("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><WIM>&e;</WIM>"); }
            catch (XmlException) { threw = true; }
            C("DTDs / external entities are refused", threw);
            C("empty WIM xml", WimInfo.ParseXml("<WIM></WIM>").Count == 0);
            C("bad index skipped", WimInfo.ParseXml("<WIM><IMAGE INDEX=\"x\"/><IMAGE INDEX=\"0\"/><IMAGE INDEX=\"2\"/></WIM>").Count == 1);
        }

        internal static void MakeWim(string path, string xml, ushort totalParts, byte flags, bool badMagic, bool truncate)
        {
            byte[] bom = Encoding.Unicode.GetPreamble();
            byte[] body = Encoding.Unicode.GetBytes(xml);
            byte[] x = new byte[bom.Length + body.Length];
            bom.CopyTo(x, 0); body.CopyTo(x, bom.Length);
            byte[] h = new byte[208];
            Encoding.ASCII.GetBytes("MSWIM").CopyTo(h, 0);
            if (badMagic) h[0] = (byte)'X';
            BitConverter.GetBytes((uint)208).CopyTo(h, 8);
            BitConverter.GetBytes((ushort)1).CopyTo(h, 0x28);
            BitConverter.GetBytes(totalParts).CopyTo(h, 0x2A);
            BitConverter.GetBytes((uint)4).CopyTo(h, 0x2C);
            long size = x.Length;
            for (int i = 0; i < 7; i++) h[0x48 + i] = (byte)(size >> (8 * i));
            h[0x4F] = flags;
            BitConverter.GetBytes(208L).CopyTo(h, 0x50);
            BitConverter.GetBytes(size).CopyTo(h, 0x58);
            using (FileStream fs = new FileStream(path, FileMode.Create))
            {
                fs.Write(h, 0, h.Length);
                fs.Write(x, 0, truncate ? x.Length / 2 : x.Length);
            }
        }

        private static bool ReadFails(string path)
        {
            try { WimInfo.Read(path); return false; }
            catch (InvalidDataException) { return true; }
        }

        private static void WimHeader()
        {
            string d = NewTemp("wim");
            try
            {
                string p = Path.Combine(d, "install.wim");
                MakeWim(p, SampleXml, 1, 0x02, false, false);
                List<WimImageInfo> l = WimInfo.Read(p);
                C("WIM header + XML read", l.Count == 4 && l[0].EditionId == "Core", l.Count.ToString(CultureInfo.InvariantCulture));
                MakeWim(p, SampleXml, 1, 0x02, true, false);
                C("wrong magic refused", ReadFails(p));
                MakeWim(p, SampleXml, 2, 0x02, false, false);
                C("split image refused", ReadFails(p));
                MakeWim(p, SampleXml, 1, 0x06, false, false);
                C("compressed metadata refused", ReadFails(p));
                MakeWim(p, SampleXml, 1, 0x02, false, true);
                C("truncated metadata refused", ReadFails(p));
                File.WriteAllBytes(p, new byte[100]);
                C("tiny file refused", ReadFails(p));
                using (FileStream locked = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    MakeWim(Path.Combine(d, "b.wim"), SampleXml, 1, 0x02, false, false);
                    C("readable while another process has it open", WimInfo.Read(Path.Combine(d, "b.wim")).Count == 4);
                }
            }
            finally { Rm(d); }
        }

        private static XmlNamespaceManager Ns(XmlDocument d)
        {
            XmlNamespaceManager ns = new XmlNamespaceManager(d.NameTable);
            ns.AddNamespace("u", "urn:schemas-microsoft-com:unattend");
            ns.AddNamespace("wcm", "http://schemas.microsoft.com/WMIConfig/2002/State");
            return ns;
        }

        private static string Val(XmlDocument d, string name)
        {
            XmlNode n = d.SelectSingleNode("//u:" + name, Ns(d));
            return n == null ? null : n.InnerText;
        }

        private static XmlDocument Load(string xml)
        {
            XmlDocument d = new XmlDocument();
            d.XmlResolver = null;
            d.LoadXml(xml);
            return d;
        }

        private static void Unattend()
        {
            MicroWinOptions o = new MicroWinOptions();
            o.SkipPrivacyQuestions = false;
            o.LocalAccount = false;
            C("no answer file without OOBE options", MicroWinEngine.BuildUnattend(o) == null);
            o.LocalAccount = true; o.UserName = "";
            C("no answer file for an account without a name", MicroWinEngine.BuildUnattend(o) == null);

            o.LocalAccount = false;
            o.SkipPrivacyQuestions = true;
            string x1 = MicroWinEngine.BuildUnattend(o);
            XmlDocument d1 = Load(x1);
            XmlNamespaceManager ns = Ns(d1);
            C("privacy: oobeSystem / Shell-Setup amd64 component",
                d1.SelectSingleNode("/u:unattend/u:settings[@pass='oobeSystem']/u:component[@name='Microsoft-Windows-Shell-Setup' and @processorArchitecture='amd64' and @publicKeyToken='31bf3856ad364e35']", ns) != null);
            C("privacy: only one pass (Setup's own pages, e.g. the disk, stay manual)", d1.SelectNodes("//u:settings", ns).Count == 1);
            C("privacy: EULA/OEM hidden, ProtectYourPC 3", Val(d1, "HideEULAPage") == "true" && Val(d1, "HideOEMRegistrationScreen") == "true" && Val(d1, "ProtectYourPC") == "3");
            C("privacy: no account, Microsoft account and network pages kept", d1.SelectSingleNode("//u:UserAccounts", ns) == null && Val(d1, "HideOnlineAccountScreens") == null && Val(d1, "HideWirelessSetupInOOBE") == null);
            C("declared as UTF-8, no BOM", x1.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", StringComparison.Ordinal), x1.Substring(0, Math.Min(60, x1.Length)));
            C("no AutoLogon, no product key, no disk wiping", x1.IndexOf("AutoLogon", StringComparison.Ordinal) < 0 && x1.IndexOf("ProductKey", StringComparison.Ordinal) < 0 && x1.IndexOf("DiskConfiguration", StringComparison.Ordinal) < 0);

            o.LocalAccount = true;
            o.UserName = "Zeynep Ç";
            o.Password = "p@ss&<>\"'ğ";
            XmlDocument d2 = Load(MicroWinEngine.BuildUnattend(o));
            XmlNamespaceManager ns2 = Ns(d2);
            C("account: name and display name (escaped correctly)", Val(d2, "Name") == "Zeynep Ç" && Val(d2, "DisplayName") == "Zeynep Ç");
            C("account: Administrators group", Val(d2, "Group") == "Administrators");
            C("account: wcm:action add", d2.SelectSingleNode("//u:LocalAccount[@wcm:action='add']", ns2) != null);
            string enc = Val(d2, "Value");
            string dec = enc == null ? null : Encoding.Unicode.GetString(Convert.FromBase64String(enc));
            C("account: password encoded the way Windows Setup expects", dec == o.Password + "Password" && Val(d2, "PlainText") == "false", dec);
            C("account: Microsoft account and network pages hidden", Val(d2, "HideOnlineAccountScreens") == "true" && Val(d2, "HideWirelessSetupInOOBE") == "true");
            string[] order = { "HideEULAPage", "HideOEMRegistrationScreen", "HideOnlineAccountScreens", "HideWirelessSetupInOOBE", "ProtectYourPC" };
            XmlNode oobe = d2.SelectSingleNode("//u:OOBE", ns2);
            int at = 0;
            bool ordered = oobe != null;
            if (oobe != null)
                foreach (XmlNode ch in oobe.ChildNodes)
                {
                    int k = Array.IndexOf(order, ch.LocalName);
                    if (k < at) ordered = false; else at = k;
                }
            C("account: OOBE elements in schema order", ordered);
            C("empty password encodes like Windows SIM", MicroWinEngine.EncodeUnattendPassword("") == "UABhAHMAcwB3AG8AcgBkAA==");

            o.SkipPrivacyQuestions = false;
            XmlDocument d3 = Load(MicroWinEngine.BuildUnattend(o));
            C("account only: privacy page kept", Val(d3, "ProtectYourPC") == null && Val(d3, "HideEULAPage") == null && Val(d3, "HideOnlineAccountScreens") == "true");
        }

        private static void AccountNames()
        {
            string why;
            foreach (string ok in new string[] { "Zeynep", "Ali Veli", "user1", "Çağrı", "a.b", "x", "admin2", new string('a', 20) })
                C("valid account name '" + ok + "'", MicroWinEngine.IsValidAccountName(ok, "en", out why), why);
            foreach (string bad in new string[] { "", "   ", " ali", "ali ", "a/b", "a\\b", "a:b", "a*b", "a@b", "a%b", "a\"b", "a<b", "Administrator", "guest", "DefaultAccount",
                                                  "WDAGUtilityAccount", "defaultuser0", "abc.", "...", new string('a', 21), "a\tb" })
                C("invalid account name '" + bad + "'", !MicroWinEngine.IsValidAccountName(bad, "tr", out why) && !string.IsNullOrEmpty(why));
            MicroWinEngine.IsValidAccountName("a/b", "tr", out why);
            C("reason is in the user's language", why != null && why.StartsWith("Kullanıcı adında", StringComparison.Ordinal), why);
            MicroWinEngine.IsValidAccountName("Administrator", "zh", out why);
            C("reason in Chinese", why != null && why.IndexOf("保留", StringComparison.Ordinal) >= 0, why);
        }

        private static bool Has(List<OfflineRegEdit> plan, OfflineHive h, string path, string name, object value)
        {
            foreach (OfflineRegEdit e in plan)
                if (e.Hive == h && string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase) && e.Name == name && !e.Delete && object.Equals(e.Value, value)) return true;
            return false;
        }

        private static bool HasDelete(List<OfflineRegEdit> plan, OfflineHive h, string path, string name)
        {
            foreach (OfflineRegEdit e in plan)
                if (e.Hive == h && string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase) && e.Name == name && e.Delete) return true;
            return false;
        }

        private static void RegistryPlan()
        {
            MicroWinOptions all = new MicroWinOptions();
            List<OfflineRegEdit> plan = MicroWinEngine.PlanRegistry(all);
            C("default plan has the expected size", plan.Count >= 40, plan.Count.ToString(CultureInfo.InvariantCulture));
            foreach (OfflineRegEdit e in plan)
            {
                C("no CurrentControlSet in an offline hive: " + e, e.Path.IndexOf("CurrentControlSet", StringComparison.OrdinalIgnoreCase) < 0);
                C("path relative to the hive: " + e, !e.Path.StartsWith("HKEY", StringComparison.OrdinalIgnoreCase) && !e.Path.StartsWith("\\", StringComparison.Ordinal) && e.Path.Length > 3);
                if (!e.Delete) C("DWORD values only: " + e, e.Kind == RegistryValueKind.DWord && e.Value is int);
            }
            C("BypassNRO", Has(plan, OfflineHive.Software, @"Microsoft\Windows\CurrentVersion\OOBE", "BypassNRO", 1));
            foreach (string v in new string[] { "BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck", "BypassStorageCheck", "BypassCPUCheck" })
                C("Setup LabConfig " + v, Has(plan, OfflineHive.SetupSystem, @"Setup\LabConfig", v, 1));
            C("Setup MoSetup upgrades", Has(plan, OfflineHive.SetupSystem, @"Setup\MoSetup", "AllowUpgradesWithUnsupportedTPMOrCPU", 1));
            C("no automatic encryption (ControlSet001)", Has(plan, OfflineHive.System, @"ControlSet001\Control\BitLocker", "PreventDeviceEncryption", 1));
            C("reserved storage off", Has(plan, OfflineHive.Software, @"Microsoft\Windows\CurrentVersion\ReserveManager", "ShippedWithReserves", 0));
            C("Recall policies", Has(plan, OfflineHive.Software, @"Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1) && Has(plan, OfflineHive.Software, @"Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0));
            C("OneDrive Run entry removed for new users", HasDelete(plan, OfflineHive.DefaultUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDriveSetup"));
            C("sponsored apps blocked", Has(plan, OfflineHive.Software, @"Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1) &&
                Has(plan, OfflineHive.DefaultUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0));
            C("no hardware-check edits outside Setup", !Has(plan, OfflineHive.System, @"Setup\LabConfig", "BypassTPMCheck", 1));
            C("installed system accepts later in-place upgrades", Has(plan, OfflineHive.System, @"Setup\MoSetup", "AllowUpgradesWithUnsupportedTPMOrCPU", 1));

            string[] flags = { "BlockSponsoredApps", "DisableRecall", "NoOneDrive", "BypassRequirements", "DisableAutoEncryption", "DisableReservedStorage" };
            foreach (string f in flags)
            {
                MicroWinOptions o = new MicroWinOptions();
                typeof(MicroWinOptions).GetField(f).SetValue(o, false);
                List<OfflineRegEdit> p = MicroWinEngine.PlanRegistry(o);
                C("switching off " + f + " removes its edits", p.Count < plan.Count, p.Count + " vs " + plan.Count);
            }
            MicroWinOptions none = new MicroWinOptions();
            foreach (string f in flags) typeof(MicroWinOptions).GetField(f).SetValue(none, false);
            C("nothing chosen -> registry untouched", MicroWinEngine.PlanRegistry(none).Count == 0);
            none.BypassRequirements = true;
            int setup = 0;
            foreach (OfflineRegEdit e in MicroWinEngine.PlanRegistry(none)) if (e.Hive == OfflineHive.SetupSystem) setup++;
            C("bypass alone touches Setup's hive", setup == 6, setup.ToString(CultureInfo.InvariantCulture));
            C("hive files", OfflineRegistry.HiveFile(@"X:\m", OfflineHive.Software) == @"X:\m\Windows\System32\config\SOFTWARE" &&
                OfflineRegistry.HiveFile(@"X:\m", OfflineHive.DefaultUser) == @"X:\m\Users\Default\NTUSER.DAT" &&
                OfflineRegistry.HiveFile(@"X:\m", OfflineHive.DefaultProfile) == @"X:\m\Windows\System32\config\DEFAULT" &&
                OfflineRegistry.HiveFile(@"X:\m", OfflineHive.SetupSystem) == @"X:\m\Windows\System32\config\SYSTEM");
            C("hive key names carry WinForge's prefix", OfflineRegistry.KeyName(OfflineHive.DefaultUser) == "WF_MW_DEFAULTUSER");

            // keys only TrustedInstaller may change are written with the backup/restore privileges, which need an elevated
            // administrator: without them the writer must refuse before touching anything (checked only when not elevated)
            if (!WinNative.IsAdministrator())
            {
                const string never = @"SOFTWARE\WinForgeTestMustNotExist";
                bool refused = false;
                try { BackupRestoreRegistry.SetValue(never, "V", 1, RegistryValueKind.DWord); }
                catch (UnauthorizedAccessException) { refused = true; }
                C("protected-key writer refuses cleanly without admin rights", refused);
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(never)) C("  ... and creates nothing", k == null);
            }
            else I("protected-key refusal check skipped: the tests run as administrator");
        }

        internal const string ProvSample =
            "Deployment Image Servicing and Management tool\r\nVersion: 10.0.26100.1\r\n\r\nImage Version: 10.0.26100.4349\r\n\r\nApp (Appx) packages in the image : \r\n\r\n" +
            "DisplayName : Clipchamp.Clipchamp\r\nVersion : 2.2.8.0\r\nArchitecture : neutral\r\nResourceId : ~\r\nPackageName : Clipchamp.Clipchamp_2.2.8.0_neutral_~_yxz26nhyzhsrt\r\nRegions : \r\n\r\n" +
            "DisplayName : Microsoft.BingNews\r\nVersion : 4.55.62231.0\r\nPackageName : Microsoft.BingNews_4.55.62231.0_neutral_~_8wekyb3d8bbwe\r\n\r\n" +
            "DisplayName : Microsoft.WindowsCalculator\r\nPackageName : Microsoft.WindowsCalculator_2021.2408.1.0_neutral_~_8wekyb3d8bbwe\r\n\r\n" +
            "DisplayName : Microsoft.YourPhone\r\nPackageName : Microsoft.YourPhone_1.24.0.0_neutral_~_8wekyb3d8bbwe\r\n\r\n" +
            "DisplayName : MSTeams\r\nPackageName : MSTeams_1.0.0.0_x64__8wekyb3d8bbwe\r\n\r\nThe operation completed successfully.\r\n";

        internal const string CapSample =
            "Capability listing:\r\n\r\n" +
            "Capability Identity : App.StepsRecorder~~~~0.0.1.0\r\nState : Installed\r\n\r\n" +
            "Capability Identity : Browser.InternetExplorer~~~~0.0.11.0\r\nState : Not Present\r\n\r\n" +
            "Capability Identity : Media.WindowsMediaPlayer~~~~0.0.12.0\r\nState : Installed\r\n\r\n" +
            "Capability Identity : Microsoft.Windows.Notepad~~~~0.0.1.0\r\nState : Installed\r\n\r\n" +
            "Capability Identity : Language.Basic~~~tr-TR~0.0.1.0\r\nState : Installed\r\n\r\n" +
            "Capability Identity : Microsoft.Windows.WordPad~~~~0.0.1.0\r\nState : Installed\r\n\r\n" +
            "Capability Identity : MathRecognizer~~~~0.0.1.0\r\nState : Install Pending\r\n\r\nThe operation completed successfully.\r\n";

        private static void DismParsers()
        {
            List<KeyValuePair<string, string>> apps = DismTool.ParseProvisionedApps(ProvSample);
            C("provisioned apps parsed", apps.Count == 5 && apps[0].Key == "Clipchamp.Clipchamp" && apps[0].Value == "Clipchamp.Clipchamp_2.2.8.0_neutral_~_yxz26nhyzhsrt", apps.Count.ToString(CultureInfo.InvariantCulture));
            List<KeyValuePair<string, string>> caps = DismTool.ParseCapabilities(CapSample);
            C("capabilities parsed", caps.Count == 7 && caps[1].Key == "Browser.InternetExplorer~~~~0.0.11.0" && caps[1].Value == "Not Present");
            List<string> mounts = DismTool.ParseMountDirs("Mounted images:\r\n\r\nMount Dir : C:\\WinForge-MicroWin\\mount\r\nImage File : C:\\WinForge-MicroWin\\install.wim\r\nImage Index : 1\r\nMounted Read/Write : Yes\r\nStatus : Ok\r\n\r\nMount Dir : D:\\other dir\r\nStatus : Needs Remount\r\n");
            C("mounted images parsed", mounts.Count == 2 && mounts[0] == @"C:\WinForge-MicroWin\mount" && mounts[1] == @"D:\other dir");
            C("no mounted images", DismTool.ParseMountDirs("Mounted images:\r\n\r\nNo mounted images found.\r\n").Count == 0);
            C("feature state", DismTool.ParseState("Feature Name : Recall\r\nDisplay Name : Recall : snapshots\r\nState : Enabled\r\nRestart Required : Possible\r\n") == "Enabled");
            C("feature state missing", DismTool.ParseState("Error: 0x800f080c\r\n") == "");
            double p;
            C("progress bar 18%", DismTool.TryParsePercent("[==========                 18.0%                          ]", out p) && Math.Abs(p - 0.18) < 1e-9);
            C("progress bar 100%", DismTool.TryParsePercent("[==========================100.0%==========================]", out p) && Math.Abs(p - 1) < 1e-9);
            C("progress with comma decimal", DismTool.TryParsePercent("[==   12,5%   ]", out p) && Math.Abs(p - 0.125) < 1e-9);
            C("not a progress bar", !DismTool.TryParsePercent("Image Version: 10.0.26100.1", out p) && !DismTool.TryParsePercent("50% done", out p) && !DismTool.TryParsePercent(null, out p));
            C("dism.exe resolved from System32", DismTool.Exe.EndsWith("dism.exe", StringComparison.OrdinalIgnoreCase));
        }

        private static void Selection()
        {
            List<string> apps = MicroWinEngine.SelectApps(DismTool.ParseProvisionedApps(ProvSample));
            C("promo apps selected", apps.Contains("Clipchamp.Clipchamp_2.2.8.0_neutral_~_yxz26nhyzhsrt") && apps.Contains("Microsoft.BingNews_4.55.62231.0_neutral_~_8wekyb3d8bbwe"), string.Join(", ", apps.ToArray()));
            C("Calculator kept", !apps.Exists(delegate(string s) { return s.StartsWith("Microsoft.WindowsCalculator", StringComparison.Ordinal); }));
            C("Phone Link kept (not on the safe list)", !apps.Exists(delegate(string s) { return s.StartsWith("Microsoft.YourPhone", StringComparison.Ordinal); }));
            int safe = 0;
            foreach (BloatAppItem b in DebloatEngine.BuildCatalog()) if (b.DefaultSafeBloat) safe++;
            C("safe set matches the Debloat tab", MicroWinState.AppCount == safe && safe > 20, safe.ToString(CultureInfo.InvariantCulture));
            foreach (BloatAppItem b in DebloatEngine.BuildCatalog())
                if (b.DefaultSafeBloat)
                    C("safe set never removes the Store/Calculator/Photos/Terminal/Notepad: " + b.PackageName,
                        b.PackageName != "Microsoft.WindowsStore" && b.PackageName != "Microsoft.WindowsCalculator" && b.PackageName != "Microsoft.Windows.Photos" &&
                        b.PackageName != "Microsoft.WindowsTerminal" && b.PackageName != "Microsoft.WindowsNotepad" && b.PackageName != "Microsoft.DesktopAppInstaller" &&
                        b.PackageName != "Microsoft.SecHealthUI" && !b.PackageName.StartsWith("Microsoft.VCLibs", StringComparison.Ordinal) && !b.PackageName.StartsWith("Microsoft.UI.Xaml", StringComparison.Ordinal));
            List<string> caps = MicroWinEngine.SelectCapabilities(DismTool.ParseCapabilities(CapSample));
            C("installed legacy components selected", caps.Count == 3 && caps.Contains("App.StepsRecorder~~~~0.0.1.0") && caps.Contains("Media.WindowsMediaPlayer~~~~0.0.12.0") && caps.Contains("Microsoft.Windows.WordPad~~~~0.0.1.0"),
                string.Join(", ", caps.ToArray()));
            C("Notepad and language packs kept", !caps.Exists(delegate(string s) { return s.StartsWith("Microsoft.Windows.Notepad", StringComparison.Ordinal) || s.StartsWith("Language.", StringComparison.Ordinal); }));
        }

        private static void InfClass()
        {
            string d = NewTemp("inf");
            try
            {
                File.WriteAllText(Path.Combine(d, "a.inf"), "; storage\r\n[Version]\r\nSignature=\"$WINDOWS NT$\"\r\nClass=SCSIAdapter ; comment\r\nClassGuid={4D36E97B-E325-11CE-BFC1-08002BE10318}\r\n");
                File.WriteAllText(Path.Combine(d, "b.inf"), "[version]\r\n  class = \"HDC\"\r\n");
                File.WriteAllText(Path.Combine(d, "c.inf"), "[Strings]\r\nClass=SCSIAdapter\r\n[Version]\r\nClass=Net\r\n");
                File.WriteAllText(Path.Combine(d, "d.inf"), "[Version]\r\nSignature=\"$Windows NT$\"\r\n", Encoding.Unicode);
                C("Class read", InfFile.ReadClass(Path.Combine(d, "a.inf")) == "SCSIAdapter");
                C("case/quotes/spaces", InfFile.ReadClass(Path.Combine(d, "b.inf")) == "HDC");
                C("only the [Version] section counts", InfFile.ReadClass(Path.Combine(d, "c.inf")) == "Net");
                C("UTF-16 INF without Class", InfFile.ReadClass(Path.Combine(d, "d.inf")) == "");
                C("missing file", InfFile.ReadClass(Path.Combine(d, "nope.inf")) == "");
                C("storage classes", InfFile.IsStorageClass("SCSIAdapter") && InfFile.IsStorageClass("hdc") && !InfFile.IsStorageClass("Net") && !InfFile.IsStorageClass(""));
            }
            finally { Rm(d); }
        }

        private static void WorkFolderAndValidation()
        {
            string root = NewTemp("val");
            try
            {
                string work = Path.Combine(root, MicroWinEngine.WorkFolderName);
                C("a missing work folder is fine", MicroWinEngine.CheckWorkDir(work, "en") == null);
                Directory.CreateDirectory(work);
                C("an empty folder is fine", MicroWinEngine.CheckWorkDir(work, "en") == null);
                File.WriteAllText(Path.Combine(work, "user-file.txt"), "x");
                C("a non-empty folder WinForge did not make is never used (or deleted)", MicroWinEngine.CheckWorkDir(work, "en") != null);
                File.WriteAllText(Path.Combine(work, MicroWinEngine.MarkerName), "m");
                C("WinForge's own leftover folder is accepted", MicroWinEngine.CheckWorkDir(work, "en") == null);
                C("other folder names refused", MicroWinEngine.CheckWorkDir(root, "en") != null);
                C("drive root refused", MicroWinEngine.CheckWorkDir(@"C:\", "en") != null);
                C("WorkDirIn", MicroWinEngine.WorkDirIn(@"D:\") == @"D:\WinForge-MicroWin" && MicroWinEngine.WorkDirIn(@"D:\x\WinForge-MicroWin\") == @"D:\x\WinForge-MicroWin");
                C("default work folder on the system drive", MicroWinEngine.DefaultWorkDir().EndsWith(@":\WinForge-MicroWin", StringComparison.OrdinalIgnoreCase), MicroWinEngine.DefaultWorkDir());
                C("required space grows with the ISO", MicroWinEngine.RequiredWorkBytes(7L * MicroWinEngine.GB) > MicroWinEngine.RequiredWorkBytes(5L * MicroWinEngine.GB));
                // measured in Windows Sandbox: 15.7 GB at the peak for an 8.09 GB Windows 11 26H2 ISO (new ISO on the same drive)
                C("required space keeps a 1.5x margin over the measured peak",
                    MicroWinEngine.RequiredWorkBytes((long)(8.09 * MicroWinEngine.GB)) >= (long)(15.7 * 1.5 * MicroWinEngine.GB),
                    (MicroWinEngine.RequiredWorkBytes((long)(8.09 * MicroWinEngine.GB)) / (double)MicroWinEngine.GB).ToString("0.0", CultureInfo.InvariantCulture) + " GB");

                string iso = Path.Combine(root, "src.iso");
                File.WriteAllBytes(iso, new byte[4096]);
                List<WimImageInfo> imgs = WimInfo.ParseXml(SampleXml);
                WimImageInfo img = imgs[0];
                C("default output name", MicroWinEngine.DefaultOutputName(img) == "MicroWin-Win11-26100-Core-tr-TR.iso", MicroWinEngine.DefaultOutputName(img));
                MicroWinOptions o = new MicroWinOptions();
                o.IsoPath = iso; o.ImageIndex = 1; o.OutputIso = Path.Combine(root, "out.iso");
                o.WorkDir = Path.Combine(Path.Combine(root, "w2"), MicroWinEngine.WorkFolderName);
                o.WinForgeExe = iso;
                bool roomy = new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace > MicroWinEngine.RequiredWorkBytes(4096) + MicroWinEngine.GB;
                string v = MicroWinEngine.Validate(o, img, 4096);
                if (roomy) C("valid options pass", v == null, v);
                else I("temp drive has less free space than a build needs; success case not checked (" + v + ")");
                C("no write-test file left behind", Directory.GetFiles(root, ".winforge-write-test-*").Length == 0);

                MicroWinOptions b = o.Clone(); b.OutputIso = iso;
                C("never overwrites the source ISO", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.Lang = "tr"; b.OutputIso = iso;
                C("message in Turkish", MicroWinEngine.Validate(b, img, 4096) == "Yeni ISO kaynak ISO'nun üzerine yazılamaz.", MicroWinEngine.Validate(b, img, 4096));
                b = o.Clone(); b.OutputIso = Path.Combine(o.WorkDir, "x.iso");
                Directory.CreateDirectory(o.WorkDir);
                C("output inside the work folder refused", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.IsoPath = Path.Combine(o.WorkDir, "src.iso"); File.WriteAllBytes(b.IsoPath, new byte[16]);
                C("source inside the work folder refused", MicroWinEngine.Validate(b, img, 4096) != null);
                File.Delete(b.IsoPath);
                b = o.Clone(); b.ImageIndex = 3;
                C("ARM64 refused", MicroWinEngine.Validate(b, imgs[2], 4096) != null);
                b = o.Clone(); b.ImageIndex = 2;
                C("Windows 10 refused", MicroWinEngine.Validate(b, imgs[1], 4096) != null);
                b = o.Clone(); b.ImageIndex = 4;
                C("Server refused", MicroWinEngine.Validate(b, imgs[3], 4096) != null);
                b = o.Clone(); b.ImageIndex = 2;
                C("edition must match the chosen index", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.OutputIso = Path.Combine(root, "out.img");
                C("output must be .iso", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.OutputIso = Path.Combine(Path.Combine(root, "missing"), "o.iso");
                C("output folder must exist", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.IsoPath = Path.Combine(root, "missing.iso");
                C("source must exist", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.WorkDir = Path.Combine(root, "elsewhere");
                C("work folder name enforced", MicroWinEngine.Validate(b, img, 4096) != null);
                b = o.Clone(); b.WorkDir = work; File.Delete(Path.Combine(work, MicroWinEngine.MarkerName));
                C("foreign work folder refused", MicroWinEngine.Validate(b, img, 4096) != null);
                if (roomy)
                {
                    b = o.Clone(); b.LocalAccount = true; b.UserName = "a/b";
                    C("bad account name refused", MicroWinEngine.Validate(b, img, 4096) != null);
                    b = o.Clone(); b.LocalAccount = true; b.UserName = "Ali"; b.Password = new string('x', 128);
                    C("long password refused", MicroWinEngine.Validate(b, img, 4096) != null);
                    b = o.Clone(); b.LocalAccount = true; b.UserName = "Ali"; b.Password = "";
                    C("empty password allowed", MicroWinEngine.Validate(b, img, 4096) == null);
                    b = o.Clone(); b.DriverFolder = Path.Combine(root, "nodrivers");
                    C("missing driver folder refused", MicroWinEngine.Validate(b, img, 4096) != null);
                    b = o.Clone(); b.WinForgeExe = Path.Combine(root, "missing.exe");
                    C("missing WinForge.exe refused when copying", MicroWinEngine.Validate(b, img, 4096) != null);
                    b.CopyWinForge = false;
                    C("not needed when not copying", MicroWinEngine.Validate(b, img, 4096) == null);
                    b = o.Clone();
                    C("too little space refused", MicroWinEngine.Validate(b, img, 900L * 1024 * MicroWinEngine.GB) != null);
                }
            }
            finally { Rm(root); }
        }

        private static void OptionsState()
        {
            MicroWinState s = new MicroWinState();
            foreach (string id in MicroWinState.OptionIds)
            {
                if (id == "account" || id == "drivers") continue;
                bool b = s.Get(id);
                s.Toggle(id);
                bool flipped = s.Get(id) == !b;
                s.Toggle(id);
                C("option " + id + " toggles and back", flipped && s.Get(id) == b);
            }
            s.Options.LocalAccount = true; s.Options.UserName = "Ali";
            s.Toggle("account");
            C("account option only switches off here", !s.Get("account"));
            s.Toggle("account");
            C("account needs the dialog to switch on", !s.Get("account"));
            s.Options.DriverFolder = @"C:\drv";
            s.Toggle("drivers");
            C("driver folder switches off", !s.Get("drivers") && s.Options.DriverFolder == null);
            C("14 options", MicroWinState.OptionIds.Length == 14);
            MicroWinOptions o = new MicroWinOptions();
            C("safe defaults: no account, no driver export", !o.LocalAccount && !o.ExportHostDrivers && o.DriverFolder == null && o.RemoveApps && o.CopyWinForge);
            MicroWinOptions c = o.Clone(); c.UserName = "changed";
            C("Clone is a copy", o.UserName == "");
        }

        private static void Shortcut()
        {
            string d = NewTemp("lnk");
            try
            {
                string lnk = Path.Combine(d, "WinForge.lnk");
                ShellLink.Create(lnk, MicroWinEngine.InstalledExe, @"C:\Program Files\WinForge", "WinForge - Windows utility", MicroWinEngine.InstalledExe);
                C("shortcut written", File.Exists(lnk) && new FileInfo(lnk).Length > 50);
                string target = ShellLink.ReadTarget(lnk);
                C("target kept although it only exists on the new system", string.Equals(target, MicroWinEngine.InstalledExe, StringComparison.OrdinalIgnoreCase), target);
                string mta = null;
                Thread t = new Thread(delegate() { try { ShellLink.Create(Path.Combine(d, "m.lnk"), MicroWinEngine.InstalledExe, null, null, null); mta = ShellLink.ReadTarget(Path.Combine(d, "m.lnk")); } catch (Exception ex) { mta = "ERR " + ex.Message; } });
                t.SetApartmentState(ApartmentState.MTA);
                t.Start(); t.Join();
                C("works on a worker (MTA) thread like the real build", string.Equals(mta, MicroWinEngine.InstalledExe, StringComparison.OrdinalIgnoreCase), mta);
            }
            finally { Rm(d); }
        }

        internal static void MakeBootTree(string src, out string bios, out string efi)
        {
            Directory.CreateDirectory(Path.Combine(src, "boot"));
            Directory.CreateDirectory(Path.Combine(src, @"efi\microsoft\boot"));
            Directory.CreateDirectory(Path.Combine(src, @"sources\tr-tr"));
            bios = Path.Combine(src, @"boot\etfsboot.com");
            efi = Path.Combine(src, @"efi\microsoft\boot\efisys.bin");
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string hb = Path.Combine(win, @"Boot\DVD\PCAT\etfsboot.com"), he = Path.Combine(win, @"Boot\DVD\EFI\en-US\efisys.bin");
            if (File.Exists(hb)) File.Copy(hb, bios, true); else { byte[] b = new byte[4096]; b[510] = 0x55; b[511] = 0xAA; File.WriteAllBytes(bios, b); }
            if (File.Exists(he)) File.Copy(he, efi, true); else { byte[] e = new byte[1474560]; new Random(7).NextBytes(e); File.WriteAllBytes(efi, e); }
            File.WriteAllText(Path.Combine(src, @"sources\readme.txt"), "WinForge MicroWin ISO writer test\r\n");
            File.WriteAllText(Path.Combine(src, @"sources\tr-tr\Türkçe ğüşıöç İ.txt"), "çalışıyor\r\n", Encoding.UTF8);
            byte[] big = new byte[3 * 1024 * 1024 + 123];
            new Random(42).NextBytes(big);
            File.WriteAllBytes(Path.Combine(src, @"sources\data.bin"), big);
            File.WriteAllBytes(Path.Combine(src, @"sources\empty.txt"), new byte[0]);
        }

        internal static long WriteOnWorker(string src, string iso, string label, string bios, string efi, Func<bool> cancel, List<double> progress, out Exception error)
        {
            long size = -99;
            Exception err = null;
            Thread t = new Thread(delegate()
            {
                try
                {
                    size = IsoFile.Write(src, iso, label, bios, efi, delegate(double p) { if (progress != null) lock (progress) progress.Add(p); }, cancel);
                }
                catch (Exception ex) { err = ex; }
            });
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            t.Join();
            error = err;
            return size;
        }

        private static int UdfTag(string iso, long block)
        {
            using (FileStream fs = new FileStream(iso, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] b = new byte[2];
                fs.Position = block * 2048;
                return fs.Read(b, 0, 2) == 2 ? BitConverter.ToUInt16(b, 0) : -1;
            }
        }

        private static void IsoWriter()
        {
            string d = NewTemp("iso");
            try
            {
                string src = Path.Combine(d, "src");
                string bios, efi;
                MakeBootTree(src, out bios, out efi);
                C("label sanitising", IsoFile.SafeLabel("CCCOMA_X64FRE_TR-TR_DV9") == "CCCOMA_X64FRE_TR-TR_DV9" && IsoFile.SafeLabel("My label!") == "MY_LABEL" &&
                    IsoFile.SafeLabel(new string('a', 40)).Length == 32 && IsoFile.SafeLabel("") == "WINFORGE_MICROWIN" && IsoFile.SafeLabel("çç") == "WINFORGE_MICROWIN");

                string iso = Path.Combine(d, "t.iso");
                List<double> prog = new List<double>();
                Exception err;
                Stopwatch sw = Stopwatch.StartNew();
                long size = WriteOnWorker(src, iso, "CCCOMA_X64FRE_TR-TR_DV9", bios, efi, null, prog, out err);
                C("ISO written on a worker thread", err == null && size > 0 && File.Exists(iso) && new FileInfo(iso).Length == size, err != null ? err.Message : size.ToString(CultureInfo.InvariantCulture));
                I("ISO writer: " + size + " bytes in " + sw.ElapsedMilliseconds + " ms");
                C("no .partial left behind", !File.Exists(iso + ".partial"));
                bool mono = prog.Count > 0;
                for (int i = 1; i < prog.Count; i++) if (prog[i] < prog[i - 1]) mono = false;
                C("progress rises to 100%", mono && Math.Abs(prog[prog.Count - 1] - 1.0) < 1e-9, prog.Count.ToString(CultureInfo.InvariantCulture));
                if (err != null) return;

                List<ElToritoEntry> cat = IsoFile.ReadBootCatalog(iso);
                C("El Torito: BIOS no-emulation entry", cat.Exists(delegate(ElToritoEntry e) { return e.Platform == IsoFile.PlatformBios && e.Bootable && e.Media == 0; }), cat.Count.ToString(CultureInfo.InvariantCulture));
                C("El Torito: UEFI no-emulation entry", cat.Exists(delegate(ElToritoEntry e) { return e.Platform == IsoFile.PlatformEfi && e.Bootable && e.Media == 0; }));
                string detail;
                C("boot images on the disc match byte for byte", IsoFile.BootImagesMatch(iso, bios, efi, out detail), detail);
                I("boot catalog: " + detail);
                C("UDF anchor at block 256", UdfTag(iso, 256) == 2);
                C("a wrong expectation is detected", !IsoFile.BootImagesMatch(iso, null, efi, out detail) && !IsoFile.BootImagesMatch(iso, efi, bios, out detail));

                string iso2 = Path.Combine(d, "uefi-only.iso");
                WriteOnWorker(src, iso2, "X", null, efi, null, null, out err);
                List<ElToritoEntry> cat2 = err == null ? IsoFile.ReadBootCatalog(iso2) : new List<ElToritoEntry>();
                C("UEFI-only ISO", err == null && cat2.Count == 1 && cat2[0].Platform == IsoFile.PlatformEfi && IsoFile.BootImagesMatch(iso2, null, efi, out detail), err != null ? err.Message : detail);

                string iso3 = Path.Combine(d, "cancelled.iso");
                long r3 = WriteOnWorker(src, iso3, "X", bios, efi, delegate { return true; }, null, out err);
                C("Stop: returns -1 and leaves no file", err == null && r3 == -1 && !File.Exists(iso3) && !File.Exists(iso3 + ".partial"));

                string iso4 = Path.Combine(d, "existing.iso");
                File.WriteAllText(iso4, "old content");
                long r4 = WriteOnWorker(src, iso4, "X", bios, efi, null, null, out err);
                C("replaces an existing file", err == null && r4 > 0 && new FileInfo(iso4).Length == r4);

                long r5 = WriteOnWorker(Path.Combine(d, "no-such-dir"), Path.Combine(d, "bad.iso"), "X", bios, efi, null, null, out err);
                C("missing source folder throws and leaves no file", err != null && !File.Exists(Path.Combine(d, "bad.iso")) && !File.Exists(Path.Combine(d, "bad.iso.partial")));
                bool threw = false;
                try { IsoFile.Write(src, Path.Combine(d, "nb.iso"), "X", null, null, null, null); } catch (InvalidOperationException) { threw = true; }
                C("no boot image refused", threw);
                C("non-ISO file has no boot catalog", IsoFile.ReadBootCatalog(efi).Count == 0);
            }
            finally { Rm(d); }
        }

        // ============================================================ UI (demo)
        private static List<ClickZone> Render(ForgeContentPanel p)
        {
            using (Bitmap b = new Bitmap(Math.Max(1, p.Width), Math.Max(1, p.Height))) p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
            return new List<ClickZone>(TestMain.Field<List<ClickZone>>(p, "_zones"));
        }

        private static int Count(List<ClickZone> z, string key)
        {
            int n = 0;
            foreach (ClickZone c in z) if (c.ActionKey == key) n++;
            return n;
        }

        public static void RunUi()
        {
            TestMain.S("MicroWin tab (demo, no system changes)");
            using (MainForm f = TestMain.NewForm(6, "en", 96f))
            {
                ForgeContentPanel p = TestMain.Field<ForgeContentPanel>(f, "_content");
                MicroWinState mw = p.MicroWin;
                p.Size = new Size(940, 3200);   // the whole tab on screen: click zones exist only for visible cards
                p.Configure(1f, "en", 6, true, false);
                List<ClickZone> z = Render(p);
                C("14 option zones", Count(z, "mw_opt") == 14, Count(z, "mw_opt").ToString(CultureInfo.InvariantCulture));
                C("every edition except the chosen one is clickable", Count(z, "mw_edition") == mw.Images.Count - 1, Count(z, "mw_edition").ToString(CultureInfo.InvariantCulture));
                C("build button (admin)", Count(z, "mw_build") == 1);
                foreach (string k in new string[] { "mw_pick_iso", "mw_download", "mw_out", "mw_workdir", "mw_account" })
                    C(k + " zone", Count(z, k) == 1);
                C("content height covers the tab", TestMain.Field<int>(p, "_contentHeight") > 900, TestMain.Field<int>(p, "_contentHeight").ToString(CultureInfo.InvariantCulture));

                bool before = mw.Options.RemoveApps;
                TestMain.Call(f, "OnContentAction", "mw_opt", "apps");
                C("click toggles an option", mw.Options.RemoveApps == !before);
                TestMain.Call(f, "OnContentAction", "mw_opt", "apps");
                C("and back", mw.Options.RemoveApps == before);

                TestMain.Call(f, "OnContentAction", "mw_opt", "account");
                C("account switches off", !mw.Options.LocalAccount);
                TestMain.Call(f, "OnContentAction", "mw_opt", "account");
                C("account stays off without its dialog (demo)", !mw.Options.LocalAccount);
                z = Render(p);
                C("no Change… button when the account is off", Count(z, "mw_account") == 0);

                WimImageInfo home = mw.Images[0];
                TestMain.Call(f, "OnContentAction", "mw_edition", home);
                C("edition switch renames the default output", mw.Options.ImageIndex == home.Index && mw.Options.OutputIso.EndsWith(@"\MicroWin-Win11-26200-Core-en-US.iso", StringComparison.Ordinal), mw.Options.OutputIso);
                WimImageInfo arm = new WimImageInfo();
                arm.Index = 99; arm.Arch = 12; arm.InstallationType = "Client"; arm.Major = 10; arm.Build = 26200; arm.Name = "Windows 11 Pro ARM";
                mw.Images.Add(arm);
                TestMain.Call(f, "OnContentAction", "mw_edition", arm);
                C("an unsupported edition cannot be chosen", mw.Options.ImageIndex == home.Index);
                z = Render(p);
                bool armZone = false;
                foreach (ClickZone c in z) if (c.ActionKey == "mw_edition" && c.Payload == arm) armZone = true;
                C("unsupported edition has no click zone", !armZone);
                mw.Images.Remove(arm);

                TestMain.Call(f, "OnContentAction", "mw_build", null);
                C("build does nothing in demo mode", !TestMain.Field<bool>(f, "_isBusy"));

                p.Configure(1f, "en", 6, false, false);
                z = Render(p);
                C("no build button for a standard user", Count(z, "mw_build") == 0 && Count(z, "mw_opt") == 14);
                p.Configure(1f, "tr", 6, true, true);
                z = Render(p);
                C("busy: everything locked except the download link", Count(z, "mw_opt") == 0 && Count(z, "mw_pick_iso") == 0 && Count(z, "mw_edition") == 0 && Count(z, "mw_build") == 0 && Count(z, "mw_download") == 1);

                foreach (string lang in new string[] { "en", "tr", "zh" })
                    foreach (int w in new int[] { 560, 780, 1200 })
                        foreach (float sc in new float[] { 1f, 1.5f })
                        {
                            p.Size = new Size((int)(w * sc), 3600);
                            p.Configure(sc, lang, 6, true, false);
                            z = Render(p);
                            TestMain.CheckZones("microwin " + lang + " " + w + " x" + sc, z, p.ClientSize.Width - (float)Math.Round(10f * sc) + 1, p.Height);
                            C("microwin " + lang + " " + w + " x" + sc + ": all options clickable", Count(z, "mw_opt") == 14, Count(z, "mw_opt").ToString(CultureInfo.InvariantCulture));
                        }

                p.Size = new Size(940, 3200);
                mw.Images.Clear(); mw.Options.ImageIndex = 0; mw.Options.IsoPath = null; mw.Options.OutputIso = null; mw.IsoBytes = 0;
                p.Configure(1f, "en", 6, true, false);
                z = Render(p);
                C("no ISO yet: pick + download only", Count(z, "mw_pick_iso") == 1 && Count(z, "mw_build") == 0 && Count(z, "mw_out") == 0 && Count(z, "mw_edition") == 0);
                mw.Reading = true;
                z = Render(p);
                C("while reading: ISO picker and options locked", Count(z, "mw_pick_iso") == 0 && Count(z, "mw_opt") == 0);
                TestMain.Call(f, "OnContentAction", "mw_opt", "apps");
                C("clicks ignored while reading", mw.Options.RemoveApps == before);
                mw.Reading = false;
                mw.Error = "Bu ISO kullanılamıyor.";
                z = Render(p);
                C("error state renders", Count(z, "mw_pick_iso") == 1);
                mw.Error = "";
                mw.LastOutput = @"C:\Users\Demo\Downloads\MicroWin.iso"; mw.LastOutputBytes = 4200000000L;
                mw.Images.Add(home); mw.Options.ImageIndex = home.Index; mw.Options.IsoPath = @"C:\x.iso"; mw.Options.OutputIso = @"C:\out.iso";
                z = Render(p);
                C("after a build: Show the ISO", Count(z, "mw_open") == 1 && Count(z, "mw_build") == 1);
                TestMain.CheckZones("microwin after build", z, p.ClientSize.Width - 9, p.Height);

                // the window chrome: 7 tabs + Restore Point moved into the header
                f.ClientSize = new Size(960, 700);
                using (Bitmap bmp = new Bitmap(f.Width, f.Height)) f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                List<ClickZone> chrome = TestMain.Field<List<ClickZone>>(f, "_chromeZones");
                int tabs = 0; bool restore = false;
                foreach (ClickZone c in chrome) { if (c.ActionKey.StartsWith("tab_", StringComparison.Ordinal)) tabs++; if (c.ActionKey == "quick_restore") restore = true; }
                C("7 tabs", tabs == 7, tabs.ToString(CultureInfo.InvariantCulture));
                C("Restore Point button in the header", restore);
                TestMain.Call(f, "HandleChromeClick", "tab_6");
                C("tab_6 opens MicroWin", TestMain.Field<int>(f, "_activeTab") == 6);
                TestMain.Call(f, "HandleChromeClick", "tab_2");
                TestMain.Call(f, "HandleChromeClick", "tab_6");
                C("switching back keeps the MicroWin state", mw.Options.ImageIndex == home.Index);
            }
        }

        // ============================================================ INTEGRATION (Windows Sandbox)
        private static readonly Action<string> L = delegate(string s) { Log.Write("    " + s); TestMain.O("      " + s); };
        private static readonly Action<string> Quiet = delegate(string s) { Log.Write("    " + s); };

        private static string GbS(long b) { return (b / (double)MicroWinEngine.GB).ToString("0.00", CultureInfo.InvariantCulture) + " GB"; }

        private static string FindIso()
        {
            string named = @"C:\wf\in\iso.txt";
            if (File.Exists(named))
            {
                string f = Path.Combine(@"C:\wf\iso", File.ReadAllText(named).Trim().TrimStart('\uFEFF'));
                return File.Exists(f) ? f : null;
            }
            foreach (string dir in new string[] { @"C:\wf\iso", @"C:\wf\in" })
                if (Directory.Exists(dir))
                    foreach (string f in Directory.GetFiles(dir, "*.iso"))
                        if (new FileInfo(f).Length > (1L << 30)) return f;
            return null;
        }

        private static int Dism(string args, StringBuilder capture)
        {
            return DismTool.Run(args, Quiet, null, null, capture ?? new StringBuilder(), 3600000);
        }

        private static bool NoWinForgeHives()
        {
            foreach (string n in Registry.LocalMachine.GetSubKeyNames())
                if (n.StartsWith(OfflineRegistry.Prefix, StringComparison.OrdinalIgnoreCase) || n.StartsWith("WF_CHK_", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static void NoLeftovers(string ctx, string iso)
        {
            StringBuilder sb = new StringBuilder();
            Dism("/Get-MountedImageInfo", sb);
            List<string> mounts = DismTool.ParseMountDirs(sb.ToString());
            C(ctx + ": no mounted Windows image", mounts.Count == 0, string.Join(", ", mounts.ToArray()));
            C(ctx + ": no registry hive left loaded", NoWinForgeHives());
            C(ctx + ": work folder removed", !Directory.Exists(MicroWinEngine.DefaultWorkDir()));
            C(ctx + ": source ISO closed", !DiskImage.IsAttached(iso));
        }

        private static MicroWinOptions Base(string iso, WimImageInfo img, string output)
        {
            MicroWinOptions o = new MicroWinOptions();
            o.IsoPath = iso; o.ImageIndex = img.Index; o.OutputIso = output; o.Lang = "en";
            o.WorkDir = MicroWinEngine.DefaultWorkDir();
            o.CopyWinForge = false;
            return o;
        }

        public static void RunIntegration(string outDir, string guiExe)
        {
            TestMain.S("MicroWin: ISO writer at full size, opened by Windows");
            TestMain.G("file over 4 GB, drive letter, reopen", LargeFileIso);
            TestMain.G("the MicroWin tab refuses files that are no Windows ISO", UiRefusesBadDiscs);
            TestMain.G("keys only TrustedInstaller may change are edited, permissions kept", ProtectedKeys);

            TestMain.S("MicroWin: real Windows 11 ISO, end to end");
            string iso = FindIso();
            if (iso == null) { I("MicroWin end-to-end skipped: no ISO mapped (tests\\run-tests.ps1 -Mode sandbox -Iso <file>)"); return; }
            long isoBytes = new FileInfo(iso).Length;
            I("source " + iso + " (" + GbS(isoBytes) + "); C: free " + GbS(new DriveInfo("C").AvailableFreeSpace) + "; " + Environment.ProcessorCount + " CPUs");
            string results = Path.Combine(outDir, "microwin");
            Directory.CreateDirectory(results);

            List<WimImageInfo> eds = null;
            string label = null, srcImageName = null;
            int srcFiles = 0;
            bool srcUnattend = false;
            string srcBios = Path.Combine(results, "src-etfsboot.com"), srcEfi = Path.Combine(results, "src-efisys.bin");
            TestMain.G("read editions", delegate
            {
                bool ours;
                string root = DiskImage.Attach(iso, out ours, L);
                try
                {
                    string img = Path.Combine(root, @"sources\install.wim");
                    if (!File.Exists(img)) img = Path.Combine(root, @"sources\install.esd");
                    srcImageName = Path.GetFileName(img);
                    eds = WimInfo.Read(img);
                    label = new DriveInfo(root).VolumeLabel;
                    File.Copy(Path.Combine(root, @"boot\etfsboot.com"), srcBios, true);
                    File.Copy(Path.Combine(root, @"efi\microsoft\boot\efisys.bin"), srcEfi, true);
                    srcFiles = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length;
                    srcUnattend = File.Exists(Path.Combine(root, "autounattend.xml"));
                    C("ISO opened by our code", ours);
                }
                finally { if (ours) DiskImage.Detach(iso, L); }
            });
            if (!C("editions read", eds != null && eds.Count > 0)) return;
            foreach (WimImageInfo w in eds)
                I("  " + w.Index + ". " + w.Title + " · " + w.EditionId + " · " + w.VersionText + " · " + w.ArchName + " · " + w.DefaultLanguage + " · " + GbS(w.TotalBytes) + (w.Supported ? "" : "  (unsupported)"));
            WimImageInfo pro = eds.Find(delegate(WimImageInfo w) { return w.Supported && w.EditionId == "Professional"; }) ?? eds.Find(delegate(WimImageInfo w) { return w.Supported; });
            if (!C("a supported Windows 11 x64 edition", pro != null)) return;
            C("volume label read (" + label + ")", !string.IsNullOrEmpty(label));
            C("source ISO closed after reading", !DiskImage.IsAttached(iso));
            Directory.CreateDirectory(@"C:\wfout");

            TestMain.G("the MicroWin tab reads the ISO", delegate { UiReadIso(iso, eds.Count); });
            TestMain.G("foreign work folder is never touched", delegate { ForeignWorkFolder(iso, pro); });
            TestMain.G("leftovers of an interrupted run are cleaned up", delegate { StaleCleanup(iso, pro); });
            TestMain.G("full build", delegate { FullBuild(iso, isoBytes, pro, label, srcBios, srcEfi, srcFiles, srcUnattend, guiExe, outDir); });
            TestMain.G("Stop right after mounting", delegate { CancelBuild(iso, pro, "Removing preinstalled apps", 0); });
            TestMain.G("Stop in the middle of DISM servicing", delegate { CancelBuild(iso, pro, "Cleaning up the component store", 45); });
        }

        private static string Sddl(RegistryKey k)
        {
            const AccessControlSections parts = AccessControlSections.Owner | AccessControlSections.Access;
            return k.GetAccessControl(parts).GetSecurityDescriptorSddlForm(parts);
        }

        /// <summary>This process's backup/restore privilege rows as whoami (a child gets a copy of our token) prints them.</summary>
        private static string PrivilegeRows()
        {
            StringBuilder sb = new StringBuilder();
            WinNative.RunProcessStreaming("whoami.exe", "/priv /fo csv /nh", delegate(string line)
            {
                if (line.IndexOf("SeBackupPrivilege", StringComparison.Ordinal) >= 0 || line.IndexOf("SeRestorePrivilege", StringComparison.Ordinal) >= 0)
                    sb.AppendLine(line.Trim());
            }, null, 30000);
            return sb.ToString();
        }

        /// <summary>
        /// Some keys of a Windows image refuse even administrators (owner TrustedInstaller, read-only for everyone else), e.g.
        /// Microsoft\Windows\CurrentVersion\Communications since 24H2. Apply must still make those edits, through the
        /// backup/restore privileges, leave the keys' permissions exactly as they were and switch the privileges back off.
        /// </summary>
        private static void ProtectedKeys()
        {
            const string live = @"SOFTWARE\WinForgeProtectedTest";
            string img = @"C:\wfprot", hive = Path.Combine(img, @"Windows\System32\config\SOFTWARE");
            if (Directory.Exists(img)) Directory.Delete(img, true);
            Directory.CreateDirectory(Path.GetDirectoryName(hive));
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(live + @"\Communications")) k.SetValue("Old", 5, RegistryValueKind.DWord);
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(live + @"\Doomed\Child")) k.SetValue("X", 1, RegistryValueKind.DWord);
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(live + @"\Open")) k.SetValue("Seed", 1, RegistryValueKind.DWord);
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(live + @"\Mixed\Locked")) k.SetValue("Y", 1, RegistryValueKind.DWord);
            foreach (string sub in new string[] { @"Doomed\Child", "Doomed", "Communications", @"Mixed\Locked" })
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(live + "\\" + sub, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ChangePermissions | RegistryRights.ReadPermissions))
                {
                    RegistrySecurity rs = new RegistrySecurity();
                    rs.SetAccessRuleProtection(true, false);
                    foreach (string sid in new string[] { "S-1-5-32-544", "S-1-5-18", "S-1-5-32-545" })
                        rs.AddAccessRule(new RegistryAccessRule(new SecurityIdentifier(sid), RegistryRights.ReadKey, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
                    k.SetAccessControl(rs);
                }
            bool refuses = false;
            try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(live + @"\Communications", true)) { } }
            catch (System.Security.SecurityException) { refuses = true; }
            catch (UnauthorizedAccessException) { refuses = true; }
            C("test key refuses a normal write, like the real one", refuses);
            string sddlBefore;
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(live + @"\Communications")) sddlBefore = Sddl(k);
            C("hive of the test keys saved", WinNative.RunProcessStreaming("reg.exe", "save \"HKLM\\" + live + "\" \"" + hive + "\" /y", null, null, 60000) == 0 && File.Exists(hive));

            List<OfflineRegEdit> edits = new List<OfflineRegEdit>();
            edits.Add(OfflineRegEdit.Dword(OfflineHive.Software, "Communications", "ConfigureChatAutoInstall", 0));
            edits.Add(OfflineRegEdit.Dword(OfflineHive.Software, @"Communications\Created", "New", 7));
            edits.Add(OfflineRegEdit.DeleteValue(OfflineHive.Software, "Communications", "Old"));
            edits.Add(OfflineRegEdit.DeleteKey(OfflineHive.Software, "Doomed"));
            edits.Add(OfflineRegEdit.DeleteKey(OfflineHive.Software, "Mixed"));   // writable key with a protected subkey
            edits.Add(OfflineRegEdit.Dword(OfflineHive.Software, "Open", "Plain", 1));
            List<string> lines = new List<string>();
            string privBefore = PrivilegeRows();
            int failed = OfflineRegistry.Apply(img, edits, new OfflineHive[] { OfflineHive.Software }, delegate(string s) { lines.Add(s); Quiet(s); });
            C("every edit made", failed == 0, failed + " failed: " + string.Join(" | ", lines.ToArray()));
            C("protected keys went through the backup/restore path", lines.FindAll(delegate(string s) { return s.Contains("(protected key)"); }).Count == 5,
                string.Join(" | ", lines.ToArray()));
            C("a normal key is written the normal way", lines.Exists(delegate(string s) { return s.Contains("Open -> Plain") && !s.Contains("(protected key)"); }));
            C("backup/restore privileges switched back off", privBefore.Length > 0 && PrivilegeRows() == privBefore, privBefore.Trim());

            const string chk = "WF_CHK_PROTECTED";
            if (!C("edited hive loads", OfflineRegistry.Load(chk, hive, Quiet))) return;
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(chk, false))
                {
                    using (RegistryKey k = root.OpenSubKey("Communications", false))
                    {
                        object v = k == null ? null : k.GetValue("ConfigureChatAutoInstall");
                        C("value set on a protected key", v is int && (int)v == 0, v == null ? "<missing>" : v.ToString());
                        C("value removed from a protected key", k != null && k.GetValue("Old") == null);
                        string after = k == null ? "<missing>" : Sddl(k);
                        C("permissions of the protected key unchanged", after == sddlBefore, after + " vs " + sddlBefore);
                    }
                    using (RegistryKey k = root.OpenSubKey(@"Communications\Created", false))
                        C("subkey created under a protected key", k != null && 7.Equals(k.GetValue("New")));
                    using (RegistryKey k = root.OpenSubKey("Doomed", false)) C("protected key tree deleted", k == null);
                    using (RegistryKey k = root.OpenSubKey("Mixed", false)) C("key with a protected subkey deleted", k == null);
                    using (RegistryKey k = root.OpenSubKey("Open", false)) C("normal key written", k != null && 1.Equals(k.GetValue("Plain")) && 1.Equals(k.GetValue("Seed")));
                }
            }
            finally { C("edited hive unloads", OfflineRegistry.Unload(chk, Quiet)); }
            C("no registry hive left loaded", NoWinForgeHives());
        }

        private static bool SameArr(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>A single-edition install.wim can be over 4 GB: UDF must carry it whole, and Windows must open the ISO.</summary>
        private static void LargeFileIso()
        {
            string dir = @"C:\wfbig", src = Path.Combine(dir, "src"), iso = Path.Combine(dir, "big-file.iso");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            string bios, efi;
            MakeBootTree(src, out bios, out efi);
            string big = Path.Combine(src, @"sources\install.wim");
            long size = (4L << 30) + 123456789;
            long[] at = { 0, (4L << 30) - (512 << 10), size - (1 << 20) };
            byte[][] marks = new byte[at.Length][];
            using (new FileStream(big, FileMode.CreateNew, FileAccess.Write)) { }
            WinNative.RunProcessStreaming("fsutil.exe", "sparse setflag \"" + big + "\"", Quiet, null, 60000);
            Random rnd = new Random(4242);
            using (FileStream fs = new FileStream(big, FileMode.Open, FileAccess.Write))
            {
                fs.SetLength(size);
                for (int i = 0; i < at.Length; i++)
                {
                    marks[i] = new byte[1 << 20];
                    rnd.NextBytes(marks[i]);
                    fs.Position = at[i];
                    fs.Write(marks[i], 0, marks[i].Length);
                }
            }
            Stopwatch sw = Stopwatch.StartNew();
            long written = IsoFile.Write(src, iso, "WF_BIG_FILE", bios, efi, null, null);
            I("ISO with a " + GbS(size) + " file written in " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            C("ISO written", written > size && File.Exists(iso) && new FileInfo(iso).Length == written, written.ToString(CultureInfo.InvariantCulture));
            string detail;
            C("boot catalog intact", IsoFile.BootImagesMatch(iso, bios, efi, out detail), detail);
            File.Delete(big);
            bool ours, again;
            string root = DiskImage.Attach(iso, out ours, L);
            try
            {
                C("Windows opens the ISO with a drive letter", ours && root != null && root.Length == 3 && Directory.Exists(root), root);
                string root2 = DiskImage.Attach(iso, out again, L);
                C("opening it again reuses the same drive", !again && root2 == root, root2);
                C("volume label", new DriveInfo(root).VolumeLabel == "WF_BIG_FILE", new DriveInfo(root).VolumeLabel);
                FileInfo fi = new FileInfo(Path.Combine(root, @"sources\install.wim"));
                C("file over 4 GB: full size", fi.Exists && fi.Length == size, fi.Exists ? fi.Length.ToString(CultureInfo.InvariantCulture) : "missing");
                if (fi.Exists)
                    using (FileStream fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read))
                    {
                        for (int i = 0; i < at.Length; i++)
                        {
                            byte[] b = new byte[marks[i].Length];
                            fs.Position = at[i];
                            int n = WimInfo.ReadFully(fs, b, b.Length);
                            C("file over 4 GB: bytes at " + GbS(at[i]) + " intact", n == b.Length && SameArr(b, marks[i]));
                        }
                        byte[] z = new byte[1 << 16];
                        fs.Position = 2L << 30;
                        bool zeros = WimInfo.ReadFully(fs, z, z.Length) == z.Length && Array.TrueForAll(z, delegate(byte v) { return v == 0; });
                        C("file over 4 GB: unwritten middle reads as zeros", zeros);
                    }
                C("Turkish file name kept", File.Exists(Path.Combine(root, @"sources\tr-tr\Türkçe ğüşıöç İ.txt")));
                C("empty file kept", File.Exists(Path.Combine(root, @"sources\empty.txt")) && new FileInfo(Path.Combine(root, @"sources\empty.txt")).Length == 0);
            }
            finally { DiskImage.Detach(iso, L); }
            C("ISO closed again", !DiskImage.IsAttached(iso));
            Directory.Delete(dir, true);
        }

        /// <summary>The tab's own ISO reader (the code behind "Choose ISO..."), with a real ISO and with files that are not one.</summary>
        private static void UiReadIso(string iso, int editions)
        {
            using (MainForm f = TestMain.NewForm(6, "tr", 96f))
            {
                object[] a = { iso, null };
                List<WimImageInfo> l = (List<WimImageInfo>)TestMain.Call(f, "MicroWinReadIso", a);
                C("tab lists every edition of the ISO", l != null && l.Count == editions && a[1] == null, a[1] as string);
                C("tab closes the ISO after reading", !DiskImage.IsAttached(iso));
            }
        }

        /// <summary>The tab's own ISO reader refuses, in the UI language, files that are no Windows installation ISO.</summary>
        private static void UiRefusesBadDiscs()
        {
            Directory.CreateDirectory(@"C:\wfout");
            using (MainForm f = TestMain.NewForm(6, "tr", 96f))
            {
                object[] a;
                List<WimImageInfo> l;
                string bad = @"C:\wfout\not-a-disc.iso";
                File.WriteAllText(bad, "not a disc image");
                a = new object[] { bad, null };
                l = (List<WimImageInfo>)TestMain.Call(f, "MicroWinReadIso", a);
                C("a file that is not a disc image is refused, in Turkish", l == null && (a[1] as string) == "Windows bu dosyayı disk görüntüsü olarak açamadı.", a[1] as string);
                File.Delete(bad);

                string dir = @"C:\wfdisc", src = Path.Combine(dir, "src"), plain = Path.Combine(dir, "data.iso");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                string bios, efi;
                MakeBootTree(src, out bios, out efi);
                IsoFile.Write(src, plain, "DATA", bios, efi, null, null);
                a = new object[] { plain, null };
                l = (List<WimImageInfo>)TestMain.Call(f, "MicroWinReadIso", a);
                C("a disc without Windows is refused, in Turkish", l == null && (a[1] as string) == "Bu bir Windows kurulum ISO'su değil (sources\\install.wim yok).", a[1] as string);
                C("that disc is closed again", !DiskImage.IsAttached(plain));

                File.WriteAllBytes(Path.Combine(src, @"sources\install.wim"), new byte[4096]);
                File.Delete(plain);
                IsoFile.Write(src, plain, "DATA", bios, efi, null, null);
                a = new object[] { plain, null };
                l = (List<WimImageInfo>)TestMain.Call(f, "MicroWinReadIso", a);
                C("a disc without Windows Setup (no boot.wim) is refused, in Turkish", l == null && (a[1] as string) == "Bu ISO önyüklenebilir bir Windows kurulum medyası değil (önyükleme dosyaları yok).", a[1] as string);

                File.WriteAllBytes(Path.Combine(src, @"sources\boot.wim"), new byte[4096]);
                File.Delete(plain);
                IsoFile.Write(src, plain, "DATA", bios, efi, null, null);
                a = new object[] { plain, null };
                l = (List<WimImageInfo>)TestMain.Call(f, "MicroWinReadIso", a);
                C("a broken Windows image is refused, in Turkish", l == null && (a[1] as string) == "Bu ISO'daki Windows görüntüsü okunamadı.", a[1] as string);
                C("that disc is closed again too", !DiskImage.IsAttached(plain));
                Directory.Delete(dir, true);
            }
        }

        private static void ForeignWorkFolder(string iso, WimImageInfo pro)
        {
            string work = MicroWinEngine.DefaultWorkDir();
            Directory.CreateDirectory(work);
            string userFile = Path.Combine(work, "my-notes.txt");
            File.WriteAllText(userFile, "user data");
            string outp;
            MicroWinResult r = MicroWinEngine.Build(Base(iso, pro, @"C:\wfout\never.iso"), L, null, null, out outp);
            C("refused: folder not made by WinForge", r == MicroWinResult.Failed);
            C("the user's file is still there", File.Exists(userFile) && File.ReadAllText(userFile) == "user data");
            C("source ISO was not even opened", !DiskImage.IsAttached(iso));
            Directory.Delete(work, true);
        }

        private static void StaleCleanup(string iso, WimImageInfo pro)
        {
            string work = MicroWinEngine.DefaultWorkDir();
            string tiny = Path.Combine(work, "tiny"), mount = Path.Combine(work, "mount"), wim = Path.Combine(work, "tiny.wim");
            Directory.CreateDirectory(tiny);
            Directory.CreateDirectory(mount);
            File.WriteAllText(Path.Combine(work, MicroWinEngine.MarkerName), "m");
            File.WriteAllText(Path.Combine(tiny, "a.txt"), "x");
            C("tiny image captured", Dism("/Capture-Image /ImageFile:\"" + wim + "\" /CaptureDir:\"" + tiny + "\" /Name:tiny", null) == 0);
            C("tiny image left mounted", Dism("/Mount-Image /ImageFile:\"" + wim + "\" /Index:1 /MountDir:\"" + mount + "\"", null) == 0);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\WinForgeTest\MwHive")) k.SetValue("v", 1);
            string hive = Path.Combine(work, "h.hiv");
            WinNative.RunProcessStreaming("reg.exe", "save \"HKCU\\Software\\WinForgeTest\\MwHive\" \"" + hive + "\" /y", null, null, 60000);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\WinForgeTest\MwHive", false);
            C("hive left loaded", OfflineRegistry.Load(OfflineRegistry.KeyName(OfflineHive.Software), hive, L));

            string outp;
            MicroWinResult r = MicroWinEngine.Build(Base(iso, pro, @"C:\no\such\folder\x.iso"), L, null, null, out outp);
            C("run with a bad output folder fails", r == MicroWinResult.Failed);
            NoLeftovers("after cleaning an interrupted run", iso);
        }

        private static void FullBuild(string iso, long isoBytes, WimImageInfo pro, string label, string srcBios, string srcEfi, int srcFiles, bool srcUnattend, string guiExe, string outDir)
        {
            MicroWinOptions o = Base(iso, pro, @"C:\wfout\MicroWin-test.iso");
            // empty password (encoded like Windows SIM does): the virtual machine test signs in without typing any password;
            // non-empty passwords are covered by the unit tests
            o.LocalAccount = true; o.UserName = "MicroTest"; o.Password = "";
            o.ExportHostDrivers = true;
            o.CopyWinForge = true; o.WinForgeExe = guiExe;
            List<string> steps = new List<string>();
            double last = -1;
            bool forward = true;
            Stopwatch sw = Stopwatch.StartNew();
            string outp;
            long minFree = long.MaxValue;
            MicroWinResult r = MicroWinEngine.Build(o, L, delegate(double p, string t)
            {
                if (p + 1e-9 < last) forward = false;
                last = p;
                long free = new DriveInfo("C").AvailableFreeSpace;
                if (free < minFree) minFree = free;
                if (steps.Count == 0 || steps[steps.Count - 1] != t)
                {
                    steps.Add(t);
                    TestMain.O("    [" + ((int)sw.Elapsed.TotalMinutes).ToString("00", CultureInfo.InvariantCulture) + ":" + sw.Elapsed.Seconds.ToString("00", CultureInfo.InvariantCulture) + "] " + t + "  (C: free " + GbS(free) + ")");
                }
            }, null, out outp);
            I("build took " + sw.Elapsed.TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture) + " min; lowest C: free " + GbS(minFree));
            if (!C("build succeeded", r == MicroWinResult.Success && outp == o.OutputIso && File.Exists(outp), r.ToString())) { NoLeftovers("after the failed build", iso); return; }
            C("progress only moves forward and ends at 100%", forward && Math.Abs(last - 1) < 1e-6, last.ToString(CultureInfo.InvariantCulture));
            C("every step reported", steps.Count >= 15, steps.Count + ": " + string.Join(" / ", steps.ToArray()));
            NoLeftovers("after the build", iso);

            string detail;
            C("boot catalog: the source ISO's BIOS and UEFI boot images", IsoFile.BootImagesMatch(o.OutputIso, srcBios, srcEfi, out detail), detail);
            long outBytes = new FileInfo(o.OutputIso).Length;
            I("new ISO " + GbS(outBytes) + " (source " + GbS(isoBytes) + ")");
            C("new ISO is smaller than the source", outBytes < isoBytes);

            bool ours;
            string root = DiskImage.Attach(o.OutputIso, out ours, L);
            try
            {
                C("volume label kept", string.Equals(new DriveInfo(root).VolumeLabel, IsoFile.SafeLabel(label), StringComparison.OrdinalIgnoreCase), new DriveInfo(root).VolumeLabel);
                int files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length;
                C("all installation files present", files == srcFiles + (srcUnattend ? 0 : 1), files + " vs " + srcFiles);
                List<WimImageInfo> imgs = WimInfo.Read(Path.Combine(root, @"sources\install.wim"));
                C("one edition, the chosen one", imgs.Count == 1 && imgs[0].EditionId == pro.EditionId && imgs[0].Build == pro.Build && imgs[0].Arch == 9);
                if (imgs.Count == 1) I("installed size " + GbS(imgs[0].TotalBytes) + " (original " + GbS(pro.TotalBytes) + ")");
                C("installed size is smaller", imgs.Count == 1 && imgs[0].TotalBytes < pro.TotalBytes);
                string ua = File.ReadAllText(Path.Combine(root, "autounattend.xml"));
                XmlDocument u = Load(ua);
                string enc = Val(u, "Value");
                C("answer file: local account, empty password", Val(u, "Name") == "MicroTest" && enc != null && Encoding.Unicode.GetString(Convert.FromBase64String(enc)) == "Password");
                C("answer file: network and Microsoft account pages hidden", Val(u, "HideWirelessSetupInOOBE") == "true" && Val(u, "HideOnlineAccountScreens") == "true");
                C("answer file: privacy page skipped", Val(u, "ProtectYourPC") == "3");
                InspectImage(Path.Combine(root, @"sources\install.wim"), o, guiExe);
                InspectSetup(Path.Combine(root, @"sources\boot.wim"), o);
            }
            finally { if (ours) DiskImage.Detach(o.OutputIso, L); }
            C("new ISO closed again", !DiskImage.IsAttached(o.OutputIso));
            NoLeftovers("after checking the new ISO", iso);
            try
            {
                string keep = Path.Combine(Path.GetDirectoryName(outDir.TrimEnd('\\')), "MicroWin-test.iso");
                File.Copy(o.OutputIso, keep, true);
                I("new ISO copied to " + keep + " for the virtual machine tests");
            }
            catch (Exception ex) { I("could not copy the ISO out: " + ex.Message); }
        }

        private static bool SameBytes(string a, string b)
        {
            byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        private static void InspectImage(string wim, MicroWinOptions o, string guiExe)
        {
            string chk = @"C:\wfchk";
            if (Directory.Exists(chk)) Directory.Delete(chk, true);
            string mnt = Path.Combine(chk, "mount");
            Directory.CreateDirectory(mnt);
            int rc = Dism("/Mount-Image /ImageFile:\"" + wim + "\" /Index:1 /MountDir:\"" + mnt + "\" /ReadOnly", null);
            if (!C("new install.wim mounts", rc == 0, rc.ToString(CultureInfo.InvariantCulture))) return;
            try
            {
                string exe = Path.Combine(mnt, @"Program Files\WinForge\WinForge.exe");
                C("WinForge.exe in Program Files", File.Exists(exe) && SameBytes(exe, guiExe));
                foreach (string lnk in new string[] { Path.Combine(mnt, @"Users\Public\Desktop\WinForge.lnk"), Path.Combine(mnt, @"ProgramData\Microsoft\Windows\Start Menu\Programs\WinForge.lnk") })
                    C("shortcut " + lnk.Substring(mnt.Length), File.Exists(lnk) && string.Equals(ShellLink.ReadTarget(lnk), MicroWinEngine.InstalledExe, StringComparison.OrdinalIgnoreCase));

                StringBuilder sb = new StringBuilder();
                rc = Dism("/Image:\"" + mnt + "\" /Get-ProvisionedAppxPackages", sb);
                List<KeyValuePair<string, string>> apps = DismTool.ParseProvisionedApps(sb.ToString());
                C("provisioned apps listed", rc == 0 && apps.Count > 5, apps.Count.ToString(CultureInfo.InvariantCulture));
                HashSet<string> safe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (BloatAppItem b in DebloatEngine.BuildCatalog()) if (b.DefaultSafeBloat) safe.Add(b.PackageName);
                List<string> kept = new List<string>();
                foreach (KeyValuePair<string, string> a in apps)
                {
                    kept.Add(a.Key);
                    C("no promo app left: " + a.Key, !safe.Contains(a.Key));
                }
                I("apps kept: " + string.Join(", ", kept.ToArray()));
                C("Store, Calculator, Photos, Terminal and Notepad kept",
                    kept.Contains("Microsoft.WindowsStore") && kept.Contains("Microsoft.WindowsCalculator") && kept.Contains("Microsoft.Windows.Photos") &&
                    kept.Contains("Microsoft.WindowsTerminal") && kept.Contains("Microsoft.WindowsNotepad"));

                sb = new StringBuilder();
                rc = Dism("/Image:\"" + mnt + "\" /Get-Capabilities", sb);
                List<KeyValuePair<string, string>> caps = DismTool.ParseCapabilities(sb.ToString());
                C("capabilities listed", rc == 0 && caps.Count > 10);
                foreach (KeyValuePair<string, string> cp in caps)
                    foreach (string l in MicroWinEngine.LegacyCapabilities)
                        if (cp.Key.StartsWith(l + "~", StringComparison.OrdinalIgnoreCase))
                            C("legacy component gone: " + cp.Key, !cp.Value.Equals("Installed", StringComparison.OrdinalIgnoreCase), cp.Value);
                C("language components kept", caps.Exists(delegate(KeyValuePair<string, string> k) { return k.Key.StartsWith("Language.Basic", StringComparison.OrdinalIgnoreCase) && k.Value == "Installed"; }));

                sb = new StringBuilder();
                rc = Dism("/Image:\"" + mnt + "\" /Get-FeatureInfo /FeatureName:Recall", sb);
                string st = DismTool.ParseState(sb.ToString());
                I("Recall feature: " + (rc == 0 ? st : "not in this image"));
                C("Recall not enabled", rc != 0 || !st.StartsWith("Enable", StringComparison.OrdinalIgnoreCase), st);

                CheckHives(mnt, chk, MicroWinEngine.PlanRegistry(o), new OfflineHive[] { OfflineHive.Software, OfflineHive.System, OfflineHive.DefaultUser, OfflineHive.DefaultProfile });
            }
            finally
            {
                C("new install.wim unmounts", Dism("/Unmount-Image /MountDir:\"" + mnt + "\" /Discard", null) == 0);
                try { Directory.Delete(chk, true); } catch { }
            }
        }

        private static void InspectSetup(string bootWim, MicroWinOptions o)
        {
            string chk = @"C:\wfchk";
            if (Directory.Exists(chk)) Directory.Delete(chk, true);
            string mnt = Path.Combine(chk, "boot");
            Directory.CreateDirectory(mnt);
            int rc = Dism("/Mount-Image /ImageFile:\"" + bootWim + "\" /Index:2 /MountDir:\"" + mnt + "\" /ReadOnly", null);
            if (!C("Windows Setup (boot.wim #2) mounts", rc == 0, rc.ToString(CultureInfo.InvariantCulture))) return;
            try
            {
                C("Windows Setup files present", File.Exists(Path.Combine(mnt, @"sources\setup.exe")) || File.Exists(Path.Combine(mnt, @"setup.exe")));
                CheckHives(mnt, chk, MicroWinEngine.PlanRegistry(o), new OfflineHive[] { OfflineHive.SetupSystem });
            }
            finally
            {
                C("Windows Setup unmounts", Dism("/Unmount-Image /MountDir:\"" + mnt + "\" /Discard", null) == 0);
                try { Directory.Delete(chk, true); } catch { }
            }
        }

        private static void CheckHives(string mnt, string chk, List<OfflineRegEdit> edits, OfflineHive[] hives)
        {
            foreach (OfflineHive h in hives)
            {
                OfflineHive hh = h;
                List<OfflineRegEdit> mine = edits.FindAll(delegate(OfflineRegEdit e) { return e.Hive == hh; });
                if (mine.Count == 0) continue;
                string copy = Path.Combine(chk, "hive-" + h);
                File.Copy(OfflineRegistry.HiveFile(mnt, h), copy, true);
                File.SetAttributes(copy, FileAttributes.Normal);
                string key = "WF_CHK_" + h.ToString().ToUpperInvariant();
                if (!C("hive " + h + " of the new image loads", OfflineRegistry.Load(key, copy, Quiet))) continue;
                try
                {
                    using (RegistryKey root = Registry.LocalMachine.OpenSubKey(key, false))
                        foreach (OfflineRegEdit e in mine)
                            using (RegistryKey k = root.OpenSubKey(e.Path, false))
                            {
                                if (e.Delete && e.Name == null) C("removed: " + e, k == null);
                                else if (e.Delete) C("removed: " + e, k == null || k.GetValue(e.Name) == null);
                                else
                                {
                                    object v = k == null ? null : k.GetValue(e.Name);
                                    C("set: " + e, v is int && (int)v == (int)e.Value, v == null ? "<missing>" : v.ToString());
                                }
                            }
                }
                finally { C("hive " + h + " unloads", OfflineRegistry.Unload(key, Quiet)); }
            }
        }

        private static void CancelBuild(string iso, WimImageInfo pro, string stepPrefix, int secondsIntoStep)
        {
            MicroWinOptions o = Base(iso, pro, @"C:\wfout\cancel.iso");
            DateTime stepStart = DateTime.MaxValue;
            string reached = null;
            Stopwatch sw = Stopwatch.StartNew();
            string outp;
            bool stopped = false;
            MicroWinResult r = MicroWinEngine.Build(o, Quiet, delegate(double p, string t)
            {
                if (reached == null && t.StartsWith(stepPrefix, StringComparison.Ordinal)) { reached = t; stepStart = DateTime.Now; }
            }, delegate
            {
                if (!stopped && reached != null && (DateTime.Now - stepStart).TotalSeconds >= secondsIntoStep) { stopped = true; TestMain.O("    Stop pressed during '" + reached + "' after " + sw.Elapsed.TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture) + " min"); }
                return stopped;
            }, out outp);
            C("Stop during '" + stepPrefix + "' returns Cancelled", r == MicroWinResult.Cancelled, r + (reached == null ? " (step never reached)" : ""));
            I("stop + clean-up finished after " + sw.Elapsed.TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture) + " min");
            C("no ISO written", !File.Exists(o.OutputIso) && !File.Exists(o.OutputIso + ".partial"));
            NoLeftovers("after Stop during '" + stepPrefix + "'", iso);
        }
    }
}
