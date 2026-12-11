using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.Win32;

namespace WinForge
{
    // ==================== BUILT-IN MICROSOFT BLOATWARE (APPX) & ONEDRIVE ====================

    internal sealed class BloatAppItem
    {
        public string PackageName;
        public string NameEn, NameTr, NameZh;
        public string NoteEn, NoteTr, NoteZh;
        public bool DefaultSafeBloat;
        public bool IsInstalled;
        public bool Selected;

        public BloatAppItem(string pkg, string nEn, string nTr, string nZh, string noteEn, string noteTr, string noteZh, bool safeDefault)
        {
            PackageName = pkg;
            NameEn = nEn; NameTr = nTr; NameZh = nZh;
            NoteEn = noteEn; NoteTr = noteTr; NoteZh = noteZh;
            DefaultSafeBloat = safeDefault;
        }

        public string GetName(string lang) { return Loc.T(lang, NameEn, NameTr, NameZh); }
        public string GetNote(string lang) { return Loc.T(lang, NoteEn, NoteTr, NoteZh); }
    }

    internal enum OneDriveRemoveResult { Removed, StillInstalled, BlockedKnownFolderBackup, NotInstalled }

    internal static class DebloatEngine
    {
        // Curated removable Appx packages. NEVER includes Store, App Installer (WinGet), Calculator, Photos,
        // Camera, Notepad, Paint, Terminal, Snipping Tool, Windows Security, Edge/WebView2 or frameworks.
        public static List<BloatAppItem> BuildCatalog()
        {
            List<BloatAppItem> l = new List<BloatAppItem>();
            // --- Microsoft promo / web-wrapper apps (safe default) ---
            l.Add(new BloatAppItem("Clipchamp.Clipchamp", "Microsoft Clipchamp", "Microsoft Clipchamp", "Clipchamp 视频剪辑", "Preinstalled video editor", "Önyüklü video düzenleyici", "预装视频剪辑", true));
            l.Add(new BloatAppItem("Microsoft.WindowsFeedbackHub", "Feedback Hub", "Geri Bildirim Merkezi", "反馈中心", "Telemetry feedback app", "Geri bildirim uygulaması", "反馈应用", true));
            l.Add(new BloatAppItem("Microsoft.GetHelp", "Get Help", "Yardım Al", "获取帮助", "Support web wrapper", "Destek kısayolu", "在线支持", true));
            l.Add(new BloatAppItem("Microsoft.Getstarted", "Microsoft Tips", "İpuçları", "使用技巧", "Intro tips", "Başlangıç ipuçları", "新手提示", true));
            l.Add(new BloatAppItem("Microsoft.BingNews", "Microsoft News", "Microsoft Haberler", "微软资讯", "MSN news app", "MSN haber uygulaması", "MSN 新闻", true));
            l.Add(new BloatAppItem("Microsoft.BingWeather", "MSN Weather", "MSN Hava Durumu", "MSN 天气", "Weather app", "Hava durumu", "天气应用", true));
            l.Add(new BloatAppItem("Microsoft.BingSearch", "Bing Search", "Bing Arama", "必应搜索", "Bing search app", "Bing arama uygulaması", "必应搜索应用", true));
            l.Add(new BloatAppItem("Microsoft.BingFinance", "MSN Money", "MSN Para", "MSN 财经", "Finance app (legacy)", "Finans uygulaması (eski)", "财经应用（旧）", true));
            l.Add(new BloatAppItem("Microsoft.BingSports", "MSN Sports", "MSN Spor", "MSN 体育", "Sports app (legacy)", "Spor uygulaması (eski)", "体育应用（旧）", true));
            l.Add(new BloatAppItem("Microsoft.BingTravel", "MSN Travel", "MSN Seyahat", "MSN 旅游", "Travel app (legacy)", "Seyahat uygulaması (eski)", "旅游应用（旧）", true));
            l.Add(new BloatAppItem("Microsoft.BingFoodAndDrink", "MSN Food & Drink", "MSN Yemek", "MSN 美食", "Recipes app (legacy)", "Tarif uygulaması (eski)", "美食应用（旧）", true));
            l.Add(new BloatAppItem("Microsoft.BingHealthAndFitness", "MSN Health & Fitness", "MSN Sağlık", "MSN 健康", "Fitness app (legacy)", "Sağlık uygulaması (eski)", "健康应用（旧）", true));
            l.Add(new BloatAppItem("Microsoft.MicrosoftOfficeHub", "Microsoft 365 (Office) Hub", "Microsoft 365 (Office)", "Microsoft 365 中心", "Subscription launcher", "Abonelik başlatıcı", "订阅推广入口", true));
            l.Add(new BloatAppItem("Microsoft.OutlookForWindows", "New Outlook", "Yeni Outlook", "新版 Outlook", "Web-based mail app", "Web tabanlı e-posta", "网页版邮件", true));
            l.Add(new BloatAppItem("microsoft.windowscommunicationsapps", "Mail & Calendar (legacy)", "Posta ve Takvim (eski)", "邮件和日历（旧）", "Retired by Microsoft", "Microsoft desteği bitti", "微软已停止支持", true));
            l.Add(new BloatAppItem("MSTeams", "Microsoft Teams (personal)", "Microsoft Teams (kişisel)", "Microsoft Teams 个人版", "Consumer Teams", "Kişisel Teams", "个人版 Teams", true));
            l.Add(new BloatAppItem("MicrosoftTeams", "Teams Chat (Win11 21H2)", "Teams Sohbet (Win11 21H2)", "Teams 聊天（Win11 21H2）", "Old consumer Teams", "Eski kişisel Teams", "旧版个人 Teams", true));
            l.Add(new BloatAppItem("Microsoft.SkypeApp", "Skype", "Skype", "Skype", "Retired by Microsoft", "Microsoft desteği bitti", "微软已停止服务", true));
            l.Add(new BloatAppItem("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Solitaire Koleksiyonu", "纸牌合集", "Ad-supported games", "Reklamlı oyunlar", "含广告游戏", true));
            l.Add(new BloatAppItem("Microsoft.People", "People", "Kişiler", "人脉", "Legacy contacts", "Eski kişiler", "旧版联系人", true));
            l.Add(new BloatAppItem("Microsoft.WindowsMaps", "Windows Maps", "Windows Haritalar", "Windows 地图", "Maps app", "Harita uygulaması", "地图应用", true));
            l.Add(new BloatAppItem("Microsoft.549981C3F5F10", "Cortana (legacy app)", "Cortana (eski uygulama)", "Cortana（旧应用）", "Retired assistant", "Kullanımdan kalktı", "已停用助手", true));
            l.Add(new BloatAppItem("Microsoft.Copilot", "Microsoft Copilot app", "Microsoft Copilot uygulaması", "Microsoft Copilot 应用", "AI chat app", "Yapay zekâ sohbet", "AI 聊天应用", true));
            l.Add(new BloatAppItem("Microsoft.PowerAutomateDesktop", "Power Automate", "Power Automate", "Power Automate", "RPA tool", "Otomasyon aracı", "自动化工具", true));
            l.Add(new BloatAppItem("Microsoft.Windows.DevHome", "Dev Home", "Dev Home", "Dev Home", "Retired dev dashboard", "Kullanımdan kalktı", "已停用的开发面板", true));
            l.Add(new BloatAppItem("Microsoft.Todos", "Microsoft To Do", "Microsoft To Do", "Microsoft To Do", "Task list", "Görev listesi", "待办清单", true));
            l.Add(new BloatAppItem("Microsoft.ZuneVideo", "Movies & TV", "Filmler ve TV", "电影和电视", "Legacy video app", "Eski video uygulaması", "旧版视频应用", true));
            l.Add(new BloatAppItem("Microsoft.3DBuilder", "3D Builder", "3D Builder", "3D Builder", "Legacy 3D app", "Eski 3D uygulaması", "旧版 3D 应用", true));
            l.Add(new BloatAppItem("Microsoft.Microsoft3DViewer", "3D Viewer", "3D Görüntüleyici", "3D 查看器", "Legacy 3D viewer", "Eski 3D görüntüleyici", "旧版 3D 查看器", true));
            l.Add(new BloatAppItem("Microsoft.MixedReality.Portal", "Mixed Reality Portal", "Karma Gerçeklik Portalı", "混合现实门户", "Retired VR portal", "Kullanımdan kalktı", "已停用 VR 门户", true));
            l.Add(new BloatAppItem("Microsoft.Print3D", "Print 3D", "3D Yazdır", "3D 打印", "Legacy 3D printing", "Eski 3D yazdırma", "旧版 3D 打印", true));
            l.Add(new BloatAppItem("Microsoft.MSPaint", "Paint 3D", "Paint 3D", "画图 3D", "Retired Paint 3D", "Kullanımdan kalktı", "已停用画图 3D", true));
            l.Add(new BloatAppItem("Microsoft.Office.OneNote", "OneNote for Windows 10", "OneNote (Windows 10)", "OneNote for Windows 10", "Legacy UWP OneNote", "Eski UWP OneNote", "旧版 UWP OneNote", true));
            l.Add(new BloatAppItem("Microsoft.OneConnect", "Mobile Plans", "Mobil Planlar", "移动套餐", "Carrier plans app", "Operatör planları", "运营商套餐", true));
            l.Add(new BloatAppItem("Microsoft.Messaging", "Messaging", "Mesajlaşma", "消息", "Legacy SMS app", "Eski SMS uygulaması", "旧版短信", true));
            l.Add(new BloatAppItem("Microsoft.Wallet", "Microsoft Pay", "Microsoft Pay", "Microsoft 支付", "Legacy wallet", "Eski cüzdan", "旧版钱包", true));
            l.Add(new BloatAppItem("MicrosoftCorporationII.MicrosoftFamily", "Microsoft Family", "Microsoft Aile", "Microsoft 家庭", "Family Safety app", "Aile Güvenliği", "家庭安全", true));
            // --- Sponsored third-party apps pushed by Windows (safe default) ---
            l.Add(new BloatAppItem("king.com.CandyCrushSaga", "Candy Crush Saga", "Candy Crush Saga", "糖果传奇", "Sponsored game", "Sponsorlu oyun", "赞助游戏", true));
            l.Add(new BloatAppItem("king.com.CandyCrushSodaSaga", "Candy Crush Soda Saga", "Candy Crush Soda", "糖果苏打传奇", "Sponsored game", "Sponsorlu oyun", "赞助游戏", true));
            l.Add(new BloatAppItem("king.com.BubbleWitch3Saga", "Bubble Witch 3", "Bubble Witch 3", "泡泡女巫 3", "Sponsored game", "Sponsorlu oyun", "赞助游戏", true));
            l.Add(new BloatAppItem("SpotifyAB.SpotifyMusic", "Spotify (preinstalled)", "Spotify (önyüklü)", "Spotify（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("Disney.37853FC22B2CE", "Disney+", "Disney+", "Disney+", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("4DF9E0F8.Netflix", "Netflix (preinstalled)", "Netflix (önyüklü)", "Netflix（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("BytedancePte.Ltd.TikTok", "TikTok (preinstalled)", "TikTok (önyüklü)", "TikTok（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("Facebook.Facebook", "Facebook (preinstalled)", "Facebook (önyüklü)", "Facebook（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("Facebook.InstagramBeta", "Instagram (preinstalled)", "Instagram (önyüklü)", "Instagram（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("AmazonVideo.PrimeVideo", "Prime Video (preinstalled)", "Prime Video (önyüklü)", "Prime Video（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("AdobeSystemsIncorporated.AdobePhotoshopExpress", "Photoshop Express", "Photoshop Express", "Photoshop Express", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("Duolingo-LearnLanguagesforFree", "Duolingo (preinstalled)", "Duolingo (önyüklü)", "多邻国（预装）", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            l.Add(new BloatAppItem("Flipboard.Flipboard", "Flipboard", "Flipboard", "Flipboard", "Sponsored app", "Sponsorlu uygulama", "赞助应用", true));
            // --- Useful for some people: never preselected ---
            l.Add(new BloatAppItem("MicrosoftCorporationII.QuickAssist", "Quick Assist", "Hızlı Yardım", "快速助手", "Remote support", "Uzaktan yardım", "远程协助", false));
            l.Add(new BloatAppItem("Microsoft.YourPhone", "Phone Link", "Telefon Bağlantısı", "手机连接", "Phone sync", "Telefon eşitleme", "手机同步", false));
            l.Add(new BloatAppItem("Microsoft.MicrosoftStickyNotes", "Sticky Notes", "Yapışkan Notlar", "便笺", "Desktop notes", "Masaüstü notları", "桌面便笺", false));
            l.Add(new BloatAppItem("Microsoft.ZuneMusic", "Media Player", "Medya Oynatıcı", "媒体播放器", "Music & video player", "Müzik ve video oynatıcı", "音乐视频播放器", false));
            l.Add(new BloatAppItem("Microsoft.WindowsSoundRecorder", "Sound Recorder", "Ses Kaydedici", "录音机", "Voice recorder", "Ses kaydedici", "录音机", false));
            l.Add(new BloatAppItem("Microsoft.WindowsAlarms", "Clock", "Saat", "时钟", "Alarms & timers", "Alarm ve zamanlayıcı", "闹钟计时器", false));
            l.Add(new BloatAppItem("MicrosoftWindows.Client.WebExperience", "Widgets Platform", "Araç Takımları Platformu", "小组件平台", "Removes the Widgets board", "Araç Takımları panelini kaldırır", "移除小组件面板", false));
            l.Add(new BloatAppItem("Microsoft.XboxGamingOverlay", "Xbox Game Bar", "Xbox Game Bar", "Xbox Game Bar", "Keep if you record games", "Oyun kaydı için gerekli", "录制游戏需要", false));
            l.Add(new BloatAppItem("Microsoft.XboxGameOverlay", "Xbox Game Overlay", "Xbox Oyun Katmanı", "Xbox 游戏覆盖", "Game Bar helper", "Game Bar yardımcısı", "Game Bar 组件", false));
            l.Add(new BloatAppItem("Microsoft.XboxSpeechToTextOverlay", "Xbox Speech-to-Text", "Xbox Konuşmadan Metne", "Xbox 语音转文字", "Game Bar helper", "Game Bar yardımcısı", "Game Bar 组件", false));
            l.Add(new BloatAppItem("Microsoft.Xbox.TCUI", "Xbox TCUI", "Xbox TCUI", "Xbox TCUI", "Xbox sign-in UI", "Xbox oturum arayüzü", "Xbox 登录界面", false));
            l.Add(new BloatAppItem("Microsoft.GamingApp", "Xbox App", "Xbox Uygulaması", "Xbox 应用", "Game Pass client", "Game Pass istemcisi", "Game Pass 客户端", false));
            return l;
        }

        public static int ScanInstalledBloat(List<BloatAppItem> catalog)
        {
            int count = 0;
            try
            {
                bool admin = WinNative.IsAdministrator();
                string script = admin
                    ? "Get-AppxPackage -AllUsers | Select-Object -ExpandProperty Name; Get-AppxProvisionedPackage -Online | Select-Object -ExpandProperty DisplayName"
                    : "Get-AppxPackage | Select-Object -ExpandProperty Name";
                StringBuilder sb = new StringBuilder();
                WinNative.RunPowerShellEncoded(script, delegate(string line) { sb.AppendLine(line); }, null);
                HashSet<string> installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in sb.ToString().Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    installed.Add(raw.Trim());
                foreach (BloatAppItem item in catalog)
                {
                    item.IsInstalled = installed.Contains(item.PackageName);
                    if (item.IsInstalled) count++;
                }
            }
            catch (Exception ex) { Log.Error("bloat scan", ex); }
            return count;
        }

        internal static string BuildRemoveScript(string packageName, bool admin)
        {
            string n = packageName.Replace("'", "''");
            if (!admin)
            {
                return "$n='" + n + "'; $p = Get-AppxPackage -Name $n -ErrorAction SilentlyContinue; " +
                       "foreach ($x in $p) { try { Remove-AppxPackage -Package $x.PackageFullName -ErrorAction Stop; Write-Output ('Removed ' + $x.PackageFullName) } catch { Write-Output ('WARN: ' + $_.Exception.Message) } }; " +
                       "if (Get-AppxPackage -Name $n -ErrorAction SilentlyContinue) { exit 2 } else { exit 0 }";
            }
            return "$n='" + n + "'; " +
                   "$p = Get-AppxPackage -AllUsers -Name $n -ErrorAction SilentlyContinue; " +
                   "foreach ($x in $p) { try { Remove-AppxPackage -Package $x.PackageFullName -AllUsers -ErrorAction Stop; Write-Output ('Removed (all users) ' + $x.PackageFullName) } " +
                   "catch { try { Remove-AppxPackage -Package $x.PackageFullName -ErrorAction Stop; Write-Output ('Removed (current user) ' + $x.PackageFullName) } catch { Write-Output ('WARN: ' + $_.Exception.Message) } } }; " +
                   "Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $n } | ForEach-Object { " +
                   "try { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction Stop | Out-Null; Write-Output ('Deprovisioned ' + $_.PackageName) } catch { Write-Output ('WARN provisioned: ' + $_.Exception.Message) } }; " +
                   "if (Get-AppxPackage -Name $n -ErrorAction SilentlyContinue) { exit 2 } else { exit 0 }";
        }

        /// <summary>As admin: removes for all users AND deprovisions (so new accounts don't get it back). Otherwise current user only.</summary>
        public static void RemoveSelectedBloat(List<BloatAppItem> selected, Action<string> log, Func<bool> isCancelled, out int removedCount, out int failedCount)
        {
            removedCount = 0; failedCount = 0;
            bool admin = WinNative.IsAdministrator();
            if (!admin && log != null) log("[Debloat] Not elevated: removing for the current user only (run as admin to remove for all users and stop reinstalls).");
            foreach (BloatAppItem item in selected)
            {
                if (isCancelled != null && isCancelled()) break;
                if (log != null) log("[Debloat] Removing " + item.NameEn + " (" + item.PackageName + ")...");
                int rc = WinNative.RunPowerShellEncoded(BuildRemoveScript(item.PackageName, admin), log, isCancelled);
                if (rc == 0)
                {
                    removedCount++;
                    item.IsInstalled = false;
                    item.Selected = false;
                    if (log != null) log("[OK] " + item.PackageName);
                }
                else
                {
                    failedCount++;
                    if (log != null) log("[WARN] " + item.PackageName + " is still installed (exit " + rc + ").");
                }
            }
        }

        // ==================== MICROSOFT ONEDRIVE REMOVE / REINSTALL ====================

        private const string OneDriveClsid = @"Software\Classes\CLSID\{018D5C66-4533-4307-9B53-224DE2ED1FE6}";

        public static bool IsOneDriveInstalled()
        {
            string p1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive\OneDrive.exe");
            string p2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe");
            string p3 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft OneDrive\OneDrive.exe");
            return File.Exists(p1) || File.Exists(p2) || File.Exists(p3);
        }

        private static bool IsPerMachineInstall()
        {
            return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe")) ||
                   File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft OneDrive\OneDrive.exe"));
        }

        /// <summary>Known folders (Desktop / Documents / Pictures) redirected into OneDrive by "folder backup".</summary>
        public static List<string> GetKnownFoldersInOneDrive()
        {
            List<string> r = new List<string>();
            string[] names = new string[] { "Desktop", "Personal", "My Pictures", "My Music", "My Video", "{374DE290-123F-4565-9164-39C4925E467B}" };
            foreach (string n in names)
            {
                string v = RegHelper.ReadString(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", n, "");
                if (v.IndexOf("OneDrive", StringComparison.OrdinalIgnoreCase) >= 0) r.Add(Environment.ExpandEnvironmentVariables(v));
            }
            return r;
        }

        public static string FindOneDriveSetupExe()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sys32 = Path.Combine(win, @"System32\OneDriveSetup.exe");
            string wow64 = Path.Combine(win, @"SysWOW64\OneDriveSetup.exe");
            if (File.Exists(sys32)) return sys32;
            if (File.Exists(wow64)) return wow64;
            string[] bases = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft OneDrive"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft OneDrive")
            };
            foreach (string b in bases)
            {
                if (string.IsNullOrEmpty(b) || !Directory.Exists(b)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(b))
                    {
                        string cand = Path.Combine(sub, "OneDriveSetup.exe");
                        if (File.Exists(cand)) return cand;
                    }
                }
                catch { }
            }
            return "";
        }

        public static OneDriveRemoveResult RemoveOneDrive(Action<string> log, Func<bool> isCancelled)
        {
            List<string> kfm = GetKnownFoldersInOneDrive();
            if (kfm.Count > 0)
            {
                if (log != null)
                {
                    log("[OneDrive] STOPPED: these folders are redirected into OneDrive (folder backup is on):");
                    foreach (string k in kfm) log("    " + k);
                    log("[OneDrive] Turn off 'Manage backup' in OneDrive settings first so your files move back, then try again.");
                }
                return OneDriveRemoveResult.BlockedKnownFolderBackup;
            }
            if (!IsOneDriveInstalled() && string.IsNullOrEmpty(FindOneDriveSetupExe()))
            {
                if (log != null) log("[OneDrive] Not installed.");
                return OneDriveRemoveResult.NotInstalled;
            }

            if (log != null) log("[OneDrive] Stopping OneDrive.exe...");
            WinNative.RunProcessStreaming("taskkill.exe", "/f /im OneDrive.exe", null, null);

            string setup = FindOneDriveSetupExe();
            bool admin = WinNative.IsAdministrator();
            if (!string.IsNullOrEmpty(setup))
            {
                string args = (IsPerMachineInstall() && admin) ? "/uninstall /allusers" : "/uninstall";
                if (log != null) log("[OneDrive] Running official uninstaller: " + setup + " " + args);
                WinNative.RunProcessStreaming(setup, args, log, isCancelled, 300000);
            }
            if (IsOneDriveInstalled())
            {
                if (log != null) log("[OneDrive] Trying WinGet uninstall Microsoft.OneDrive...");
                WinNative.RunProcessStreaming("winget.exe", "uninstall --id Microsoft.OneDrive --exact --silent --accept-source-agreements --disable-interactivity", log, isCancelled, 300000);
            }

            // Leftovers: autostart entry, update tasks, Explorer sidebar pin, setup for new user profiles
            RegHelper.DeleteValueSafe(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive");
            foreach (string task in TaskCtlExt.ListRootTasks("OneDrive"))
            {
                if (WinNative.RunProcessStreaming("schtasks.exe", "/Delete /TN \"" + task + "\" /F", null, null) == 0 && log != null) log("[OneDrive] Removed task: " + task);
            }
            RegHelper.WriteDword(Registry.CurrentUser, OneDriveClsid, "System.IsPinnedToNameSpaceTree", 0);
            if (admin) RemoveDefaultUserOneDriveSetup(log);
            try
            {
                string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive");
                if (!IsOneDriveInstalled() && Directory.Exists(appDir)) Directory.Delete(appDir, true);
            }
            catch { }

            bool removed = !IsOneDriveInstalled();
            if (log != null) log(removed ? "[OneDrive] Removed. Your files in %USERPROFILE%\\OneDrive were NOT touched." : "[OneDrive] OneDrive is still installed (see messages above).");
            return removed ? OneDriveRemoveResult.Removed : OneDriveRemoveResult.StillInstalled;
        }

        private static void RemoveDefaultUserOneDriveSetup(Action<string> log)
        {
            string hive = Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), @"Users\Default\NTUSER.DAT");
            if (!File.Exists(hive)) return;
            if (WinNative.RunProcessStreaming("reg.exe", "load HKU\\WinForgeDefault \"" + hive + "\"", null, null) != 0) return;
            try
            {
                int rc = WinNative.RunProcessStreaming("reg.exe", "delete \"HKU\\WinForgeDefault\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v OneDriveSetup /f", null, null);
                if (rc == 0 && log != null) log("[OneDrive] New user profiles will no longer install OneDrive.");
            }
            finally
            {
                GC.Collect(); GC.WaitForPendingFinalizers();
                WinNative.RunProcessStreaming("reg.exe", "unload HKU\\WinForgeDefault", null, null);
            }
        }

        public static bool ReinstallOneDrive(Action<string> log, Func<bool> isCancelled)
        {
            RegHelper.DeleteValueSafe(Registry.CurrentUser, OneDriveClsid, "System.IsPinnedToNameSpaceTree");
            RegRoot.DeleteKeyIfEmpty(RegistryHive.CurrentUser, OneDriveClsid);
            string builtIn = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\OneDriveSetup.exe");
            int rc = -2;
            if (WingetEngine.IsWingetAvailableQuick())
            {
                if (log != null) log("[OneDrive] Installing Microsoft OneDrive via WinGet...");
                rc = WinNative.RunProcessStreaming("winget.exe", "install --id Microsoft.OneDrive --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", log, isCancelled, 600000);
            }
            if (!IsOneDriveInstalled() && File.Exists(builtIn))
            {
                if (log != null) log("[OneDrive] Running the built-in installer: " + builtIn);
                rc = WinNative.RunProcessStreaming(builtIn, "/silent", log, isCancelled, 600000);
            }
            bool ok = IsOneDriveInstalled();
            if (log != null) log(ok ? "[OneDrive] Installed." : "[OneDrive] Install did not complete (exit " + rc + ").");
            return ok;
        }
    }

    internal static class TaskCtlExt
    {
        /// <summary>Lists task names in the root Task Scheduler folder that start with the given prefix.</summary>
        public static List<string> ListRootTasks(string prefix)
        {
            List<string> r = new List<string>();
            object svc = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return r;
                svc = Activator.CreateInstance(t);
                svc.GetType().InvokeMember("Connect", System.Reflection.BindingFlags.InvokeMethod, null, svc, null);
                object folder = svc.GetType().InvokeMember("GetFolder", System.Reflection.BindingFlags.InvokeMethod, null, svc, new object[] { "\\" });
                object tasks = folder.GetType().InvokeMember("GetTasks", System.Reflection.BindingFlags.InvokeMethod, null, folder, new object[] { 1 });
                int count = (int)tasks.GetType().InvokeMember("Count", System.Reflection.BindingFlags.GetProperty, null, tasks, null);
                for (int i = 1; i <= count; i++)
                {
                    object task = tasks.GetType().InvokeMember("Item", System.Reflection.BindingFlags.GetProperty, null, tasks, new object[] { i });
                    string name = (string)task.GetType().InvokeMember("Name", System.Reflection.BindingFlags.GetProperty, null, task, null);
                    if (name != null && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) r.Add(name);
                }
            }
            catch { }
            finally { try { if (svc != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(svc); } catch { } }
            return r;
        }
    }

    // ==================== 1-CLICK DNS SWITCHER (IPv4 + IPv6) ====================

    internal sealed class DnsPreset
    {
        public string Id;
        public string NameEn, NameTr, NameZh;
        public string PrimaryV4, SecondaryV4, PrimaryV6, SecondaryV6;
        public string TagEn, TagTr, TagZh;
        public bool IsDhcp;
        /// <summary>DNS-over-HTTPS template (the same templates WinUtil registers). Empty = no DoH.</summary>
        public string DohTemplate = "";
        /// <summary>"Fastest": measures the benchmark-eligible providers and applies the quickest one.</summary>
        public bool IsFastest;
        public bool BenchmarkEligible;

        public DnsPreset(string id, string nEn, string nTr, string nZh, string p4, string s4, string p6, string s6, string tEn, string tTr, string tZh, bool dhcp)
        {
            Id = id; NameEn = nEn; NameTr = nTr; NameZh = nZh;
            PrimaryV4 = p4; SecondaryV4 = s4; PrimaryV6 = p6; SecondaryV6 = s6;
            TagEn = tEn; TagTr = tTr; TagZh = tZh;
            IsDhcp = dhcp;
        }

        public DnsPreset Doh(string template) { DohTemplate = template ?? ""; return this; }
        public DnsPreset Benchmark() { BenchmarkEligible = true; return this; }

        public string GetName(string lang) { return Loc.T(lang, NameEn, NameTr, NameZh); }
        public string GetTag(string lang) { return Loc.T(lang, TagEn, TagTr, TagZh); }

        /// <summary>The preset's server addresses in canonical form, IPv4 first, empty ones left out.</summary>
        public List<string> Addresses()
        {
            List<string> r = new List<string>();
            foreach (string a in new string[] { PrimaryV4, SecondaryV4, PrimaryV6, SecondaryV6 })
            {
                string n = DnsEngine.NormalizeIp(a);
                if (n.Length > 0 && !r.Contains(n)) r.Add(n);
            }
            return r;
        }
    }

    internal sealed class LiveDnsStatus
    {
        public List<string> ActiveAdapters = new List<string>();
        public string PrimaryAdapterName = "";
        public string CurrentDnsDisplay = "";
        public string ActivePresetId = "";
        /// <summary>Windows can do DNS over HTTPS (Windows 11 / Server 2022 and later).</summary>
        public bool DohSupported;
        /// <summary>The primary adapter's first DNS server is set to encrypted (DohFlags) right now.</summary>
        public bool DohActive;
    }

    internal sealed class DohServerEntry
    {
        public string Template = "";
        public bool AllowFallbackToUdp;
        public bool AutoUpgrade;
    }

    internal static class DnsEngine
    {
        public const int Unreachable = 9999;

        public static List<DnsPreset> BuildPresets()
        {
            List<DnsPreset> l = new List<DnsPreset>();
            l.Add(new DnsPreset("dhcp", "Automatic (DHCP)", "Otomatik (DHCP)", "自动获取 (DHCP)", "", "", "", "", "Router / ISP default", "Modem / İSS varsayılanı", "路由器/运营商默认", true));
            DnsPreset fastest = new DnsPreset("fastest", "Fastest (auto)", "En Hızlı (otomatik)", "最快（自动）", "", "", "", "",
                "Tests Cloudflare & Google, applies the faster", "Cloudflare ve Google'ı ölçer, hızlıyı seçer", "测速 Cloudflare 与 Google，选用更快者", false);
            fastest.IsFastest = true;
            l.Add(fastest);
            l.Add(new DnsPreset("cloudflare", "Cloudflare", "Cloudflare", "Cloudflare", "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001", "Fast, privacy-first", "Hızlı, gizlilik odaklı", "快速、注重隐私", false)
                .Doh("https://cloudflare-dns.com/dns-query").Benchmark());
            l.Add(new DnsPreset("cloudflare_sec", "Cloudflare Malware", "Cloudflare Zararlı Engelli", "Cloudflare 恶意拦截", "1.1.1.2", "1.0.0.2", "2606:4700:4700::1112", "2606:4700:4700::1002", "Blocks malware", "Zararlı yazılımı engeller", "拦截恶意软件", false)
                .Doh("https://security.cloudflare-dns.com/dns-query"));
            l.Add(new DnsPreset("cloudflare_family", "Cloudflare Family", "Cloudflare Aile", "Cloudflare 家庭", "1.1.1.3", "1.0.0.3", "2606:4700:4700::1113", "2606:4700:4700::1003", "Malware + adult", "Zararlı + yetişkin", "恶意+成人内容", false)
                .Doh("https://family.cloudflare-dns.com/dns-query"));
            l.Add(new DnsPreset("google", "Google", "Google", "Google", "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844", "Reliable public DNS", "Güvenilir genel DNS", "可靠公共 DNS", false)
                .Doh("https://dns.google/dns-query").Benchmark());
            l.Add(new DnsPreset("quad9", "Quad9", "Quad9", "Quad9", "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9", "Non-profit, threat blocking", "Kâr amacı gütmeyen, tehdit engelli", "非营利、拦截威胁", false)
                .Doh("https://dns.quad9.net/dns-query"));
            l.Add(new DnsPreset("adguard", "AdGuard", "AdGuard", "AdGuard", "94.140.14.14", "94.140.15.15", "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff", "Blocks ads & trackers", "Reklam ve izleyici engeller", "拦截广告与追踪", false)
                .Doh("https://dns.adguard-dns.com/dns-query"));
            l.Add(new DnsPreset("adguard_family", "AdGuard Family", "AdGuard Aile", "AdGuard 家庭", "94.140.14.15", "94.140.15.16", "2a10:50c0::bad1:ff", "2a10:50c0::bad2:ff", "Ads + adult + safe search", "Reklam + yetişkin + güvenli arama", "广告+成人+安全搜索", false)
                .Doh("https://family.adguard-dns.com/dns-query"));
            l.Add(new DnsPreset("opendns", "OpenDNS", "OpenDNS", "OpenDNS", "208.67.222.222", "208.67.220.220", "2620:119:35::35", "2620:119:53::53", "Cisco public DNS", "Cisco genel DNS", "思科公共 DNS", false)
                .Doh("https://doh.opendns.com/dns-query"));
            return l;
        }

        /// <summary>Canonical text form of an IP address ("" when it is not one), so records and lookups always match.</summary>
        public static string NormalizeIp(string ip)
        {
            System.Net.IPAddress a;
            if (string.IsNullOrEmpty(ip) || !System.Net.IPAddress.TryParse(ip.Trim(), out a)) return "";
            return a.ToString().ToLowerInvariant();
        }

        /// <summary>Skips tunnels, loopback and host-only adapters. Hyper-V/VMware NICs are NOT skipped: inside a VM (or behind a
        /// Hyper-V external switch) they are the real connection. Host-side virtual switches have no default gateway, so the
        /// gateway check in ReadLiveDnsStatus already leaves them out.</summary>
        private static bool IsVirtual(NetworkInterface ni)
        {
            string d = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
            return d.Contains("loopback") || d.Contains("bluetooth") || d.Contains("tap-") || d.Contains("wintun") || d.Contains("wireguard") ||
                   d.Contains("npcap") || d.Contains("host-only") || d.Contains("vmnet");
        }

        /// <summary>True when the adapter has statically configured DNS servers (Tcpip\Parameters\Interfaces\{id}\NameServer).</summary>
        public static bool HasStaticDns(string interfaceId)
        {
            string v = RegHelper.ReadString(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + interfaceId, "NameServer", "");
            return !string.IsNullOrEmpty(v.Trim());
        }

        public static LiveDnsStatus ReadLiveDnsStatus(List<DnsPreset> presets)
        {
            LiveDnsStatus st = new LiveDnsStatus();
            try { st.DohSupported = DohSupported; } catch { }
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType != NetworkInterfaceType.Ethernet && ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211 &&
                        ni.NetworkInterfaceType != NetworkInterfaceType.GigabitEthernet) continue;
                    if (IsVirtual(ni)) continue;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    if (props == null || props.GatewayAddresses == null || props.GatewayAddresses.Count == 0) continue;

                    st.ActiveAdapters.Add(ni.Name);
                    if (!string.IsNullOrEmpty(st.PrimaryAdapterName)) continue;
                    st.PrimaryAdapterName = ni.Name;
                    List<string> v4 = new List<string>();
                    foreach (System.Net.IPAddress ip in props.DnsAddresses)
                        if (ip.AddressFamily == AddressFamily.InterNetwork) v4.Add(ip.ToString());
                    bool isStatic = HasStaticDns(ni.Id);
                    st.CurrentDnsDisplay = (v4.Count > 0 ? string.Join(", ", v4.ToArray()) : "-") + (isStatic ? "" : " (DHCP)");
                    if (!isStatic) { st.ActivePresetId = "dhcp"; continue; }
                    st.DohActive = st.DohSupported && v4.Count > 0 && IsDohOn(ni.Id, v4[0]);
                    st.ActivePresetId = "custom";
                    if (v4.Count > 0 && presets != null)
                        foreach (DnsPreset p in presets)
                            if (!p.IsDhcp && !p.IsFastest && string.Equals(p.PrimaryV4, v4[0], StringComparison.OrdinalIgnoreCase)) { st.ActivePresetId = p.Id; break; }
                }
            }
            catch (Exception ex) { Log.Error("dns status", ex); }
            return st;
        }

        /// <summary>Interface ids (GUIDs) of the named adapters, in the same order; names that are not found are left out.</summary>
        public static List<string> AdapterIds(List<string> adapterNames)
        {
            List<string> r = new List<string>();
            if (adapterNames == null) return r;
            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
                foreach (string n in adapterNames)
                    foreach (NetworkInterface ni in all)
                        if (string.Equals(ni.Name, n, StringComparison.OrdinalIgnoreCase)) { if (!r.Contains(ni.Id)) r.Add(ni.Id); break; }
            }
            catch (Exception ex) { Log.Error("adapter ids", ex); }
            return r;
        }

        public static bool ApplyDnsPreset(DnsPreset preset, List<string> adapterNames, Action<string> log)
        {
            DnsPreset applied;
            return ApplyDnsPreset(preset, adapterNames, true, log, out applied);
        }

        /// <summary>Sets IPv4 + IPv6 DNS on the adapters. useDoh: also turn on DNS over HTTPS for the provider where Windows supports it
        /// (otherwise any DoH WinForge set earlier is put back as it was). "Fastest" measures first and applies the winner
        /// (returned in applied); "Automatic (DHCP)" resets the servers and restores the pre-WinForge DoH state.</summary>
        public static bool ApplyDnsPreset(DnsPreset preset, List<string> adapterNames, bool useDoh, Action<string> log, out DnsPreset applied)
        {
            applied = null;
            if (preset == null || adapterNames == null || adapterNames.Count == 0) return false;
            if (preset.IsFastest)
            {
                preset = ResolveFastest(log);
                if (preset == null) return false;
            }
            applied = preset;
            bool allOk = true;
            foreach (string rawAdapter in adapterNames)
            {
                if (string.IsNullOrEmpty(rawAdapter)) continue;
                string psAlias = rawAdapter.Replace("'", "''");
                string safeNetsh = rawAdapter.Replace("\"", "");
                int rc;
                if (preset.IsDhcp)
                {
                    if (log != null) log("[DNS] '" + rawAdapter + "' -> automatic (DHCP), IPv4 + IPv6");
                    rc = WinNative.RunPowerShellEncoded("Set-DnsClientServerAddress -InterfaceAlias '" + psAlias + "' -ResetServerAddresses -ErrorAction Stop", log, null, 60000);
                    if (rc != 0)
                    {
                        WinNative.RunProcessStreaming("netsh.exe", "interface ipv4 set dnsservers name=\"" + safeNetsh + "\" source=dhcp", log, null);
                        WinNative.RunProcessStreaming("netsh.exe", "interface ipv6 set dnsservers name=\"" + safeNetsh + "\" source=dhcp", log, null);
                        rc = 0;
                    }
                }
                else
                {
                    if (log != null) log("[DNS] '" + rawAdapter + "' -> " + preset.NameEn + ": " + preset.PrimaryV4 + ", " + preset.SecondaryV4 + ", " + preset.PrimaryV6 + ", " + preset.SecondaryV6);
                    rc = WinNative.RunPowerShellEncoded("Set-DnsClientServerAddress -InterfaceAlias '" + psAlias + "' -ServerAddresses @('" + preset.PrimaryV4 + "','" + preset.SecondaryV4 + "','" + preset.PrimaryV6 + "','" + preset.SecondaryV6 + "') -ErrorAction Stop", log, null, 60000);
                    if (rc != 0)
                    {
                        if (log != null) log("[DNS] IPv6 not available on this adapter — applying IPv4 only.");
                        rc = WinNative.RunPowerShellEncoded("Set-DnsClientServerAddress -InterfaceAlias '" + psAlias + "' -ServerAddresses @('" + preset.PrimaryV4 + "','" + preset.SecondaryV4 + "') -ErrorAction Stop", log, null, 60000);
                    }
                    if (rc != 0)
                    {
                        int rc1 = WinNative.RunProcessStreaming("netsh.exe", "interface ipv4 set dnsservers name=\"" + safeNetsh + "\" static " + preset.PrimaryV4 + " primary validate=no", log, null);
                        int rc2 = WinNative.RunProcessStreaming("netsh.exe", "interface ipv4 add dnsservers name=\"" + safeNetsh + "\" " + preset.SecondaryV4 + " index=2 validate=no", log, null);
                        rc = (rc1 == 0 && rc2 == 0) ? 0 : 1;
                    }
                }
                allOk &= rc == 0;
            }

            // DNS over HTTPS. A DoH problem never undoes the server change: plain DNS keeps working (like WinUtil).
            try
            {
                if (!preset.IsDhcp && useDoh && !string.IsNullOrEmpty(preset.DohTemplate) && DohSupported)
                    ApplyDoh(preset, AdapterIds(adapterNames), log);
                else
                    RestoreDoh(null, log);
            }
            catch (Exception ex) { Log.Error("doh", ex); if (log != null) log("[DoH] " + ex.Message); }

            WinNative.RunProcessStreaming("ipconfig.exe", "/flushdns", log, null);
            return allOk;
        }

        // ==================== FASTEST: DNS LATENCY BENCHMARK ====================

        /// <summary>Standard DNS query packet (RD set) for an A record.</summary>
        internal static byte[] BuildQuery(ushort id, string name)
        {
            List<byte> b = new List<byte>();
            b.Add((byte)(id >> 8)); b.Add((byte)(id & 0xFF));
            b.Add(0x01); b.Add(0x00);             // recursion desired
            b.Add(0x00); b.Add(0x01);             // 1 question
            b.Add(0); b.Add(0); b.Add(0); b.Add(0); b.Add(0); b.Add(0);
            foreach (string label in name.Split('.'))
            {
                byte[] l = Encoding.ASCII.GetBytes(label);
                b.Add((byte)l.Length);
                b.AddRange(l);
            }
            b.Add(0);
            b.Add(0x00); b.Add(0x01);             // type A
            b.Add(0x00); b.Add(0x01);             // class IN
            return b.ToArray();
        }

        /// <summary>Median round-trip time in ms of plain DNS queries to server (UDP 53), or Unreachable when none was answered.</summary>
        public static int MeasureLatencyMs(string server, int rounds, int timeoutMs)
        {
            System.Net.IPAddress ip;
            if (string.IsNullOrEmpty(server) || !System.Net.IPAddress.TryParse(server, out ip)) return Unreachable;
            string[] names = new string[] { "www.microsoft.com", "www.google.com", "www.cloudflare.com" };
            List<double> times = new List<double>();
            Random rnd = new Random();
            for (int i = 0; i < rounds; i++)
            {
                try
                {
                    using (UdpClient u = new UdpClient(ip.AddressFamily))
                    {
                        u.Client.ReceiveTimeout = timeoutMs;
                        ushort id = (ushort)rnd.Next(1, 65535);
                        byte[] q = BuildQuery(id, names[i % names.Length]);
                        Stopwatch sw = Stopwatch.StartNew();
                        u.Send(q, q.Length, new System.Net.IPEndPoint(ip, 53));
                        while (sw.ElapsedMilliseconds < timeoutMs)
                        {
                            System.Net.IPEndPoint from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
                            byte[] r = u.Receive(ref from);
                            if (r != null && r.Length >= 12 && r[0] == (byte)(id >> 8) && r[1] == (byte)(id & 0xFF) && (r[2] & 0x80) != 0)
                            {
                                times.Add(sw.Elapsed.TotalMilliseconds);
                                break;
                            }
                        }
                    }
                }
                catch (SocketException) { }
                catch (Exception ex) { Log.Write("[DNS] benchmark " + server + ": " + ex.Message); }
            }
            if (times.Count == 0) return Unreachable;
            times.Sort();
            return Math.Max(1, (int)Math.Round(times[times.Count / 2]));
        }

        /// <summary>Measures the benchmark-eligible providers (Cloudflare and Google, as in WinUtil) and returns the fastest, or null
        /// when none answered.</summary>
        public static DnsPreset ResolveFastest(Action<string> log)
        {
            DnsPreset best = null;
            int bestMs = Unreachable;
            foreach (DnsPreset p in BuildPresets())
            {
                if (!p.BenchmarkEligible) continue;
                int ms = MeasureLatencyMs(p.PrimaryV4, 5, 1500);
                if (log != null) log("[DNS] Benchmark " + p.NameEn + " (" + p.PrimaryV4 + "): " + (ms >= Unreachable ? "no answer" : ms.ToString(CultureInfo.InvariantCulture) + " ms"));
                if (ms < bestMs) { bestMs = ms; best = p; }
            }
            if (log != null)
                log(best == null ? "[DNS] Fastest: no DNS server answered (UDP 53 blocked?) — DNS left unchanged."
                                 : "[DNS] Fastest: " + best.NameEn + " (" + bestMs.ToString(CultureInfo.InvariantCulture) + " ms)");
            return best;
        }

        // ==================== DNS OVER HTTPS (WINDOWS 11 / SERVER 2022) ====================
        // Same mechanism as WinUtil and the Settings app: the provider's template is registered in Windows' DoH server list
        // (auto-upgrade on, no plain-text fallback) and each adapter's server entry gets DohFlags=1 ("On, automatic template").
        // Unlike a blind reset, WinForge records every list entry and adapter key exactly before it changes them and puts back
        // exactly that, so Windows' built-in DoH list (Cloudflare / Google / Quad9) is never lost.

        public const string DohRecordId = "dns_doh";
        private const string IfParams = @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\";
        /// <summary>Where the DNS client keeps its DoH server list (one key per address). Settable for tests.</summary>
        internal static RegistryHive DohListHive = RegistryHive.LocalMachine;
        internal static string DohListRoot = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DohWellKnownServers";
        private static int _dohSupport = -1;

        public static bool DohSupported
        {
            get
            {
                if (_dohSupport < 0)
                {
                    bool ok;
                    try
                    {
                        using (System.Management.ManagementClass mc = new System.Management.ManagementClass(@"root\StandardCimv2", "MSFT_DNSClientDohServerAddress", null))
                        { mc.Get(); ok = true; }
                    }
                    catch { ok = false; }
                    _dohSupport = ok ? 1 : 0;
                }
                return _dohSupport == 1;
            }
        }

        public static string AdapterKey(string guid) { return IfParams + guid; }

        public static string IfDohKey(string guid, string ip)
        {
            return IfParams + guid + @"\DohInterfaceSettings\" + (ip.IndexOf(':') >= 0 ? "Doh6" : "Doh") + "\\" + ip;
        }

        /// <summary>True when the adapter's entry for this DNS server says "encrypted" (DohFlags != 0).</summary>
        public static bool IsDohOn(string guid, string ip)
        {
            RegistryValueKind k; object v;
            string n = NormalizeIp(ip);
            if (n.Length == 0 || !RegRoot.TryRead(RegistryHive.LocalMachine, IfDohKey(guid, n), "DohFlags", out k, out v)) return false;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture) != 0; } catch { return false; }
        }

        public static string EncodeServer(DohServerEntry e)
        {
            if (e == null) return RegRoot.Absent;
            return "T:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(e.Template ?? "")) + "|F:" + (e.AllowFallbackToUdp ? "1" : "0") + "|A:" + (e.AutoUpgrade ? "1" : "0");
        }

        public static DohServerEntry DecodeServer(string payload)
        {
            if (string.IsNullOrEmpty(payload) || payload == RegRoot.Absent) return null;
            DohServerEntry e = new DohServerEntry();
            foreach (string part in payload.Split('|'))
            {
                if (part.StartsWith("T:", StringComparison.Ordinal)) e.Template = Encoding.UTF8.GetString(Convert.FromBase64String(part.Substring(2)));
                else if (part.StartsWith("F:", StringComparison.Ordinal)) e.AllowFallbackToUdp = part == "F:1";
                else if (part.StartsWith("A:", StringComparison.Ordinal)) e.AutoUpgrade = part == "A:1";
            }
            return e;
        }

        /// <summary>Exact snapshot of one key's values (see RegRoot.SnapshotKey).</summary>
        public static string SerializeKey(RegistryHive hive, string path) { return RegRoot.SnapshotKey(hive, path); }

        /// <summary>Puts a key's values back exactly (see RegRoot.RestoreKeySnapshot).</summary>
        public static bool RestoreKey(RegistryHive hive, string path, string snapshot) { return RegRoot.RestoreKeySnapshot(hive, path, snapshot); }

        /// <summary>Windows' DoH server list (Get-DnsClientDohServerAddress), keyed by canonical address; null when it could not be read.</summary>
        public static Dictionary<string, DohServerEntry> ReadDohServers(Action<string> log)
        {
            Dictionary<string, DohServerEntry> d = new Dictionary<string, DohServerEntry>(StringComparer.OrdinalIgnoreCase);
            bool complete = false;
            int rc = WinNative.RunPowerShellEncoded(
                "Get-DnsClientDohServerAddress -ErrorAction Stop | ForEach-Object { 'DOH|' + $_.ServerAddress + '|' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$_.DohTemplate)) + '|' + [int][bool]$_.AllowFallbackToUdp + '|' + [int][bool]$_.AutoUpgrade }; 'DOH-END'",
                delegate(string line)
                {
                    if (line == "DOH-END") { complete = true; return; }
                    if (!line.StartsWith("DOH|", StringComparison.Ordinal)) { if (log != null) log("[DoH] " + line); return; }
                    string[] f = line.Split('|');
                    if (f.Length < 5) return;
                    DohServerEntry e = new DohServerEntry();
                    try { e.Template = Encoding.UTF8.GetString(Convert.FromBase64String(f[2])); } catch { e.Template = ""; }
                    e.AllowFallbackToUdp = f[3] == "1";
                    e.AutoUpgrade = f[4] == "1";
                    string ip = NormalizeIp(f[1]);
                    if (ip.Length > 0) d[ip] = e;
                }, null, 60000);
            return rc == 0 && complete ? d : null;
        }

        private static string PsBool(bool b) { return b ? "$true" : "$false"; }
        private static string PsStr(string s) { return "'" + (s ?? "").Replace("'", "''") + "'"; }

        /// <summary>PowerShell that adds (or updates) one DoH list entry and prints OK|ip or ERR|ip|message.</summary>
        internal static string PsSetServer(string ip, DohServerEntry e, bool exists)
        {
            return "try { " + (exists ? "Set" : "Add") + "-DnsClientDohServerAddress -ServerAddress " + PsStr(ip) + " -DohTemplate " + PsStr(e.Template) +
                   " -AllowFallbackToUdp " + PsBool(e.AllowFallbackToUdp) + " -AutoUpgrade " + PsBool(e.AutoUpgrade) + " -ErrorAction Stop | Out-Null; 'OK|" + ip + "' } catch { 'ERR|" + ip + "|' + $_.Exception.Message }; ";
        }

        /// <summary>PowerShell that removes one DoH list entry (no error when it is already gone).</summary>
        internal static string PsRemoveServer(string ip)
        {
            return "try { if (Get-DnsClientDohServerAddress -ServerAddress " + PsStr(ip) + " -ErrorAction SilentlyContinue) { Remove-DnsClientDohServerAddress -ServerAddress " + PsStr(ip) +
                   " -Confirm:$false -ErrorAction Stop | Out-Null }; 'OK|" + ip + "' } catch { 'ERR|" + ip + "|' + $_.Exception.Message }; ";
        }

        private static HashSet<string> RunServerScript(string script, Action<string> log)
        {
            HashSet<string> ok = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(script)) return ok;
            WinNative.RunPowerShellEncoded(script, delegate(string line)
            {
                if (line.StartsWith("OK|", StringComparison.Ordinal)) ok.Add(NormalizeIp(line.Substring(3)));
                else if (log != null) log("[DoH] " + line);
            }, null, 120000);
            return ok;
        }

        /// <summary>The DoH list key of one server address (an existing key whose name is the same address, else the canonical name).</summary>
        internal static string DohListKey(string ip)
        {
            string n = NormalizeIp(ip);
            try
            {
                using (RegistryKey root = RegRoot.Open(DohListHive))
                using (RegistryKey list = root.OpenSubKey(DohListRoot, false))
                    if (list != null)
                        foreach (string s in list.GetSubKeyNames())
                            if (NormalizeIp(s) == n && n.Length > 0) return DohListRoot + "\\" + s;
            }
            catch { }
            return DohListRoot + "\\" + (n.Length > 0 ? n : ip);
        }

        /// <summary>After Windows' DoH cmdlets put an entry back, its registry key is put back exactly as recorded: the cmdlets write
        /// an explicit Flags=0 where Windows' built-in entries have none, and leave an empty key behind for a removed entry. Both
        /// mean the same to Windows, but WinForge's revert is exact.</summary>
        internal static bool RestoreDohListKey(string ip, string snapshot)
        {
            if (snapshot == null) return false;
            return RegRoot.RestoreKeySnapshot(DohListHive, DohListKey(ip), snapshot);
        }

        /// <summary>Existence of the adapter key and its DohInterfaceSettings / Doh / Doh6 keys, as four 0/1 flags.</summary>
        internal static string AdapterKeyFlags(string guid)
        {
            string a = AdapterKey(guid), s = a + @"\DohInterfaceSettings";
            return (RegRoot.KeyExists(RegistryHive.LocalMachine, a) ? "1" : "0") + (RegRoot.KeyExists(RegistryHive.LocalMachine, s) ? "1" : "0") +
                   (RegRoot.KeyExists(RegistryHive.LocalMachine, s + @"\Doh") ? "1" : "0") + (RegRoot.KeyExists(RegistryHive.LocalMachine, s + @"\Doh6") ? "1" : "0");
        }

        /// <summary>Turns on DNS over HTTPS for the preset's servers on the given adapters (by interface GUID). Servers WinForge made
        /// encrypted for an earlier preset are put back first. Returns true when every server and adapter entry was set.</summary>
        public static bool ApplyDoh(DnsPreset preset, List<string> adapterIds, Action<string> log)
        {
            if (preset == null || string.IsNullOrEmpty(preset.DohTemplate) || preset.IsDhcp) return false;
            if (!DohSupported) { if (log != null) log("[DoH] DNS over HTTPS needs Windows 11 — plain DNS only."); return false; }
            List<string> ips = preset.Addresses();
            RestoreDoh(new HashSet<string>(ips, StringComparer.OrdinalIgnoreCase), log);

            Dictionary<string, DohServerEntry> before = ReadDohServers(log);
            if (before == null) { if (log != null) log("[DoH] Windows' DoH server list could not be read — plain DNS only."); return false; }
            RegistryHive store = RegistryHive.LocalMachine;
            StringBuilder ps = new StringBuilder();
            DohServerEntry want = new DohServerEntry();
            want.Template = preset.DohTemplate; want.AllowFallbackToUdp = false; want.AutoUpgrade = true;
            foreach (string ip in ips)
            {
                DohServerEntry cur;
                bool exists = before.TryGetValue(ip, out cur);
                string keySnap = RegRoot.SnapshotKey(DohListHive, DohListKey(ip));
                if (keySnap == null || !Originals.SaveOnce(DohRecordId, store, "srk|" + ip, keySnap)) return false;
                if (!Originals.SaveOnce(DohRecordId, store, "srv|" + ip, exists ? EncodeServer(cur) : RegRoot.Absent)) return false;
                ps.Append(PsSetServer(ip, want, exists));
            }
            HashSet<string> registered = RunServerScript(ps.ToString(), log);

            bool allOk = registered.Count == ips.Count;
            foreach (string guid in adapterIds ?? new List<string>())
            {
                if (string.IsNullOrEmpty(guid)) continue;
                if (!Originals.SaveOnce(DohRecordId, store, "ifk|" + guid, AdapterKeyFlags(guid))) { allOk = false; continue; }
                foreach (string ip in ips)
                {
                    if (!registered.Contains(ip)) continue;   // an adapter entry without a known template would break lookups
                    string key = IfDohKey(guid, ip);
                    string snap = SerializeKey(RegistryHive.LocalMachine, key);
                    if (snap == null || !Originals.SaveOnce(DohRecordId, store, "ifv|" + guid + "|" + ip, snap)) { allOk = false; continue; }
                    allOk &= RegRoot.Write(RegistryHive.LocalMachine, key, "DohFlags", RegistryValueKind.QWord, 1L);
                }
            }
            if (log != null)
                log(allOk ? "[DoH] Encrypted DNS on for " + preset.NameEn + " (" + preset.DohTemplate + ")."
                          : "[DoH] Encrypted DNS was only partly applied — plain DNS keeps working; see the lines above.");
            return allOk;
        }

        /// <summary>Puts DNS-over-HTTPS settings back exactly as they were before WinForge, except for the servers in keep
        /// (null = everything). Returns true when nothing outside keep is left to restore.</summary>
        public static bool RestoreDoh(HashSet<string> keep, Action<string> log)
        {
            RegistryHive store = RegistryHive.LocalMachine;
            List<KeyValuePair<string, string>> recs = Originals.All(DohRecordId, store);
            if (recs.Count == 0) return true;
            bool ok = true;
            int restored = 0;

            // adapter entries
            foreach (KeyValuePair<string, string> r in recs)
            {
                if (!r.Key.StartsWith("ifv|", StringComparison.Ordinal)) continue;
                string[] f = r.Key.Split('|');
                if (f.Length != 3) continue;
                if (keep != null && keep.Contains(f[2])) continue;
                if (RestoreKey(RegistryHive.LocalMachine, IfDohKey(f[1], f[2]), r.Value)) { Originals.Remove(DohRecordId, store, r.Key); restored++; }
                else ok = false;
            }

            // Windows' DoH server list
            StringBuilder ps = new StringBuilder();
            List<string> srv = new List<string>();
            foreach (KeyValuePair<string, string> r in recs)
            {
                if (!r.Key.StartsWith("srv|", StringComparison.Ordinal)) continue;
                string ip = r.Key.Substring(4);
                if (keep != null && keep.Contains(ip)) continue;
                DohServerEntry orig = DecodeServer(r.Value);
                ps.Append(orig == null ? PsRemoveServer(ip) : PsSetServer(ip, orig, true));
                srv.Add(ip);
            }
            HashSet<string> done = RunServerScript(ps.ToString(), log);
            foreach (string ip in srv)
            {
                if (done.Contains(ip)) { Originals.Remove(DohRecordId, store, "srv|" + ip); restored++; }
                else ok = false;
            }

            // the list's registry keys, exactly (only for entries whose list entry is back)
            foreach (KeyValuePair<string, string> r in recs)
            {
                if (!r.Key.StartsWith("srk|", StringComparison.Ordinal)) continue;
                string ip = r.Key.Substring(4);
                if (keep != null && keep.Contains(ip)) continue;
                if (Originals.Get(DohRecordId, store, "srv|" + ip) != null) { ok = false; continue; }
                if (RestoreDohListKey(ip, r.Value)) Originals.Remove(DohRecordId, store, r.Key);
                else ok = false;
            }

            // keys WinForge created under each adapter (only once all of that adapter's entries are back)
            List<KeyValuePair<string, string>> left = Originals.All(DohRecordId, store);
            foreach (KeyValuePair<string, string> r in left)
            {
                if (!r.Key.StartsWith("ifk|", StringComparison.Ordinal)) continue;
                string guid = r.Key.Substring(4);
                bool pending = false;
                foreach (KeyValuePair<string, string> o in left)
                    if (o.Key.StartsWith("ifv|" + guid + "|", StringComparison.Ordinal)) { pending = true; break; }
                if (pending) continue;
                string flags = (r.Value ?? "1111").PadRight(4, '1');
                string a = AdapterKey(guid), s = a + @"\DohInterfaceSettings";
                if (flags[3] == '0') RegRoot.DeleteKeyIfEmpty(RegistryHive.LocalMachine, s + @"\Doh6");
                if (flags[2] == '0') RegRoot.DeleteKeyIfEmpty(RegistryHive.LocalMachine, s + @"\Doh");
                if (flags[1] == '0') RegRoot.DeleteKeyIfEmpty(RegistryHive.LocalMachine, s);
                if (flags[0] == '0') RegRoot.DeleteKeyIfEmpty(RegistryHive.LocalMachine, a);
                Originals.Remove(DohRecordId, store, r.Key);
            }
            if (restored > 0 && log != null) log(ok ? "[DoH] Previous DNS-over-HTTPS settings restored." : "[DoH] Some DNS-over-HTTPS settings could not be restored yet — see the lines above.");
            return ok;
        }
    }
}
