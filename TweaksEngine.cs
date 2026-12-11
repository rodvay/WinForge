using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WinForge
{
    internal enum TweakCategory
    {
        Essential = 0,
        Privacy = 1,
        UiExplorer = 2,
        Performance = 3,
        Advanced = 4
    }

    internal sealed class TweakDefinition
    {
        public string Id;
        public TweakCategory Category;
        public string NameEn, NameTr, NameZh;
        public string DescEn, DescTr, DescZh;
        public string TargetHint;
        public bool RequiresAdmin;
        public bool InRecommendedPreset;
        public bool InLaptopPreset;
        public bool NeedsExplorerRestart;
        public bool RebootRequired;
        public bool Caution;
        public bool DefaultWindowsState;
        public List<TweakOp> Ops = new List<TweakOp>();
        public Action AfterChange;

        public Func<bool> CheckApplied;
        public Func<bool> ApplyAction;
        public Func<bool> RevertAction;

        /// <summary>Optional: false when the tweak cannot do anything on this PC (e.g. Microsoft Store not installed).</summary>
        public Func<bool> Available;
        public string NaEn, NaTr, NaZh;

        // Live UI state
        public bool IsCurrentlyApplied;
        public bool DesiredState;
        public bool IsAvailable = true;

        /// <summary>A change the user asked for that will really be made (unavailable tweaks are never changed).</summary>
        public bool IsChangePending { get { return IsAvailable && DesiredState != IsCurrentlyApplied; } }

        public string GetName(string lang) { return Loc.T(lang, NameEn, NameTr, NameZh); }
        public string GetDesc(string lang) { return Loc.T(lang, DescEn, DescTr, DescZh); }
        public string GetUnavailableReason(string lang) { return Loc.T(lang, NaEn, NaTr, NaZh); }

        // ---- fluent configuration ----
        public TweakDefinition Preset(bool desktop, bool laptop) { InRecommendedPreset = desktop; InLaptopPreset = laptop; return this; }
        public TweakDefinition Explorer() { NeedsExplorerRestart = true; return this; }
        public TweakDefinition Reboot() { RebootRequired = true; return this; }
        public TweakDefinition Risky() { Caution = true; return this; }
        public TweakDefinition DefaultOn() { DefaultWindowsState = true; return this; }
        public TweakDefinition Hint(string h) { TargetHint = h; return this; }
        public TweakDefinition After(Action a) { AfterChange = a; return this; }
        public TweakDefinition OnlyIf(Func<bool> available, string en, string tr, string zh) { Available = available; NaEn = en; NaTr = tr; NaZh = zh; return this; }
    }

    internal sealed class TweakApplyResult
    {
        public int AppliedCount;
        public int RevertedCount;
        public int FailedCount;
        public int SkippedAdminCount;
        public int SkippedUnavailableCount;
        public bool RecommendExplorerRestart;
        public bool RebootRequired;
        public List<string> Failed = new List<string>();
    }

    /// <summary>Legacy helper kept for the other engines (fault-tolerant HKCU/HKLM access).</summary>
    internal static class RegHelper
    {
        public static int ReadDword(RegistryKey root, string subKey, string name, int fallback)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return fallback;
                    object v = k.GetValue(name);
                    if (v == null) return fallback;
                    return Convert.ToInt32(v, CultureInfo.InvariantCulture);
                }
            }
            catch { return fallback; }
        }

        public static string ReadString(RegistryKey root, string subKey, string name, string fallback)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return fallback;
                    object v = k.GetValue(name);
                    return v != null ? v.ToString() : fallback;
                }
            }
            catch { return fallback; }
        }

        public static bool KeyExists(RegistryKey root, string subKey)
        {
            try { using (RegistryKey k = root.OpenSubKey(subKey, false)) return k != null; }
            catch { return false; }
        }

        public static bool WriteDword(RegistryKey root, string subKey, string name, int value)
        {
            try
            {
                using (RegistryKey k = root.CreateSubKey(subKey))
                {
                    if (k == null) return false;
                    k.SetValue(name, value, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch { return false; }
        }

        public static bool WriteString(RegistryKey root, string subKey, string name, string value)
        {
            try
            {
                using (RegistryKey k = root.CreateSubKey(subKey))
                {
                    if (k == null) return false;
                    k.SetValue(name, value ?? "", RegistryValueKind.String);
                    return true;
                }
            }
            catch { return false; }
        }

        public static bool DeleteValueSafe(RegistryKey root, string subKey, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, true))
                {
                    if (k == null) return true;
                    if (k.GetValue(name) != null) k.DeleteValue(name, false);
                    return true;
                }
            }
            catch { return false; }
        }

        public static bool DeleteSubKeyTreeSafe(RegistryKey root, string subKey)
        {
            try
            {
                if (!KeyExists(root, subKey)) return true;
                root.DeleteSubKeyTree(subKey, false);
                return true;
            }
            catch { return false; }
        }
    }

    internal static class TweaksEngine
    {
        private const RegistryHive CU = RegistryHive.CurrentUser;
        private const RegistryHive LM = RegistryHive.LocalMachine;
        private const RegistryHive HU = RegistryHive.Users;

        private const string ExplorerAdv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string ContentDeliv = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string PolSystem = @"SOFTWARE\Policies\Microsoft\Windows\System";
        private const string EdgePol = @"SOFTWARE\Policies\Microsoft\Edge";
        private const string BravePol = @"SOFTWARE\Policies\BraveSoftware\Brave";
        private const string Tcpip6 = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters";
        internal const string LegacyMarkerKey = @"SOFTWARE\WinForge";

        /// <summary>Old profile ids mapped to their v3 replacements.</summary>
        public static readonly Dictionary<string, string[]> IdAliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "reduce_telemetry", new string[] { "disable_telemetry" } },
            { "verbose_boot_bsod", new string[] { "verbose_logon", "verbose_bsod" } }
        };

        // Safe idle services: Automatic -> Manual only (Manual services still start on demand). Never touches
        // networking, audio, Defender, Store, Bluetooth, printing, Windows Update or anything already Disabled.
        internal static readonly string[] SafeManualServices = new string[]
        {
            "MapsBroker", "StorSvc", "RetailDemo", "WMPNetworkSvc", "SysMain", "WalletService", "wisvc",
            "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc", "TrkWks", "WpcMonSvc", "TroubleshootingSvc", "PcaSvc"
        };

        internal static readonly string[] TelemetryTasks = new string[]
        {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\Autochk\Proxy",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload"
        };

        // ---------- op builders ----------
        internal static RegOp Dw(RegistryHive h, string path, string name, int value, object def)
        {
            RegOp o = new RegOp(); o.Hive = h; o.Path = path; o.Name = name; o.Kind = RegistryValueKind.DWord; o.Value = value; o.Default = def; return o;
        }
        internal static RegOp Qw(RegistryHive h, string path, string name, long value, object def)
        {
            RegOp o = new RegOp(); o.Hive = h; o.Path = path; o.Name = name; o.Kind = RegistryValueKind.QWord; o.Value = value; o.Default = def; return o;
        }
        internal static RegOp Sz(RegistryHive h, string path, string name, string value, object def)
        {
            RegOp o = new RegOp(); o.Hive = h; o.Path = path; o.Name = name; o.Kind = RegistryValueKind.String; o.Value = value; o.Default = def; return o;
        }
        internal static RegOp DelV(RegistryHive h, string path, string name)
        {
            RegOp o = new RegOp(); o.Hive = h; o.Path = path; o.Name = name; o.Kind = RegistryValueKind.DWord; o.Mode = RegOpMode.DeleteValue; return o;
        }
        private static RegOp Bits(RegistryHive h, string path, string name, int mask)
        {
            RegOp o = new RegOp(); o.Hive = h; o.Path = path; o.Name = name; o.Kind = RegistryValueKind.DWord; o.Mode = RegOpMode.BitsOn; o.Mask = mask; return o;
        }
        private static RegOp Page(string token)
        {
            RegOp o = new RegOp(); o.Hive = LM; o.Path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer"; o.Name = "SettingsPageVisibility";
            o.Kind = RegistryValueKind.String; o.Mode = RegOpMode.SettingsPageToken; o.Token = token; return o;
        }
        private static RegOp AbsentOk(RegOp o) { o.AbsentMatches = true; return o; }
        internal static SvcOp Svc(string name, int target, int defStart, bool stop)
        {
            SvcOp s = new SvcOp(); s.Service = name; s.Target = target; s.DefaultStart = defStart; s.StopOnApply = stop; return s;
        }
        internal static TaskOp Task(string path) { TaskOp t = new TaskOp(); t.TaskPath = path; t.TargetEnabled = false; return t; }
        private static SpiBoolOp SpiOff(uint get, uint set, string label, bool viaUi)
        {
            SpiBoolOp s = new SpiBoolOp(); s.GetAction = get; s.SetAction = set; s.Target = false; s.Label = label; s.ViaUiParam = viaUi; return s;
        }
        internal static CustomOp Custom(bool admin, string text, Func<bool> check, Func<string, bool> apply, Func<string, bool> revert)
        {
            CustomOp c = new CustomOp(); c.Admin = admin; c.Text = text; c.Check = check; c.DoApply = apply; c.DoRevert = revert; return c;
        }

        private static TweakDefinition Def(List<TweakDefinition> list, string id, TweakCategory cat,
            string nEn, string nTr, string nZh, string dEn, string dTr, string dZh, params TweakOp[] ops)
        {
            TweakDefinition t = new TweakDefinition();
            t.Id = id; t.Category = cat;
            t.NameEn = nEn; t.NameTr = nTr; t.NameZh = nZh;
            t.DescEn = dEn; t.DescTr = dTr; t.DescZh = dZh;
            t.Ops.AddRange(ops);
            list.Add(t);
            return t;
        }

        public static List<TweakDefinition> BuildCatalog()
        {
            List<TweakDefinition> L = new List<TweakDefinition>();
            string cdm = ContentDeliv;

            // ==================== ESSENTIAL (WinUtil "Essential Tweaks") ====================
            List<TweakOp> tele = new List<TweakOp>();
            tele.Add(Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, null));
            tele.Add(Dw(LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0, null));
            tele.Add(Dw(CU, @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0, null));
            tele.Add(Dw(CU, @"Software\Microsoft\Input\TIPC", "Enabled", 0, null));
            tele.Add(Dw(CU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, null));
            tele.Add(Dw(CU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, null));
            tele.Add(Dw(CU, @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, null));
            tele.Add(Dw(CU, @"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, null));
            tele.Add(Dw(CU, ExplorerAdv, "Start_TrackProgs", 0, null));
            tele.Add(Dw(CU, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, null));
            tele.Add(DelV(CU, @"Software\Microsoft\Siuf\Rules", "PeriodInNanoSeconds"));
            tele.Add(Sz(LM, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "POWERSHELL_TELEMETRY_OPTOUT", "1", null));
            // CurrentVersion\Policies\DataCollection\AllowTelemetry, Input\TIPC and AcceptedPrivacyPolicy are projections of the
            // Windows 11 settings store (CPSS); RegOp records and restores that store with them. DiagTrack is reverted (started)
            // before the policy values so it reads the restored state.
            SvcOp diagTrack = Svc("DiagTrack", 4, 2, true); diagTrack.StartOnRevert = true; tele.Add(diagTrack);
            tele.Add(Svc("WerSvc", 4, 3, true));
            foreach (string task in TelemetryTasks) tele.Add(Task(task));
            Def(L, "disable_telemetry", TweakCategory.Essential,
                "Disable Telemetry & Feedback", "Telemetri ve Geri Bildirimi Kapat", "关闭遥测与反馈",
                "Telemetry policy 0, DiagTrack & error reporting off, speech/ink/typing data, feedback prompts and 8 telemetry tasks disabled.",
                "Telemetri ilkesi 0; DiagTrack ve hata raporlama kapalı; konuşma/mürekkep/yazma verisi, geri bildirim istekleri ve 8 telemetri görevi kapatılır.",
                "遥测策略设为 0，关闭 DiagTrack 与错误报告、语音/墨迹/输入数据收集、反馈提示及 8 个遥测计划任务。",
                tele.ToArray()).Preset(true, true).Hint("DataCollection · DiagTrack · WerSvc · 8 tasks")
                .After(delegate { WinNative.BroadcastSettingsChange("Environment"); });

            Def(L, "disable_activity_history", TweakCategory.Essential,
                "Disable Activity History", "Etkinlik Geçmişini Kapat", "关闭活动历史记录",
                "Stops Windows from collecting and uploading your app and file activity history.",
                "Windows'un uygulama/dosya etkinlik geçmişini toplamasını ve yüklemesini durdurur.",
                "阻止 Windows 收集并上传应用与文件活动历史。",
                Dw(LM, PolSystem, "EnableActivityFeed", 0, null),
                Dw(LM, PolSystem, "PublishUserActivities", 0, null),
                Dw(LM, PolSystem, "UploadUserActivities", 0, null)).Preset(true, true);

            Def(L, "disable_consumer_bloat", TweakCategory.Essential,
                "Disable ConsumerFeatures (Auto-Installed Apps)", "ConsumerFeatures'ı Kapat (Otomatik Uygulamalar)", "关闭 ConsumerFeatures（自动安装推广应用）",
                "Prevents Windows from silently installing suggested/sponsored Store apps and games.",
                "Windows'un önerilen/sponsorlu Mağaza uygulamalarını ve oyunlarını sessizce kurmasını engeller.",
                "阻止 Windows 静默安装推荐/赞助的商店应用和游戏。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1, null),
                Dw(CU, cdm, "SilentInstalledAppsEnabled", 0, null),
                Dw(CU, cdm, "PreInstalledAppsEnabled", 0, null),
                Dw(CU, cdm, "OemPreInstalledAppsEnabled", 0, null)).Preset(true, true);

            Def(L, "disable_location", TweakCategory.Essential,
                "Disable Location Tracking", "Konum Takibini Kapat", "关闭位置跟踪",
                "Denies system-wide location access, turns off the location sensor, map auto-updates and the Geolocation service.",
                "Sistem genelinde konum erişimini reddeder; konum sensörünü, harita güncellemelerini ve Konum servisini kapatır.",
                "拒绝系统级位置访问，关闭位置传感器、地图自动更新与地理位置服务。",
                Sz(LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny", "Allow"),
                Dw(LM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Sensor\Overrides\{BFA794E4-F964-4FDB-90F6-51056BFE4B44}", "SensorPermissionState", 0, 1),
                Dw(LM, @"SYSTEM\Maps", "AutoUpdateEnabled", 0, 1),
                Svc("lfsvc", 4, 3, true)).Preset(true, true);

            Def(L, "disable_delivery_opt", TweakCategory.Essential,
                "Disable Delivery Optimization (P2P)", "Teslim İyileştirmeyi Kapat (P2P)", "关闭传递优化（P2P）",
                "Windows Update stops uploading updates to other PCs from your connection.",
                "Windows Update, bağlantınız üzerinden diğer PC'lere güncelleme yüklemeyi bırakır.",
                "Windows 更新不再占用你的网络向其他电脑上传更新。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, null)).Preset(true, true);

            Def(L, "disable_wpbt", TweakCategory.Essential,
                "Disable WPBT (Firmware-Injected Software)", "WPBT'yi Kapat (Firmware Yazılımı)", "禁用 WPBT（固件注入软件）",
                "Stops the BIOS/UEFI Platform Binary Table from silently installing OEM software into Windows.",
                "BIOS/UEFI Platform Binary Table'ın Windows'a sessizce OEM yazılımı kurmasını engeller.",
                "阻止 BIOS/UEFI 平台二进制表向 Windows 静默安装厂商软件。",
                Dw(LM, @"SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 1, null)).Preset(true, true).Reboot();

            Def(L, "prevent_device_metadata", TweakCategory.Essential,
                "Prevent Device Companion Apps", "Cihaz Yardımcı Uygulamalarını Engelle", "阻止设备配套应用",
                "Stops Windows from downloading device metadata and companion apps from the internet for new hardware.",
                "Yeni donanımlar için internetten cihaz meta verisi ve yardımcı uygulama indirilmesini engeller.",
                "阻止 Windows 为新硬件联网下载设备元数据与配套应用。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\Device Metadata", "PreventDeviceMetadataFromNetwork", 1, null)).Preset(true, true);

            List<TweakOp> svcs = new List<TweakOp>();
            foreach (string s in SafeManualServices)
            {
                SvcOp so = Svc(s, 3, 2, false); so.OnlyFrom = 2;
                if (s == "MapsBroker") so.DefaultDelayed = true;
                svcs.Add(so);
            }
            svcs.Add(Custom(true, "legacy v2 services backup", null, null, LegacyServicesRevert));
            Def(L, "services_manual", TweakCategory.Essential,
                "Set Idle Services to Manual", "Boşta Servisleri Manuel'e Al", "将闲置服务设为手动",
                "Switches 15 safe non-essential services from Automatic to Manual (they still start on demand). Exact originals saved.",
                "15 güvenli, gereksiz servisi Otomatik'ten Manuel'e alır (gerektiğinde yine başlarlar). Orijinal değerler yedeklenir.",
                "将 15 项安全的非必要服务从自动改为手动（需要时仍会启动），并保存原始值。",
                svcs.ToArray()).Preset(true, true).Hint("MapsBroker, SysMain, StorSvc, Xbox*, TrkWks ... (Auto -> Manual)");

            Def(L, "disable_hibernation", TweakCategory.Essential,
                "Disable Hibernation (Desktop)", "Hazırda Beklemeyi Kapat (Masaüstü)", "关闭休眠（台式机）",
                "Turns off hibernation and frees hiberfil.sys (several GB on C:). Excluded from the Laptop preset.",
                "Hazırda beklemeyi kapatır ve hiberfil.sys'i siler (C:'de birkaç GB). Dizüstü profilinde yoktur.",
                "关闭休眠并删除 hiberfil.sys（释放数 GB）。笔记本预设不包含此项。",
                Custom(true, "powercfg /hibernate off", Hibernation.IsOff, Hibernation.TurnOff, Hibernation.Restore),
                Dw(LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings", "ShowHibernateOption", 0, null))
                .Preset(true, false).Hint("powercfg /hibernate off");

            Def(L, "taskbar_end_task", TweakCategory.Essential,
                "Enable 'End Task' on Taskbar Right-Click", "Görev Çubuğunda 'Görevi Sonlandır'", "任务栏右键「结束任务」",
                "Adds 'End task' to taskbar app context menus (Windows 11).",
                "Görev çubuğundaki uygulama sağ tık menüsüne 'Görevi sonlandır' ekler (Windows 11).",
                "在任务栏应用右键菜单中加入「结束任务」（Windows 11）。",
                Dw(CU, ExplorerAdv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, null)).Preset(true, true);

            Def(L, "disable_folder_discovery", TweakCategory.Essential,
                "Disable Explorer Automatic Folder Discovery", "Gezgin Otomatik Klasör Türü Algılamayı Kapat", "关闭资源管理器自动文件夹类型识别",
                "Stops Explorer guessing folder types (slow 'Pictures/Music' views). Resets saved folder view settings once.",
                "Gezgin'in klasör türünü tahmin etmesini (yavaş Resim/Müzik görünümleri) durdurur. Kayıtlı klasör görünümleri bir kez sıfırlanır.",
                "阻止资源管理器自动判断文件夹类型（导致图片/音乐视图变慢）。会一次性重置已保存的文件夹视图。",
                Custom(false, "reset Shell\\Bags", null, FolderDiscoveryResetBags, FolderDiscoveryResetBags),
                Sz(CU, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell", "FolderType", "NotSpecified", null))
                .Explorer().Hint(@"Shell\Bags\AllFolders\Shell\FolderType = NotSpecified");

            Def(L, "disable_widgets", TweakCategory.Essential,
                "Disable Widgets & News Feed", "Araç Takımları ve Haber Akışını Kapat", "关闭小组件与资讯",
                "Disables the taskbar Widgets board and its background news feed via policy.",
                "Görev çubuğu Araç Takımları panelini ve arka plan haber akışını ilke ile kapatır.",
                "通过策略关闭任务栏小组件面板及后台资讯推送。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null)).Preset(true, true).Explorer();

            Def(L, "disable_store_search", TweakCategory.Essential,
                "Disable Microsoft Store Results in Start Search", "Başlat Aramasında Store Sonuçlarını Kapat", "关闭开始搜索中的商店推荐结果",
                "Blocks the Store search catalog (folder permission, per user). Fully restored from the saved permissions.",
                "Store arama kataloğunu engeller (kullanıcıya özel klasör izni). Kaydedilen izinlerle tamamen geri yüklenir.",
                "通过当前用户的文件夹权限阻止商店搜索目录；可按保存的原始权限完整还原。",
                Custom(false, @"%LOCALAPPDATA%\Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalState (deny write)",
                    StoreSearchBlock.IsApplied, StoreSearchBlock.Apply, StoreSearchBlock.Revert))
                .OnlyIf(StoreSearchBlock.IsAvailable, "Microsoft Store is not installed for this user, so there are no Store results to block.",
                    "Bu kullanıcı için Microsoft Store yüklü değil; engellenecek Store sonucu yok.", "当前用户未安装 Microsoft Store，没有需要屏蔽的商店结果。");

            // ==================== PRIVACY, TELEMETRY & AI ====================
            Def(L, "disable_ad_id", TweakCategory.Privacy,
                "Disable Advertising ID", "Reklam Kimliğini Kapat", "关闭广告 ID",
                "Apps can no longer use your Advertising ID for personalized ads.",
                "Uygulamalar reklam kimliğinizi kişiselleştirilmiş reklamlar için kullanamaz.",
                "应用无法再使用你的广告 ID 投放个性化广告。",
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, null)).Preset(true, true);

            Def(L, "disable_tailored_exp", TweakCategory.Privacy,
                "Disable Tailored Experiences", "Kişiselleştirilmiş Deneyimleri Kapat", "关闭量身定制的体验",
                "Microsoft stops using diagnostic data for personalized tips, ads and recommendations.",
                "Microsoft tanılama verilerini kişisel ipucu, reklam ve öneriler için kullanmayı bırakır.",
                "微软不再利用诊断数据推送个性化提示、广告与推荐。",
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, null)).Preset(true, true);

            Def(L, "disable_windows_ai", TweakCategory.Privacy,
                "Disable Copilot, Recall & Windows AI", "Copilot, Recall ve Windows AI'ı Kapat", "关闭 Copilot、Recall 与 Windows AI",
                "Official policies: Copilot off (user + machine), Recall snapshots & Click to Do off, Notepad AI off, Settings AI page hidden.",
                "Resmi ilkeler: Copilot kapalı (kullanıcı + makine), Recall anlık görüntüleri ve Click to Do kapalı, Not Defteri AI kapalı, Ayarlar AI sayfası gizli.",
                "官方策略：关闭 Copilot（用户+设备）、Recall 快照与 Click to Do、记事本 AI，并隐藏设置中的 AI 页面。",
                Dw(CU, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, null),
                Dw(CU, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, null),
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0, null),
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1, null),
                Dw(LM, @"SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures", 1, null),
                Page("aicomponents")).Explorer().Hint("WindowsCopilot · WindowsAI · WindowsNotepad policies");

            Def(L, "hide_copilot_btn", TweakCategory.Privacy,
                "Hide Copilot Button on Taskbar", "Görev Çubuğunda Copilot Düğmesini Gizle", "隐藏任务栏 Copilot 按钮",
                "Removes the Copilot button from the taskbar.",
                "Copilot düğmesini görev çubuğundan kaldırır.",
                "从任务栏移除 Copilot 按钮。",
                Dw(CU, ExplorerAdv, "ShowCopilotButton", 0, null)).Explorer();

            Def(L, "disable_cortana", TweakCategory.Privacy,
                "Disable Cortana", "Cortana'yı Kapat", "禁用 Cortana",
                "Turns off Cortana via the official Windows Search policy.",
                "Cortana'yı resmi Windows Search ilkesiyle kapatır.",
                "通过官方 Windows 搜索策略禁用 Cortana。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0, null)).Preset(true, true);

            Def(L, "disable_bing_search", TweakCategory.Privacy,
                "Disable Bing Web Search in Start", "Başlat'ta Bing Web Aramasını Kapat", "关闭开始菜单 Bing 网页搜索",
                "Start search becomes local-only: no web results or search box suggestions.",
                "Başlat araması yalnızca yerel olur: web sonuçları ve öneriler gösterilmez.",
                "开始菜单仅搜索本地内容，不再显示网页结果和搜索建议。",
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null),
                Dw(CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null)).Preset(true, true).Explorer();

            Def(L, "disable_notifications_tray", TweakCategory.Privacy,
                "Disable Notifications & Calendar Flyout", "Bildirimleri ve Takvim Panelini Kapat", "关闭通知与日历面板",
                "Disables toast notifications and the notification center / calendar flyout.",
                "Açılır bildirimleri ve bildirim merkezi / takvim panelini kapatır.",
                "关闭弹出通知以及通知中心/日历面板。",
                Dw(CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", 1, null),
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0, null)).Explorer();

            Def(L, "edge_debloat_policy", TweakCategory.Privacy,
                "Microsoft Edge Debloat (Policies)", "Microsoft Edge Sadeleştirme (İlkeler)", "精简 Microsoft Edge（策略）",
                "Disables Edge background mode, startup boost, sidebar, shopping, rewards, telemetry, promos and desktop shortcuts.",
                "Edge arka plan modu, hızlı başlatma, kenar çubuğu, alışveriş, ödüller, telemetri, tanıtımlar ve masaüstü kısayolunu kapatır.",
                "关闭 Edge 后台运行、启动加速、侧边栏、购物、奖励、遥测、推广及桌面快捷方式。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\EdgeUpdate", "CreateDesktopShortcutDefault", 0, null),
                Dw(LM, EdgePol, "BackgroundModeEnabled", 0, null),
                Dw(LM, EdgePol, "StartupBoostEnabled", 0, null),
                Dw(LM, EdgePol, "HubsSidebarEnabled", 0, null),
                Dw(LM, EdgePol, "EdgeShoppingAssistantEnabled", 0, null),
                Dw(LM, EdgePol, "HideFirstRunExperience", 1, null),
                Dw(LM, EdgePol, "PersonalizationReportingEnabled", 0, null),
                Dw(LM, EdgePol, "ShowRecommendationsEnabled", 0, null),
                Dw(LM, EdgePol, "UserFeedbackAllowed", 0, null),
                Dw(LM, EdgePol, "ConfigureDoNotTrack", 1, null),
                Dw(LM, EdgePol, "AlternateErrorPagesEnabled", 0, null),
                Dw(LM, EdgePol, "EdgeCollectionsEnabled", 0, null),
                Dw(LM, EdgePol, "MicrosoftEdgeInsiderPromotionEnabled", 0, null),
                Dw(LM, EdgePol, "ShowMicrosoftRewards", 0, null),
                Dw(LM, EdgePol, "WebWidgetAllowed", 0, null),
                Dw(LM, EdgePol, "DiagnosticData", 0, null),
                Dw(LM, EdgePol, "EdgeAssetDeliveryServiceEnabled", 0, null),
                Dw(LM, EdgePol, "WalletDonationEnabled", 0, null),
                Dw(LM, EdgePol, "DefaultBrowserSettingsCampaignEnabled", 0, null)).Preset(true, true).Hint(@"HKLM\SOFTWARE\Policies\Microsoft\Edge (19 policies)");

            Def(L, "brave_debloat_policy", TweakCategory.Privacy,
                "Brave Browser Debloat (Policies)", "Brave Tarayıcı Sadeleştirme (İlkeler)", "精简 Brave 浏览器（策略）",
                "Disables Brave Rewards, Wallet, VPN, Leo AI, News, Talk, Tor, stats ping and metrics.",
                "Brave Ödüller, Cüzdan, VPN, Leo AI, Haberler, Talk, Tor, istatistik ve ölçümleri kapatır.",
                "关闭 Brave 奖励、钱包、VPN、Leo AI、新闻、Talk、Tor、统计与指标上报。",
                Dw(LM, BravePol, "BraveRewardsDisabled", 1, null),
                Dw(LM, BravePol, "BraveWalletDisabled", 1, null),
                Dw(LM, BravePol, "BraveVPNDisabled", 1, null),
                Dw(LM, BravePol, "BraveAIChatEnabled", 0, null),
                Dw(LM, BravePol, "BraveStatsPingEnabled", 0, null),
                Dw(LM, BravePol, "BraveNewsDisabled", 1, null),
                Dw(LM, BravePol, "BraveTalkDisabled", 1, null),
                Dw(LM, BravePol, "TorDisabled", 1, null),
                Dw(LM, BravePol, "BraveP3AEnabled", 0, null),
                Dw(LM, BravePol, "UrlKeyedAnonymizedDataCollectionEnabled", 0, null),
                Dw(LM, BravePol, "SafeBrowsingExtendedReportingEnabled", 0, null),
                Dw(LM, BravePol, "MetricsReportingEnabled", 0, null)).Hint(@"HKLM\SOFTWARE\Policies\BraveSoftware\Brave (12 policies)");

            // ==================== CUSTOMIZE PREFERENCES (UI & EXPLORER) ====================
            Def(L, "dark_mode", TweakCategory.UiExplorer,
                "Dark Theme for Windows & Apps", "Windows ve Uygulamalar için Koyu Tema", "Windows 与应用深色主题",
                "Switches both the Windows shell and apps to dark mode.",
                "Windows arayüzünü ve uygulamaları koyu temaya geçirir.",
                "将 Windows 界面与应用切换为深色模式。",
                Dw(CU, Personalize, "AppsUseLightTheme", 0, 1),
                Dw(CU, Personalize, "SystemUsesLightTheme", 0, 1)).Preset(true, true)
                .After(delegate { WinNative.BroadcastSettingsChange("ImmersiveColorSet"); });

            Def(L, "show_file_ext", TweakCategory.UiExplorer,
                "Show File Extensions", "Dosya Uzantılarını Göster", "显示文件扩展名",
                "Always shows extensions such as .exe, .pdf, .zip in File Explorer.",
                "Dosya Gezgini'nde .exe, .pdf, .zip gibi uzantıları her zaman gösterir.",
                "在资源管理器中始终显示 .exe、.pdf、.zip 等扩展名。",
                Dw(CU, ExplorerAdv, "HideFileExt", 0, 1)).Preset(true, true).Explorer();

            Def(L, "show_hidden_files", TweakCategory.UiExplorer,
                "Show Hidden Files", "Gizli Dosyaları Göster", "显示隐藏文件",
                "Shows hidden files and folders such as AppData.",
                "AppData gibi gizli dosya ve klasörleri gösterir.",
                "显示 AppData 等隐藏文件和文件夹。",
                Dw(CU, ExplorerAdv, "Hidden", 1, 2)).Explorer();

            Def(L, "classic_context_menu", TweakCategory.UiExplorer,
                "Classic Right-Click Menu (Windows 11)", "Klasik Sağ Tık Menüsü (Windows 11)", "经典右键菜单（Windows 11）",
                "Opens the full classic context menu without 'Show more options'.",
                "'Daha fazla seçenek göster' olmadan tam klasik sağ tık menüsünü açar.",
                "无需点击「显示更多选项」即可打开完整经典右键菜单。",
                Custom(false, @"HKCU\Software\Classes\CLSID\{86ca1aa0-...}\InprocServer32",
                    ClassicMenu.IsApplied, ClassicMenu.Apply, ClassicMenu.Revert)).Preset(true, true).Explorer();

            Def(L, "explorer_this_pc", TweakCategory.UiExplorer,
                "Open File Explorer to 'This PC'", "Dosya Gezgini 'Bu Bilgisayar' ile Açılsın", "资源管理器默认打开「此电脑」",
                "File Explorer opens on drives instead of Home.",
                "Dosya Gezgini Giriş yerine sürücülerle açılır.",
                "资源管理器默认打开磁盘列表而不是「主页」。",
                Dw(CU, ExplorerAdv, "LaunchTo", 1, null)).Preset(true, true);

            Def(L, "disable_home_gallery", TweakCategory.UiExplorer,
                "Hide Explorer Home & Gallery", "Gezgin Giriş ve Galeri'yi Gizle", "隐藏资源管理器「主页」与「图库」",
                "Removes Home and Gallery from the File Explorer navigation pane (combine with 'This PC').",
                "Giriş ve Galeri'yi Dosya Gezgini gezinti bölmesinden kaldırır ('Bu Bilgisayar' ile birlikte kullanın).",
                "从资源管理器导航窗格中移除「主页」和「图库」（建议配合「此电脑」）。",
                Dw(CU, @"Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", "System.IsPinnedToNameSpaceTree", 0, null),
                Dw(CU, @"Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree", 0, null)).Explorer();

            Def(L, "taskbar_left", TweakCategory.UiExplorer,
                "Taskbar Icons Left-Aligned (Win11)", "Görev Çubuğu Simgeleri Solda (Win11)", "任务栏图标左对齐（Win11）",
                "Moves Start and taskbar icons from the center to the left.",
                "Başlat ve görev çubuğu simgelerini ortadan sola taşır.",
                "把开始按钮和任务栏图标从居中移到左侧。",
                Dw(CU, ExplorerAdv, "TaskbarAl", 0, null)).Explorer();

            Def(L, "hide_taskbar_search", TweakCategory.UiExplorer,
                "Hide Taskbar Search Box/Icon", "Görev Çubuğu Arama Kutusunu Gizle", "隐藏任务栏搜索框/图标",
                "Hides the search box from the taskbar (Win+S still works).",
                "Arama kutusunu görev çubuğundan gizler (Win+S çalışmaya devam eder).",
                "隐藏任务栏搜索框（Win+S 仍可用）。",
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0, null)).Explorer();

            Def(L, "hide_task_view", TweakCategory.UiExplorer,
                "Hide Task View Button", "Görev Görünümü Düğmesini Gizle", "隐藏任务视图按钮",
                "Hides the Task View button (Win+Tab still works).",
                "Görev Görünümü düğmesini gizler (Win+Tab çalışır).",
                "隐藏任务视图按钮（Win+Tab 仍可用）。",
                Dw(CU, ExplorerAdv, "ShowTaskViewButton", 0, null)).Explorer();

            Def(L, "clock_seconds", TweakCategory.UiExplorer,
                "Show Seconds in Taskbar Clock", "Saatte Saniyeyi Göster", "任务栏时钟显示秒",
                "Displays HH:MM:SS in the system tray clock.",
                "Sistem tepsisi saatinde SS:DD:sn gösterir.",
                "在系统托盘时钟中显示秒数。",
                Dw(CU, ExplorerAdv, "ShowSecondsInSystemClock", 1, null)).Explorer();

            Def(L, "battery_percentage", TweakCategory.UiExplorer,
                "Show Battery Percentage in Tray", "Tepside Pil Yüzdesini Göster", "托盘显示电池百分比",
                "Shows the battery percentage next to the tray battery icon (laptops, Windows 11).",
                "Tepsideki pil simgesinin yanında yüzdeyi gösterir (dizüstü, Windows 11).",
                "在托盘电池图标旁显示电量百分比（笔记本，Windows 11）。",
                Dw(CU, ExplorerAdv, "IsBatteryPercentageEnabled", 1, null)).Explorer();

            Def(L, "disable_start_recs", TweakCategory.UiExplorer,
                "Disable Start Recommendations, Tips & Lock-Screen Ads", "Başlat Önerileri, İpuçları ve Kilit Ekranı Reklamlarını Kapat", "关闭开始推荐、提示与锁屏广告",
                "Turns off Start recommendations, suggested content, Windows tips and lock-screen promotions.",
                "Başlat önerilerini, önerilen içerikleri, Windows ipuçlarını ve kilit ekranı tanıtımlarını kapatır.",
                "关闭开始菜单推荐、推荐内容、Windows 提示与锁屏推广。",
                Dw(CU, ExplorerAdv, "Start_IrisRecommendations", 0, null),
                Dw(CU, cdm, "SubscribedContent-338388Enabled", 0, null),
                Dw(CU, cdm, "SubscribedContent-338389Enabled", 0, null),
                Dw(CU, cdm, "SubscribedContent-353694Enabled", 0, null),
                Dw(CU, cdm, "SubscribedContent-353696Enabled", 0, null),
                Dw(CU, cdm, "SystemPaneSuggestionsEnabled", 0, null),
                Dw(CU, cdm, "SoftLandingEnabled", 0, null),
                Dw(CU, cdm, "RotatingLockScreenOverlayEnabled", 0, null)).Preset(true, true).Explorer();

            Def(L, "hide_settings_home", TweakCategory.UiExplorer,
                "Hide Settings 'Home' Page", "Ayarlar 'Giriş' Sayfasını Gizle", "隐藏设置「主页」",
                "Settings opens on System instead of the promo Home page. Merges with existing hidden pages.",
                "Ayarlar tanıtım Giriş sayfası yerine Sistem ile açılır. Mevcut gizli sayfalarla birleştirilir.",
                "设置直接打开「系统」而非推广主页；与已有隐藏页面合并。",
                Page("home"));

            Def(L, "disable_sticky_keys", TweakCategory.UiExplorer,
                "Disable Sticky Keys Shortcut (Shift x5)", "Yapışkan Tuş Kısayolunu Kapat (5x Shift)", "关闭粘滞键快捷键（5 次 Shift）",
                "Stops the Sticky Keys prompt when Shift is pressed five times (applies instantly).",
                "Shift'e beş kez basınca çıkan Yapışkan Tuşlar uyarısını kapatır (anında uygulanır).",
                "连续按 5 次 Shift 不再弹出粘滞键提示（立即生效）。",
                new SpiStickyHotkeyOp()).Preset(true, true);

            Def(L, "numlock_startup", TweakCategory.UiExplorer,
                "NumLock On at Startup", "Açılışta NumLock Açık", "开机启用 NumLock",
                "Turns NumLock on at the sign-in screen and after you sign in.",
                "Oturum açma ekranında ve oturum açtıktan sonra NumLock'u açar.",
                "在登录界面及登录后自动打开 NumLock。",
                Sz(CU, @"Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "0"),
                Sz(HU, @".DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "2147483648"));

            Def(L, "always_show_scrollbars", TweakCategory.UiExplorer,
                "Always Show Scrollbars", "Kaydırma Çubuklarını Her Zaman Göster", "始终显示滚动条",
                "Stops Windows 11 apps from auto-hiding scrollbars.",
                "Windows 11 uygulamalarının kaydırma çubuklarını gizlemesini engeller.",
                "禁止 Windows 11 应用自动隐藏滚动条。",
                Dw(CU, @"Control Panel\Accessibility", "DynamicScrollbars", 0, 1));

            Def(L, "disable_snap", TweakCategory.UiExplorer,
                "Disable Window Snapping", "Pencere Yaslamayı Kapat", "关闭窗口贴靠",
                "Turns off Aero Snap / Snap layouts when dragging windows to screen edges (applies instantly).",
                "Pencereleri ekran kenarına sürüklerken yaslama / düzenleri kapatır (anında uygulanır).",
                "拖动窗口到屏幕边缘时不再自动贴靠/布局（立即生效）。",
                SpiOff(0x0082, 0x0083, "WinArranging", true)); // SPI_SETWINARRANGING takes its value in uiParam

            Def(L, "disable_new_outlook", TweakCategory.UiExplorer,
                "Keep Classic Outlook (Block New Outlook)", "Klasik Outlook'u Koru (Yeni Outlook'u Engelle)", "保留经典 Outlook（阻止新版 Outlook）",
                "Turns off the 'Try the new Outlook' toggle and automatic migration to the new Outlook.",
                "'Yeni Outlook'u deneyin' anahtarını ve yeni Outlook'a otomatik geçişi kapatır.",
                "关闭「试用新版 Outlook」开关及自动迁移到新版 Outlook。",
                Dw(CU, @"Software\Microsoft\Office\16.0\Outlook\Preferences", "UseNewOutlook", 0, null),
                Dw(CU, @"Software\Microsoft\Office\16.0\Outlook\Options\General", "HideNewOutlookToggle", 1, null),
                Dw(CU, @"Software\Policies\Microsoft\Office\16.0\Outlook\Options\General", "DoNewOutlookAutoMigration", 0, null),
                Dw(CU, @"Software\Policies\Microsoft\Office\16.0\Outlook\Preferences", "NewOutlookMigrationUserSetting", 0, null));

            Def(L, "disable_logon_blur", TweakCategory.UiExplorer,
                "Disable Sign-in Screen Acrylic Blur", "Oturum Açma Ekranı Bulanıklığını Kapat", "关闭登录界面亚克力模糊",
                "Shows the sign-in background sharp, without the acrylic blur.",
                "Oturum açma arka planını bulanıklık olmadan net gösterir.",
                "登录界面背景不再模糊。",
                Dw(LM, PolSystem, "DisableAcrylicBackgroundOnLogon", 1, null));

            Def(L, "disable_lock_screen", TweakCategory.UiExplorer,
                "Disable Lock Screen", "Kilit Ekranını Kapat", "禁用锁屏界面",
                "Skips the lock screen and goes straight to sign-in (policy honored on Enterprise/Education; Pro varies by build).",
                "Kilit ekranını atlayıp doğrudan oturum açmaya geçer (ilke Enterprise/Education'da geçerli; Pro'da sürüme göre değişir).",
                "跳过锁屏直接进入登录（企业/教育版支持该策略，专业版视版本而定）。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen", 1, null));

            Def(L, "verbose_logon", TweakCategory.UiExplorer,
                "Verbose Sign-in / Shutdown Status", "Ayrıntılı Oturum Açma / Kapatma Durumu", "详细登录/关机状态信息",
                "Shows detailed status messages (e.g. which service is starting) during sign-in and shutdown.",
                "Oturum açma ve kapatma sırasında ayrıntılı durum mesajları (hangi servis başlıyor vb.) gösterir.",
                "在登录和关机时显示详细状态（例如正在启动哪个服务）。",
                Dw(LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus", 1, null));

            Def(L, "verbose_bsod", TweakCategory.UiExplorer,
                "Detailed Blue Screen (BSoD) Info", "Ayrıntılı Mavi Ekran (BSoD) Bilgisi", "蓝屏显示详细信息",
                "Shows technical parameters instead of the sad face on crash screens.",
                "Çökme ekranında üzgün yüz yerine teknik parametreleri gösterir.",
                "蓝屏时显示技术参数而不是哭脸。",
                Dw(LM, @"SYSTEM\CurrentControlSet\Control\CrashControl", "DisplayParameters", 1, null),
                Dw(LM, @"SYSTEM\CurrentControlSet\Control\CrashControl", "DisableEmoticon", 1, null)).Reboot();

            // ==================== PERFORMANCE & SYSTEM ====================
            Def(L, "visual_fx_perf", TweakCategory.Performance,
                "Visual Effects: Best Performance (Keep Smooth Fonts)", "Görsel Efektler: En İyi Performans (Yazı Yumuşatma Korunur)", "视觉效果：最佳性能（保留字体平滑）",
                "Turns off animations, fades, shadows, Peek and full-window drag live (SystemParametersInfo); ClearType stays on.",
                "Animasyon, solma, gölge, Göz At ve tam pencere sürüklemeyi canlı kapatır (SystemParametersInfo); ClearType açık kalır.",
                "即时关闭动画、淡入淡出、阴影、速览和拖动时显示窗口内容；保留 ClearType。",
                new SpiMinAnimateOp(),
                SpiOff(0x1002, 0x1003, "MenuAnimation", false),
                SpiOff(0x1004, 0x1005, "ComboBoxAnimation", false),
                SpiOff(0x1006, 0x1007, "ListBoxSmoothScrolling", false),
                SpiOff(0x1014, 0x1015, "SelectionFade", false),
                SpiOff(0x1016, 0x1017, "ToolTipAnimation", false),
                SpiOff(0x101A, 0x101B, "CursorShadow", false),
                SpiOff(0x1024, 0x1025, "DropShadow", false),
                SpiOff(0x1042, 0x1043, "ClientAreaAnimation", false),
                SpiOff(0x0026, 0x0025, "DragFullWindows", true),
                Dw(CU, ExplorerAdv, "TaskbarAnimations", 0, null),
                Dw(CU, ExplorerAdv, "ListviewAlphaSelect", 0, null),
                Dw(CU, ExplorerAdv, "ListviewShadow", 0, null),
                Dw(CU, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, null),
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3, null),
                Sz(CU, @"Control Panel\Desktop", "MenuShowDelay", "200", "400"))
                .Explorer().Hint("SystemParametersInfo (10 effects) + Explorer/DWM").After(delegate { WinNative.BroadcastSettingsChange("WindowMetrics"); });

            Def(L, "enable_game_mode", TweakCategory.Performance,
                "Game Mode", "Oyun Modu", "游戏模式",
                "Prioritizes games and suppresses background activity while playing (Windows default: on).",
                "Oyunlara öncelik verir ve oynarken arka plan etkinliğini azaltır (Windows varsayılanı: açık).",
                "游戏时优先分配资源并抑制后台活动（Windows 默认开启）。",
                AbsentOk(Dw(CU, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, 0)),
                AbsentOk(Dw(CU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 0))).Preset(true, true).DefaultOn();

            Def(L, "disable_mouse_accel", TweakCategory.Performance,
                "Disable Mouse Acceleration", "Fare İvmesini Kapat", "关闭鼠标加速",
                "Turns off 'Enhance pointer precision' instantly for 1:1 mouse movement.",
                "1:1 fare hareketi için 'İşaretçi hassasiyetini artır'ı anında kapatır.",
                "立即关闭「提高指针精确度」，获得 1:1 鼠标移动。",
                new SpiMouseAccelOp());

            Def(L, "enable_hags", TweakCategory.Performance,
                "Hardware-Accelerated GPU Scheduling", "Donanım Hızlandırmalı GPU Zamanlaması", "硬件加速 GPU 计划",
                "Lets a supported GPU manage its own scheduling (reboot required).",
                "Desteklenen GPU'nun kendi zamanlamasını yönetmesini sağlar (yeniden başlatma gerekir).",
                "让支持的显卡自行管理调度（需重启）。",
                Dw(LM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, null)).Reboot();

            Def(L, "high_perf_power", TweakCategory.Performance,
                "High Performance Power Plan", "Yüksek Performans Güç Planı", "高性能电源计划",
                "Activates High Performance (created if missing). Revert returns to your previous plan.",
                "Yüksek Performans planını etkinleştirir (yoksa oluşturur). Geri alma önceki planınıza döner.",
                "启用「高性能」电源计划（缺失时自动创建），还原时回到之前的计划。",
                Custom(true, "PowerSetActiveScheme 8c5e7fda-...", delegate { return PowerTweaks.IsActive(false); },
                    delegate(string id) { return PowerTweaks.Enable(id, false); }, PowerTweaks.Revert)).Hint("powrprof: High Performance");

            Def(L, "ultimate_perf_power", TweakCategory.Performance,
                "Ultimate Performance Power Plan (Desktop)", "Nihai Performans Güç Planı (Masaüstü)", "卓越性能电源计划（台式机）",
                "Unlocks and activates the hidden Ultimate Performance plan. Revert restores your previous plan and removes the copy.",
                "Gizli Nihai Performans planını açar ve etkinleştirir. Geri alma önceki planı geri yükler ve kopyayı siler.",
                "解锁并启用隐藏的「卓越性能」计划；还原时恢复之前的计划并删除副本。",
                Custom(true, "PowerDuplicateScheme e9a42b02-...", delegate { return PowerTweaks.IsActive(true); },
                    delegate(string id) { return PowerTweaks.Enable(id, true); }, PowerTweaks.Revert)).Hint("powrprof: Ultimate Performance");

            Def(L, "enable_long_paths", TweakCategory.Performance,
                "Enable Long File Paths (>260 chars)", "Uzun Dosya Yollarını Etkinleştir (>260)", "启用长路径（>260 字符）",
                "Removes the legacy 260-character path limit for apps that support it (Git, Node.js, Python).",
                "Destekleyen uygulamalar için eski 260 karakter yol sınırını kaldırır (Git, Node.js, Python).",
                "为支持的应用（Git、Node.js、Python）解除 260 字符路径限制。",
                Dw(LM, @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, 0)).Preset(true, true);

            Def(L, "disable_bg_apps", TweakCategory.Performance,
                "Disable Background Store Apps", "Arka Plan Mağaza Uygulamalarını Kapat", "禁止商店应用后台运行",
                "Stops Store (UWP) apps from running in the background.",
                "Mağaza (UWP) uygulamalarının arka planda çalışmasını durdurur.",
                "阻止商店（UWP）应用在后台运行。",
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, null));

            Def(L, "disable_storage_sense", TweakCategory.Performance,
                "Disable Storage Sense", "Depolama Algılayıcıyı Kapat", "关闭存储感知",
                "Stops Storage Sense from automatically deleting files (Downloads, Recycle Bin, temp).",
                "Depolama Algılayıcının dosyaları (İndirilenler, Geri Dönüşüm Kutusu, geçici) otomatik silmesini durdurur.",
                "阻止存储感知自动删除文件（下载、回收站、临时文件）。",
                Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 0, null));

            // ==================== ADVANCED — CAUTION ====================
            Def(L, "prefer_ipv4", TweakCategory.Advanced,
                "Prefer IPv4 over IPv6", "IPv4'ü IPv6'ya Tercih Et", "优先使用 IPv4",
                "Sets the official DisabledComponents 0x20 bit: IPv4 is preferred, IPv6 stays available (reboot).",
                "Resmi DisabledComponents 0x20 bitini ayarlar: IPv4 tercih edilir, IPv6 kullanılabilir kalır (yeniden başlatma).",
                "设置官方 DisabledComponents 0x20 位：优先 IPv4，IPv6 仍可用（需重启）。",
                Bits(LM, Tcpip6, "DisabledComponents", 0x20)).Reboot().Risky();

            Def(L, "disable_teredo", TweakCategory.Advanced,
                "Disable Teredo Tunneling", "Teredo Tünellemeyi Kapat", "禁用 Teredo 隧道",
                "Disables the Teredo IPv6 tunnel (may affect Xbox party chat / some P2P games).",
                "Teredo IPv6 tünelini kapatır (Xbox parti sohbeti / bazı P2P oyunları etkileyebilir).",
                "禁用 Teredo IPv6 隧道（可能影响 Xbox 派对聊天/部分 P2P 游戏）。",
                Bits(LM, Tcpip6, "DisabledComponents", 0x01),
                Sz(LM, @"SOFTWARE\Policies\Microsoft\Windows\TCPIP\v6Transition", "Teredo_State", "Disabled", null),
                Custom(true, "netsh interface teredo set state disabled", null,
                    delegate(string id) { RunTool("netsh.exe", "interface teredo set state disabled"); return true; },
                    delegate(string id) { RunTool("netsh.exe", "interface teredo set state default"); return true; })).Reboot().Risky();

            Def(L, "disable_ipv6", TweakCategory.Advanced,
                "Disable IPv6", "IPv6'yı Kapat", "禁用 IPv6",
                "Unbinds IPv6 from all adapters and sets DisabledComponents 0xFF (loopback kept). Reboot required.",
                "IPv6'yı tüm bağdaştırıcılardan kaldırır ve DisabledComponents 0xFF ayarlar (loopback korunur). Yeniden başlatma gerekir.",
                "从所有网卡解绑 IPv6 并设置 DisabledComponents 0xFF（保留环回），需重启。",
                Bits(LM, Tcpip6, "DisabledComponents", 0xFF),
                Custom(true, "Disable-NetAdapterBinding ms_tcpip6", null,
                    delegate(string id) { WinNative.RunPowerShellEncoded("Disable-NetAdapterBinding -Name '*' -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue", null, null); return true; },
                    delegate(string id) { WinNative.RunPowerShellEncoded("Enable-NetAdapterBinding -Name '*' -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue", null, null); return true; })).Reboot().Risky();

            Def(L, "disable_search_indexing", TweakCategory.Advanced,
                "Disable Windows Search Indexing", "Windows Arama Dizinlemeyi Kapat", "关闭 Windows 搜索索引",
                "Stops and disables the WSearch indexer (Start/Outlook search becomes slower).",
                "WSearch dizinleyicisini durdurur ve kapatır (Başlat/Outlook araması yavaşlar).",
                "停止并禁用 WSearch 索引服务（开始菜单/Outlook 搜索会变慢）。",
                MakeSearchSvc()).Risky();

            Def(L, "disable_reserved_storage", TweakCategory.Advanced,
                "Disable Reserved Storage", "Ayrılmış Depolamayı Kapat", "关闭保留的存储",
                "Frees the ~7 GB Windows keeps for updates (DISM). Updates may need free space later.",
                "Windows'un güncellemeler için ayırdığı ~7 GB'ı boşaltır (DISM). İleride güncellemeler için boş alan gerekebilir.",
                "释放 Windows 为更新保留的约 7 GB（DISM）；以后更新可能需要足够空闲空间。",
                Custom(true, "DISM /Set-ReservedStorageState /State:Disabled", ReservedStorage.IsDisabled,
                    delegate(string id) { return ReservedStorage.Set(false); },
                    delegate(string id) { return ReservedStorage.Set(true); })).Risky();

            Def(L, "disable_mpo", TweakCategory.Advanced,
                "Disable Multiplane Overlay (MPO)", "Çok Düzlemli Katmanı (MPO) Kapat", "禁用多平面叠加（MPO）",
                "Fixes flicker/stutter on some GPU + multi-monitor setups (OverlayTestMode 5). Reboot required.",
                "Bazı GPU + çoklu monitör sistemlerinde titreme/takılmayı giderir (OverlayTestMode 5). Yeniden başlatma gerekir.",
                "修复部分显卡/多显示器的闪烁卡顿（OverlayTestMode 5），需重启。",
                Dw(LM, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, null)).Reboot().Risky();

            Def(L, "utc_hardware_clock", TweakCategory.Advanced,
                "Hardware Clock in UTC (Dual-Boot)", "Donanım Saati UTC (Dual-Boot)", "硬件时钟使用 UTC（双系统）",
                "Fixes the clock offset when dual-booting with Linux/macOS.",
                "Linux/macOS ile çift önyüklemede saat kaymasını düzeltir.",
                "修复与 Linux/macOS 双系统切换时的时间偏差。",
                Qw(LM, @"SYSTEM\CurrentControlSet\Control\TimeZoneInformation", "RealTimeIsUniversal", 1, null)).Reboot().Risky();

            Def(L, "svchost_split", TweakCategory.Advanced,
                "Disable svchost.exe Splitting", "svchost.exe Bölmeyi Kapat", "关闭 svchost.exe 拆分",
                "Groups services into fewer svchost processes (threshold = installed RAM). Reboot required.",
                "Servisleri daha az svchost işleminde toplar (eşik = yüklü RAM). Yeniden başlatma gerekir.",
                "将服务合并到更少的 svchost 进程（阈值=物理内存），需重启。",
                Dw(LM, @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", SystemMemory.TotalKbClamped(), 3670016)).Reboot().Risky();

            Def(L, "disable_s3_override", TweakCategory.Advanced,
                "Force S3 Sleep (Disable Modern Standby)", "S3 Uykuyu Zorla (Modern Bekleme Kapalı)", "强制 S3 睡眠（禁用现代待机）",
                "Uses classic S3 sleep instead of Modern Standby. Only if your firmware supports S3 — otherwise sleep may be unavailable.",
                "Modern Bekleme yerine klasik S3 uyku kullanır. Yalnızca firmware S3 destekliyorsa — aksi halde uyku kullanılamayabilir.",
                "使用传统 S3 睡眠代替现代待机。仅限固件支持 S3 的设备，否则可能无法睡眠。",
                Dw(LM, @"SYSTEM\CurrentControlSet\Control\Power", "PlatformAoAcOverride", 0, null)).Reboot().Risky();

            Def(L, "disable_standby_network", TweakCategory.Advanced,
                "No Network in Modern Standby", "Modern Beklemede Ağ Kapalı", "现代待机时断开网络",
                "Disconnects network during Modern Standby (S0) to save battery and stop wake-ups.",
                "Pil tasarrufu ve uyanmaları önlemek için Modern Beklemede (S0) ağı keser.",
                "现代待机（S0）期间断开网络，省电并避免唤醒。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9", "ACSettingIndex", 0, null),
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9", "DCSettingIndex", 0, null)).Risky();

            Def(L, "rdp_unsigned_warning", TweakCategory.Advanced,
                "Disable RDP Unsigned File Warnings", "RDP İmzasız Dosya Uyarılarını Kapat", "关闭 RDP 未签名文件警告",
                "Removes the extra security prompt when opening unsigned .rdp files. Only for trusted .rdp files.",
                "İmzasız .rdp dosyaları açılırken çıkan ek güvenlik uyarısını kaldırır. Yalnızca güvenilir dosyalar için.",
                "打开未签名 .rdp 文件时不再弹出额外安全提示。仅用于可信文件。",
                Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services\Client", "RedirectionWarningDialogVersion", 1, null),
                Dw(CU, @"Software\Microsoft\Terminal Server Client", "RdpLaunchConsentAccepted", 1, null)).Risky();

            Def(L, "block_razer_autoinstall", TweakCategory.Advanced,
                "Block Razer Software Auto-Install", "Razer Yazılımı Otomatik Kurulumunu Engelle", "阻止雷蛇软件自动安装",
                "Blocks Razer Synapse auto-install AND turns off automatic driver/app downloads for all new devices.",
                "Razer Synapse otomatik kurulumunu engeller VE tüm yeni cihazlar için otomatik sürücü/uygulama indirmeyi kapatır.",
                "阻止雷蛇 Synapse 自动安装，并关闭所有新设备的自动驱动/应用下载。",
                Dw(LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 0, 1),
                Dw(LM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Device Installer", "DisableCoInstallers", 1, null),
                Custom(true, @"%WINDIR%\Installer\Razer (deny write)", delegate { return FolderBlock.IsBlocked(FolderBlock.RazerDir); },
                    delegate(string id) { return FolderBlock.Block(FolderBlock.RazerDir, null); },
                    delegate(string id) { return FolderBlock.Unblock(FolderBlock.RazerDir); })).Risky();

            Def(L, "block_logitech_autoinstall", TweakCategory.Advanced,
                "Block Logitech Download Assistant", "Logitech İndirme Yardımcısını Engelle", "阻止罗技下载助手",
                "Stops the Logitech Download Assistant from installing itself (folder write blocked).",
                "Logitech İndirme Yardımcısının kendini kurmasını engeller (klasöre yazma engellenir).",
                "阻止罗技下载助手自行安装（禁止写入其文件夹）。",
                Custom(true, @"%ProgramFiles%\LogiDownloadAssistant (deny write)", delegate { return FolderBlock.IsBlocked(FolderBlock.LogitechDir); },
                    delegate(string id) { return FolderBlock.Block(FolderBlock.LogitechDir, "logi_download_assistant"); },
                    delegate(string id) { return FolderBlock.Unblock(FolderBlock.LogitechDir); })).Risky();

            Def(L, "adobe_hosts_block", TweakCategory.Advanced,
                "Block Adobe Telemetry/Licensing Hosts", "Adobe Telemetri/Lisans Sunucularını Engelle", "屏蔽 Adobe 遥测/授权域名",
                "Adds the community Adobe block list to the hosts file (only *adobe* names, between WinForge markers; backup kept).",
                "Topluluk Adobe engel listesini hosts dosyasına ekler (yalnızca *adobe* adları, WinForge işaretleri arasında; yedek alınır).",
                "将社区 Adobe 屏蔽列表写入 hosts（仅含 adobe 的域名，位于 WinForge 标记之间，并保留备份）。",
                Custom(true, @"%WINDIR%\System32\drivers\etc\hosts", AdobeHosts.IsApplied,
                    delegate(string id) { return AdobeHosts.Apply(); },
                    delegate(string id) { return AdobeHosts.Revert(); })).Risky();

            foreach (TweakDefinition t in L) Finalize(t);
            return L;
        }

        /// <summary>A named, transactional set of ops (rollback on failure, exact revert) used outside the tweak list, e.g. Windows Update modes.</summary>
        internal static TweakDefinition MakeOpSet(string id, string nameEn, params TweakOp[] ops)
        {
            TweakDefinition t = new TweakDefinition();
            t.Id = id; t.NameEn = nameEn; t.NameTr = nameEn; t.NameZh = nameEn;
            t.DescEn = t.DescTr = t.DescZh = "";
            t.Ops.AddRange(ops);
            Finalize(t);
            return t;
        }

        private static SvcOp MakeSearchSvc()
        {
            SvcOp s = Svc("WSearch", 4, 2, true);
            s.DefaultDelayed = true;
            s.StartOnRevert = true;
            return s;
        }

        internal static void Finalize(TweakDefinition t)
        {
            bool admin = false;
            foreach (TweakOp op in t.Ops) if (op.NeedsAdmin) admin = true;
            t.RequiresAdmin = admin;
            if (string.IsNullOrEmpty(t.TargetHint) && t.Ops.Count > 0)
                t.TargetHint = t.Ops[0].Describe() + (t.Ops.Count > 1 ? "  (+" + (t.Ops.Count - 1) + ")" : "");

            TweakDefinition self = t;
            t.CheckApplied = delegate
            {
                foreach (TweakOp op in self.Ops) if (!op.IsApplied()) return false;
                return true;
            };
            t.ApplyAction = delegate
            {
                List<TweakOp> done = new List<TweakOp>();
                foreach (TweakOp op in self.Ops)
                {
                    bool ok;
                    try { ok = op.Apply(self.Id); } catch (Exception ex) { Log.Error("apply " + self.Id, ex); ok = false; }
                    if (!ok)
                    {
                        Log.Write("[TWEAK] " + self.Id + ": step failed -> " + op.Describe() + " (rolling back)");
                        // A registry step may have recorded its original before the write failed: restore it and drop the record.
                        if (op is RegOp) { try { op.Revert(self.Id); } catch { } }
                        for (int i = done.Count - 1; i >= 0; i--) { try { done[i].Revert(self.Id); } catch { } }
                        return false;
                    }
                    done.Add(op);
                }
                if (self.AfterChange != null) { try { self.AfterChange(); } catch { } }
                return true;
            };
            t.RevertAction = delegate
            {
                bool all = true;
                for (int i = self.Ops.Count - 1; i >= 0; i--)
                {
                    bool ok;
                    try { ok = self.Ops[i].Revert(self.Id); } catch (Exception ex) { Log.Error("revert " + self.Id, ex); ok = false; }
                    if (!ok) { all = false; Log.Write("[TWEAK] " + self.Id + ": revert step failed -> " + self.Ops[i].Describe()); }
                }
                if (self.AfterChange != null) { try { self.AfterChange(); } catch { } }
                return all;
            };
        }

        public static void RefreshLiveStates(List<TweakDefinition> list)
        {
            foreach (TweakDefinition t in list)
            {
                bool avail = true;
                try { avail = t.Available == null || t.Available(); } catch { avail = true; }
                bool cur = false;
                try { cur = t.CheckApplied != null && t.CheckApplied(); } catch { }
                t.IsAvailable = avail;
                t.IsCurrentlyApplied = cur;
                t.DesiredState = cur;
            }
        }

        /// <summary>Reverts first (so mutually exclusive tweaks such as power plans hand over cleanly), then applies.</summary>
        public static TweakApplyResult ApplyPendingChanges(List<TweakDefinition> list, bool isAdmin, Action<string> log)
        {
            TweakApplyResult res = new TweakApplyResult();
            for (int pass = 0; pass < 2; pass++)
            {
                bool applyPass = pass == 1;
                foreach (TweakDefinition t in list)
                {
                    if (t.DesiredState == t.IsCurrentlyApplied || t.DesiredState != applyPass) continue;
                    if (!t.IsAvailable)
                    {
                        res.SkippedUnavailableCount++;
                        if (log != null) log("[SKIP - not available on this PC] " + t.NameEn + " (" + t.NaEn + ")");
                        continue;
                    }
                    if (t.RequiresAdmin && !isAdmin)
                    {
                        res.SkippedAdminCount++;
                        if (log != null) log("[SKIP - Admin required] " + t.NameEn);
                        continue;
                    }
                    bool ok = false;
                    try { ok = applyPass ? t.ApplyAction() : t.RevertAction(); }
                    catch (Exception ex) { Log.Error("tweak " + t.Id, ex); }
                    if (ok)
                    {
                        if (applyPass) res.AppliedCount++; else res.RevertedCount++;
                        if (t.NeedsExplorerRestart) res.RecommendExplorerRestart = true;
                        if (t.RebootRequired) res.RebootRequired = true;
                        if (log != null) log((applyPass ? "[APPLIED] " : "[REVERTED] ") + t.NameEn);
                    }
                    else
                    {
                        res.FailedCount++;
                        res.Failed.Add(t.NameEn);
                        if (log != null) log((applyPass ? "[FAILED] " : "[FAILED REVERT] ") + t.NameEn + " (see log: " + Log.CurrentFile + ")");
                    }
                }
            }
            RefreshLiveStates(list);
            return res;
        }

        // ---------- shared helpers ----------
        internal static int RunTool(string exe, string args)
        {
            return WinNative.RunProcessStreaming(exe, args, delegate(string l) { Log.Write("  " + exe + ": " + l); }, null, 120000);
        }

        private static bool FolderDiscoveryResetBags(string id)
        {
            RegRoot.DeleteTree(CU, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\BagMRU");
            RegRoot.DeleteTree(CU, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags");
            return true;
        }

        /// <summary>Restores services changed by WinForge 2.x (services-original.ini) when no v3 originals exist.</summary>
        private static bool LegacyServicesRevert(string id)
        {
            try
            {
                string f = Path.Combine(AppInfo.BackupDir, "services-original.ini");
                if (!File.Exists(f)) return true;
                foreach (string raw in File.ReadAllLines(f, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(raw) || raw.StartsWith("#", StringComparison.Ordinal)) continue;
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string svc = raw.Substring(0, eq).Trim();
                    int orig;
                    if (!int.TryParse(raw.Substring(eq + 1).Trim(), out orig) || orig < 2 || orig > 4) continue;
                    bool d; int cur = ServiceCtl.GetStart(svc, out d);
                    if (cur == 3 && orig == 2) ServiceCtl.SetStart(svc, 2, svc == "MapsBroker");
                }
                File.Move(f, f + ".restored-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
                RegHelper.DeleteValueSafe(Registry.LocalMachine, LegacyMarkerKey, "ServicesManualApplied");
            }
            catch (Exception ex) { Log.Error("legacy services revert", ex); }
            return true;
        }
    }

    // ==================== POWER PLAN TWEAKS ====================
    internal static class PowerTweaks
    {
        private static Guid ReadGuid(string tweakId, string name, string legacyName)
        {
            string s = Originals.Get(tweakId, RegistryHive.LocalMachine, name);
            if (string.IsNullOrEmpty(s) && legacyName != null)
                s = RegHelper.ReadString(Registry.LocalMachine, TweaksEngine.LegacyMarkerKey, legacyName, "");
            Guid g;
            try { g = string.IsNullOrEmpty(s) ? Guid.Empty : new Guid(s); } catch { g = Guid.Empty; }
            return g;
        }

        private static bool IsUltimateName(string n)
        {
            return n.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Nihai", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("卓越", StringComparison.Ordinal) >= 0;
        }

        public static bool IsActive(bool ultimate)
        {
            Guid a = PowerApi.GetActive();
            if (a == Guid.Empty) return false;
            if (!ultimate)
            {
                if (a == PowerApi.HighPerformance) return true;
                Guid c = ReadGuid("high_perf_power", "power:created", "HighPerfGuid");
                return c != Guid.Empty && a == c;
            }
            if (a == PowerApi.UltimateTemplate) return true;
            Guid u = ReadGuid("ultimate_perf_power", "power:created", "UltimatePerfGuid");
            if (u != Guid.Empty && a == u) return true;
            return IsUltimateName(PowerApi.FriendlyName(a));
        }

        public static bool Enable(string id, bool ultimate)
        {
            Guid prev = PowerApi.GetActive();
            if (prev != Guid.Empty) Originals.SaveOnce(id, RegistryHive.LocalMachine, "power:prev", prev.ToString());
            Guid template = ultimate ? PowerApi.UltimateTemplate : PowerApi.HighPerformance;
            List<Guid> schemes = PowerApi.ListSchemes();
            Guid target = Guid.Empty;
            if (schemes.Contains(template)) target = template;
            if (target == Guid.Empty)
            {
                Guid created = ReadGuid(id, "power:created", ultimate ? "UltimatePerfGuid" : "HighPerfGuid");
                if (created != Guid.Empty && schemes.Contains(created)) target = created;
            }
            if (target == Guid.Empty && ultimate)
            {
                foreach (Guid g in schemes) if (IsUltimateName(PowerApi.FriendlyName(g))) { target = g; break; }
            }
            if (target == Guid.Empty)
            {
                Guid dup = PowerApi.Duplicate(template);
                if (dup != Guid.Empty)
                {
                    Originals.SaveOnce(id, RegistryHive.LocalMachine, "power:created", dup.ToString());
                    target = dup;
                }
            }
            if (target == Guid.Empty)
            {
                Log.Write("[POWER] could not find or create the " + (ultimate ? "Ultimate" : "High") + " Performance scheme (Modern Standby devices may block it).");
                return false;
            }
            bool ok = PowerApi.SetActive(target);
            Log.Write("[POWER] activate " + target + " -> " + ok);
            return ok;
        }

        public static bool Revert(string id)
        {
            Guid prev = ReadGuid(id, "power:prev", null);
            Guid created = ReadGuid(id, "power:created", null);
            List<Guid> schemes = PowerApi.ListSchemes();
            Guid target = (prev != Guid.Empty && prev != created && schemes.Contains(prev)) ? prev : PowerApi.Balanced;
            bool ok = PowerApi.SetActive(target);
            if (ok && created != Guid.Empty && schemes.Contains(created) && PowerApi.GetActive() != created)
                PowerApi.Delete(created);
            if (ok)
            {
                Originals.Remove(id, RegistryHive.LocalMachine, "power:prev");
                Originals.Remove(id, RegistryHive.LocalMachine, "power:created");
            }
            return ok;
        }
    }

    // ==================== CLASSIC CONTEXT MENU (WIN11) ====================
    internal static class ClassicMenu
    {
        private const string Legacy = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
        private const string Workaround = @"Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}";
        private const string Marker = "WinForgeClassicContextMenu";

        public static bool IsApplied() { return RegRoot.KeyExists(RegistryHive.CurrentUser, Legacy + @"\InprocServer32"); }

        public static bool Apply(string id)
        {
            bool ok = RegRoot.Write(RegistryHive.CurrentUser, Legacy + @"\InprocServer32", "", RegistryValueKind.String, "");
            if (!RegRoot.KeyExists(RegistryHive.CurrentUser, Workaround))
            {
                RegRoot.Write(RegistryHive.CurrentUser, Workaround, Marker, RegistryValueKind.DWord, 1);
                RegRoot.Write(RegistryHive.CurrentUser, Workaround + @"\InprocServer32", "", RegistryValueKind.String, "");
            }
            return ok;
        }

        public static bool Revert(string id)
        {
            bool ok = RegRoot.DeleteTree(RegistryHive.CurrentUser, Legacy);
            RegistryValueKind k; object v;
            if (RegRoot.TryRead(RegistryHive.CurrentUser, Workaround, Marker, out k, out v) && Convert.ToInt32(v, CultureInfo.InvariantCulture) == 1)
                RegRoot.DeleteTree(RegistryHive.CurrentUser, Workaround);
            return ok;
        }
    }

    // ==================== STORE SEARCH BLOCK (PER-USER ACL, EXACT RESTORE) ====================
    internal static class StoreSearchBlock
    {
        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalState"); }
        }

        public static bool IsAvailable() { return Directory.Exists(Dir); }

        public static bool IsApplied()
        {
            return Directory.Exists(Dir) && AclHelper.HasEveryoneDeny(Dir, FileSystemRights.CreateFiles);
        }

        public static bool Apply(string id)
        {
            string d = Dir;
            if (!Directory.Exists(d)) { Log.Write("[STORE SEARCH] Microsoft Store is not installed for this user."); return false; }
            try
            {
                Originals.SaveOnce(id, RegistryHive.CurrentUser, "acl:.", new DirectoryInfo(d).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access));
                if (!AclHelper.SetEveryoneDeny(d, FileSystemRights.CreateFiles, true)) return false;
                foreach (string f in Directory.GetFiles(d, "store*.db"))
                {
                    string n = Path.GetFileName(f);
                    Originals.SaveOnce(id, RegistryHive.CurrentUser, "acl:" + n, new FileInfo(f).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access));
                    AclHelper.SetEveryoneDeny(f, FileSystemRights.FullControl, true);
                }
                return true;
            }
            catch (Exception ex) { Log.Error("store search block", ex); return false; }
        }

        public static bool Revert(string id)
        {
            string d = Dir;
            bool ok = true;
            try
            {
                if (Directory.Exists(d))
                {
                    foreach (string f in Directory.GetFiles(d, "store*.db")) Restore(id, f, "acl:" + Path.GetFileName(f), false);
                    ok = Restore(id, d, "acl:.", true);
                }
            }
            catch (Exception ex) { Log.Error("store search unblock", ex); ok = false; }
            return ok;
        }

        private static bool Restore(string id, string path, string key, bool isDir)
        {
            string sddl = Originals.Get(id, RegistryHive.CurrentUser, key);
            try
            {
                if (!string.IsNullOrEmpty(sddl) && sddl != RegRoot.Absent)
                {
                    if (isDir) { DirectorySecurity ds = new DirectorySecurity(); ds.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access); new DirectoryInfo(path).SetAccessControl(ds); }
                    else { FileSecurity fs = new FileSecurity(); fs.SetSecurityDescriptorSddlForm(sddl, AccessControlSections.Access); new FileInfo(path).SetAccessControl(fs); }
                }
                else
                {
                    AclHelper.SetEveryoneDeny(path, isDir ? FileSystemRights.CreateFiles : FileSystemRights.FullControl, false);
                }
                Originals.Remove(id, RegistryHive.CurrentUser, key);
                return true;
            }
            catch (Exception ex) { Log.Write("[STORE SEARCH] restore " + path + ": " + ex.Message); return false; }
        }
    }

    // ==================== VENDOR AUTO-INSTALL FOLDER BLOCKS ====================
    internal static class FolderBlock
    {
        public static string RazerDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Installer\Razer"); } }

        public static string LogitechDir
        {
            get
            {
                string pf = Environment.GetEnvironmentVariable("ProgramW6432");
                if (string.IsNullOrEmpty(pf)) pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                return Path.Combine(pf, "LogiDownloadAssistant");
            }
        }

        public static bool IsBlocked(string dir)
        {
            return Directory.Exists(dir) && AclHelper.HasEveryoneDeny(dir, FileSystemRights.CreateFiles);
        }

        public static bool Block(string dir, string processToStop)
        {
            try
            {
                if (!string.IsNullOrEmpty(processToStop))
                    foreach (Process p in Process.GetProcessesByName(processToStop)) { try { p.Kill(); p.WaitForExit(3000); } catch { } finally { p.Dispose(); } }
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir)) { try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } catch { } }
                    foreach (string s in Directory.GetDirectories(dir)) { try { Directory.Delete(s, true); } catch { } }
                }
                else Directory.CreateDirectory(dir);
                return AclHelper.SetEveryoneDeny(dir, FileSystemRights.Write, true);
            }
            catch (Exception ex) { Log.Error("folder block " + dir, ex); return false; }
        }

        public static bool Unblock(string dir)
        {
            if (!Directory.Exists(dir)) return true;
            return AclHelper.SetEveryoneDeny(dir, FileSystemRights.Write, false);
        }
    }

    // ==================== ADOBE HOSTS BLOCK (MARKED, VALIDATED, REVERSIBLE) ====================
    internal static class AdobeHosts
    {
        public const string ListUrl = "https://raw.githubusercontent.com/Ruddernation-Designs/Adobe-URL-Block-List/refs/heads/master/hosts";
        public const string Begin = "# >>> WinForge Adobe block (begin) — remove with WinForge or delete this section";
        public const string End = "# <<< WinForge Adobe block (end)";
        private static readonly Regex Line = new Regex(@"^\s*(0\.0\.0\.0|127\.0\.0\.1)\s+([A-Za-z0-9][A-Za-z0-9.\-]*[A-Za-z0-9])\s*(#.*)?$", RegexOptions.Compiled);
        private static readonly Regex Ipv4 = new Regex(@"^\d{1,3}(\.\d{1,3}){3}$", RegexOptions.Compiled);

        public static string HostsPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts"); }
        }

        public static bool IsApplied()
        {
            try { return File.Exists(HostsPath) && File.ReadAllText(HostsPath, Encoding.Default).IndexOf(Begin, StringComparison.Ordinal) >= 0; }
            catch { return false; }
        }

        /// <summary>Keeps only blocking entries (0.0.0.0/127.0.0.1) whose host name contains "adobe"; generic CDN/CRL/OCSP hosts are skipped.</summary>
        public static List<string> FilterList(string raw)
        {
            List<string> hosts = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in (raw ?? "").Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Match m = Line.Match(l);
                if (!m.Success) continue;
                string h = m.Groups[2].Value;
                if (Ipv4.IsMatch(h) || h.IndexOf('.') < 0 || h.IndexOf("adobe", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (seen.Add(h)) hosts.Add(h);
            }
            return hosts;
        }

        public static string Download()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            using (WebClient wc = new WebClient())
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "WinForge/" + AppInfo.Version;
                wc.Encoding = Encoding.UTF8;
                return wc.DownloadString(ListUrl);
            }
        }

        public static bool Apply()
        {
            try
            {
                if (IsApplied()) return true;
                List<string> hosts = FilterList(Download());
                if (hosts.Count < 10) { Log.Write("[HOSTS] downloaded list looked invalid (" + hosts.Count + " entries) — nothing written."); return false; }
                string path = HostsPath;
                string text = File.Exists(path) ? File.ReadAllText(path, Encoding.Default) : "";
                File.Copy(path, Path.Combine(AppInfo.BackupDir, "hosts-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".bak"), true);
                StringBuilder sb = new StringBuilder(text);
                if (sb.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal)) sb.Append("\r\n");
                sb.Append(Begin).Append("\r\n");
                foreach (string h in hosts) sb.Append("0.0.0.0 ").Append(h).Append("\r\n");
                sb.Append(End).Append("\r\n");
                WriteHosts(path, sb.ToString());
                TweaksEngine.RunTool("ipconfig.exe", "/flushdns");
                Log.Write("[HOSTS] added " + hosts.Count + " Adobe entries.");
                return true;
            }
            catch (Exception ex) { Log.Error("adobe hosts apply", ex); return false; }
        }

        public static string RemoveBlock(string text)
        {
            int b = text.IndexOf(Begin, StringComparison.Ordinal);
            if (b < 0) return text;
            int e = text.IndexOf(End, b, StringComparison.Ordinal);
            int stop = e < 0 ? text.Length : e + End.Length;
            while (stop < text.Length && (text[stop] == '\r' || text[stop] == '\n')) stop++;
            return text.Substring(0, b) + text.Substring(stop);
        }

        public static bool Revert()
        {
            try
            {
                string path = HostsPath;
                if (!File.Exists(path)) return true;
                string text = File.ReadAllText(path, Encoding.Default);
                string next = RemoveBlock(text);
                if (next != text) { WriteHosts(path, next); TweaksEngine.RunTool("ipconfig.exe", "/flushdns"); }
                return true;
            }
            catch (Exception ex) { Log.Error("adobe hosts revert", ex); return false; }
        }

        private static void WriteHosts(string path, string content)
        {
            FileAttributes attr = File.Exists(path) ? File.GetAttributes(path) : FileAttributes.Normal;
            if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
            File.WriteAllText(path, content, Encoding.Default);
            if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attr);
        }
    }

    // ==================== RESERVED STORAGE (DISM) ====================
    /// <summary>
    /// Hibernation on/off with the exact original: WinForge only turns it back on if it was on before, and PCs or
    /// virtual machines whose firmware cannot hibernate (SYSTEM_POWER_CAPABILITIES.SystemS4 = 0) count as "off".
    /// </summary>
    internal static class Hibernation
    {
        [DllImport("powrprof.dll")] private static extern bool GetPwrCapabilities(byte[] capabilities);
        private const string Store = "custom:hibernate";
        private const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";

        public static bool FirmwareSupports()
        {
            try
            {
                byte[] caps = new byte[256];
                if (GetPwrCapabilities(caps)) return caps[6] != 0; // SystemS4
            }
            catch { }
            return true;
        }

        private static bool RegistryOff()
        {
            int v = RegHelper.ReadDword(Registry.LocalMachine, PowerKey, "HibernateEnabled", -1);
            if (v < 0) v = RegHelper.ReadDword(Registry.LocalMachine, PowerKey, "HibernateEnabledDefault", 1);
            return v == 0;
        }

        public static bool IsOff() { return RegistryOff() || !FirmwareSupports(); }

        public static bool TurnOff(string id)
        {
            bool wasOn = !IsOff();
            Originals.SaveOnce(id, RegistryHive.LocalMachine, Store, wasOn ? "T:1" : "T:0");
            if (!wasOn) return true; // already off, or this PC cannot hibernate: nothing to change
            if (TweaksEngine.RunTool("powercfg.exe", "/hibernate off") == 0) return true;
            Originals.Remove(id, RegistryHive.LocalMachine, Store);
            return false;
        }

        public static bool Restore(string id)
        {
            string p = Originals.Get(id, RegistryHive.LocalMachine, Store);
            bool ok;
            if (p == "T:0" || !IsOff()) ok = true; // it was already off before WinForge, or it is on again
            else
            {
                ok = TweaksEngine.RunTool("powercfg.exe", "/hibernate on") == 0;
                if (!ok && p == null && !FirmwareSupports())
                {
                    Log.Write("[TWEAK] Hibernation is not supported by this PC's firmware: nothing to turn back on.");
                    ok = true;
                }
            }
            if (ok) Originals.Remove(id, RegistryHive.LocalMachine, Store);
            return ok;
        }
    }

    internal static class ReservedStorage
    {
        private static int _cached = -1; // 1 disabled, 0 enabled
        private static DateTime _cachedAt = DateTime.MinValue;

        public static bool IsDisabled()
        {
            if (_cached >= 0 && (DateTime.Now - _cachedAt).TotalSeconds < 20) return _cached == 1;
            StringBuilder sb = new StringBuilder();
            int rc = WinNative.RunProcessStreaming("dism.exe", "/English /Online /Get-ReservedStorageState", delegate(string l) { sb.AppendLine(l); }, null, 60000);
            string o = sb.ToString();
            bool disabled = rc == 0 && o.IndexOf("Reserved storage is disabled", StringComparison.OrdinalIgnoreCase) >= 0;
            if (rc == 0) { _cached = disabled ? 1 : 0; _cachedAt = DateTime.Now; }
            return disabled;
        }

        /// <summary>Forget the cached DISM answer (another process may have changed the state).</summary>
        public static void Invalidate() { _cached = -1; }

        public static bool Set(bool enabled)
        {
            _cached = -1;
            int rc = TweaksEngine.RunTool("dism.exe", "/English /Online /Set-ReservedStorageState /State:" + (enabled ? "Enabled" : "Disabled"));
            return rc == 0;
        }
    }

    internal static class SystemMemory
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
            public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx m);

        public static int TotalKbClamped()
        {
            try
            {
                MemoryStatusEx m = new MemoryStatusEx(); m.dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx));
                if (!GlobalMemoryStatusEx(ref m)) return 3670016;
                ulong kb = m.ullTotalPhys / 1024UL;
                return kb > int.MaxValue ? int.MaxValue : (int)kb;
            }
            catch { return 3670016; }
        }
    }

    // ==================== ZERO-DEPENDENCY JSON CONFIG EXPORT / IMPORT ====================
    internal static class WinForgeConfigIo
    {
        public static string SerializeProfile(List<WingetAppItem> apps, List<TweakDefinition> tweaks)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"winforge_version\": \"" + AppInfo.Version + "\",");
            sb.AppendLine("  \"exported_at\": \"" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\",");
            sb.Append("  \"apps\": [");
            bool first = true;
            if (apps != null)
                foreach (WingetAppItem a in apps)
                {
                    if (!a.Selected) continue;
                    if (!first) sb.Append(", ");
                    sb.Append("\"" + EscapeJson(a.Id) + "\"");
                    first = false;
                }
            sb.AppendLine("],");
            sb.Append("  \"tweaks\": [");
            first = true;
            if (tweaks != null)
                foreach (TweakDefinition t in tweaks)
                {
                    if (!t.DesiredState) continue;
                    if (!first) sb.Append(", ");
                    sb.Append("\"" + EscapeJson(t.Id) + "\"");
                    first = false;
                }
            sb.AppendLine("]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static void ExportProfileToFile(string path, List<WingetAppItem> apps, List<TweakDefinition> tweaks)
        {
            File.WriteAllText(path, SerializeProfile(apps, tweaks), new UTF8Encoding(false));
        }

        public static bool ImportProfileFromFile(string path, List<WingetAppItem> apps, List<TweakDefinition> tweaks, bool isAdmin, out int appsMatched, out int tweaksMatched)
        {
            appsMatched = 0; tweaksMatched = 0;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            return ApplySerializedProfile(File.ReadAllText(path, Encoding.UTF8), apps, tweaks, isAdmin, out appsMatched, out tweaksMatched);
        }

        /// <summary>
        /// Selects the apps listed in the profile and queues the listed tweaks ON. Tweaks that are not listed are left
        /// untouched (a profile never silently reverts your other settings). Old v2 ids are mapped to their v3 names.
        /// </summary>
        public static bool ApplySerializedProfile(string json, List<WingetAppItem> apps, List<TweakDefinition> tweaks, bool isAdmin, out int appsMatched, out int tweaksMatched)
        {
            appsMatched = 0; tweaksMatched = 0;
            if (string.IsNullOrEmpty(json)) return false;
            HashSet<string> appIds = ParseJsonStringArray(json, "apps");
            HashSet<string> rawTweaks = ParseJsonStringArray(json, "tweaks");
            HashSet<string> tweakIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in rawTweaks)
            {
                string[] mapped;
                if (TweaksEngine.IdAliases.TryGetValue(id, out mapped)) foreach (string m in mapped) tweakIds.Add(m);
                else tweakIds.Add(id);
            }
            if (appIds.Count == 0 && tweakIds.Count == 0) return false;

            if (apps != null && appIds.Count > 0)
                foreach (WingetAppItem a in apps)
                {
                    a.Selected = appIds.Contains(a.Id);
                    if (a.Selected) appsMatched++;
                }
            if (tweaks != null)
                foreach (TweakDefinition t in tweaks)
                {
                    if (!tweakIds.Contains(t.Id)) continue;
                    if (t.RequiresAdmin && !isAdmin) continue;
                    t.DesiredState = true;
                    tweaksMatched++;
                }
            return appsMatched > 0 || tweaksMatched > 0 || appIds.Count > 0 || tweakIds.Count > 0;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        internal static HashSet<string> ParseJsonStringArray(string json, string fieldName)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string marker = "\"" + fieldName + "\"";
            int idx = json.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return set;
            int open = json.IndexOf('[', idx + marker.Length);
            if (open < 0) return set;
            int close = json.IndexOf(']', open + 1);
            if (close < 0) return set;
            string inner = json.Substring(open + 1, close - open - 1);
            int i = 0;
            while (i < inner.Length)
            {
                int q1 = inner.IndexOf('"', i);
                if (q1 < 0) break;
                StringBuilder item = new StringBuilder();
                int j = q1 + 1;
                while (j < inner.Length)
                {
                    char c = inner[j];
                    if (c == '\\' && j + 1 < inner.Length) { item.Append(inner[j + 1]); j += 2; }
                    else if (c == '"') break;
                    else { item.Append(c); j++; }
                }
                string val = item.ToString().Trim();
                if (!string.IsNullOrEmpty(val)) set.Add(val);
                i = j + 1;
            }
            return set;
        }
    }
}
