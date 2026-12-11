using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WinForge
{
    internal enum AppGroup
    {
        Browsers = 0,
        Developer = 1,
        Utilities = 2,
        Media = 3,
        Productivity = 4,
        Communication = 5,
        GamingRuntimes = 6
    }

    internal enum PkgManager { Winget = 0, Chocolatey = 1 }

    internal sealed class WingetAppItem
    {
        public string Id;          // WinGet package identifier
        public string ChocoId;     // Chocolatey package id ("" = not available on Chocolatey)
        public string Source;      // "winget" or "msstore"
        public string Name;
        public AppGroup Group;
        public string TagEn, TagTr, TagZh;
        public bool Selected;
        public bool IsInstalled;

        public WingetAppItem(string id, string choco, string name, AppGroup group, string tagEn, string tagTr, string tagZh)
        {
            Id = id; ChocoId = choco ?? ""; Name = name; Group = group;
            TagEn = tagEn; TagTr = tagTr; TagZh = tagZh;
            Source = Regex.IsMatch(id, "^[0-9A-Z]{12}$") ? "msstore" : "winget";
        }

        public string GetTag(string lang) { return Loc.T(lang, TagEn, TagTr, TagZh); }
        public bool SupportedBy(PkgManager m) { return m == PkgManager.Winget || !string.IsNullOrEmpty(ChocoId); }
        public string IdFor(PkgManager m) { return m == PkgManager.Winget ? Id : ChocoId; }
    }

    internal static class WingetEngine
    {
        // WinGet result codes treated as success.
        internal const uint WG_NO_APPLICABLE_UPGRADE = 0x8A15002B;
        internal const uint WG_ALREADY_INSTALLED = 0x8A150061;
        internal const uint WG_REBOOT_TO_FINISH = 0x8A150109;
        internal const uint WG_REBOOT_INITIATED = 0x8A15010A;
        internal const uint WG_NO_PACKAGE_FOUND = 0x8A150014;

        private static Version _wingetVersion;

        public static string GetGroupName(AppGroup g, string lang)
        {
            if (g == AppGroup.Browsers) return Loc.T(lang, "Browsers", "Tarayıcılar", "浏览器");
            if (g == AppGroup.Developer) return Loc.T(lang, "Developer Tools", "Geliştirici Araçları", "开发工具");
            if (g == AppGroup.Utilities) return Loc.T(lang, "System Utilities", "Sistem Araçları", "系统工具");
            if (g == AppGroup.Media) return Loc.T(lang, "Media & Creative", "Medya ve Tasarım", "影音与创作");
            if (g == AppGroup.Productivity) return Loc.T(lang, "Productivity & Docs", "Üretkenlik ve Ofis", "办公与文档");
            if (g == AppGroup.Communication) return Loc.T(lang, "Chat, Security & VPN", "İletişim, Güvenlik ve VPN", "通讯、安全与网络");
            return Loc.T(lang, "Gaming & Runtimes", "Oyun ve Çalışma Ortamları", "游戏与运行库");
        }

        private static void A(List<WingetAppItem> l, string id, string choco, string name, AppGroup g, string en, string tr, string zh)
        {
            l.Add(new WingetAppItem(id, choco, name, g, en, tr, zh));
        }

        /// <summary>Every WinGet id and Chocolatey id here is checked by the test suite against the live repositories.</summary>
        public static List<WingetAppItem> BuildVerifiedCatalog()
        {
            List<WingetAppItem> l = new List<WingetAppItem>();
            AppGroup B = AppGroup.Browsers, D = AppGroup.Developer, U = AppGroup.Utilities, M = AppGroup.Media,
                     P = AppGroup.Productivity, C = AppGroup.Communication, G = AppGroup.GamingRuntimes;

            // ---- Browsers ----
            A(l, "Google.Chrome", "googlechrome", "Google Chrome", B, "Fast web browser", "Hızlı web tarayıcı", "主流高速浏览器");
            A(l, "Mozilla.Firefox", "firefox", "Mozilla Firefox", B, "Open-source browser", "Açık kaynak tarayıcı", "开源浏览器");
            A(l, "Brave.Brave", "brave", "Brave", B, "Built-in ad blocking", "Dahili reklam engelleme", "内置广告拦截");
            A(l, "Zen-Team.Zen-Browser", "", "Zen Browser", B, "Modern Firefox fork", "Modern Firefox tabanlı", "现代 Firefox 分支");
            A(l, "LibreWolf.LibreWolf", "librewolf", "LibreWolf", B, "Hardened Firefox", "Güçlendirilmiş Firefox", "加固版 Firefox");
            A(l, "Vivaldi.Vivaldi", "vivaldi", "Vivaldi", B, "Power-user browser", "Gelişmiş özelleştirme", "高度可定制浏览器");
            A(l, "Opera.OperaGX", "opera-gx", "Opera GX", B, "Gaming browser", "Oyuncu tarayıcısı", "游戏浏览器");
            A(l, "Waterfox.Waterfox", "waterfox", "Waterfox", B, "Privacy Firefox fork", "Gizlilik odaklı Firefox", "隐私 Firefox 分支");
            A(l, "Hibbiki.Chromium", "chromium", "Chromium", B, "Open-source Chrome base", "Açık kaynak Chrome tabanı", "开源 Chrome 内核");
            A(l, "eloston.ungoogled-chromium", "ungoogled-chromium", "Ungoogled Chromium", B, "Chromium without Google", "Google'sız Chromium", "去 Google 版 Chromium");
            A(l, "TorProject.TorBrowser", "tor-browser", "Tor Browser", B, "Anonymous browsing", "Anonim gezinme", "匿名浏览");

            // ---- Developer tools ----
            A(l, "Microsoft.VisualStudioCode", "vscode", "VS Code", D, "Code editor", "Kod editörü", "代码编辑器");
            A(l, "VSCodium.VSCodium", "vscodium", "VSCodium", D, "VS Code without telemetry", "Telemetrisiz VS Code", "无遥测 VS Code");
            A(l, "Microsoft.VisualStudio.2022.Community", "visualstudio2022community", "Visual Studio 2022 Community", D, "Full IDE", "Tam IDE", "完整 IDE");
            A(l, "Git.Git", "git", "Git", D, "Version control", "Sürüm kontrol", "版本控制");
            A(l, "GitHub.GitHubDesktop", "github-desktop", "GitHub Desktop", D, "Visual Git client", "Görsel Git istemcisi", "图形化 Git 客户端");
            A(l, "GitHub.cli", "gh", "GitHub CLI", D, "GitHub from the terminal", "Terminalden GitHub", "GitHub 命令行");
            A(l, "OpenJS.NodeJS.LTS", "nodejs-lts", "Node.js LTS", D, "JavaScript runtime", "JavaScript çalışma ortamı", "JS 运行时");
            A(l, "Python.Python.3.13", "python313", "Python 3.13", D, "Python interpreter", "Python yorumlayıcı", "Python 解释器");
            A(l, "GoLang.Go", "golang", "Go", D, "Go language", "Go dili", "Go 语言");
            A(l, "Rustlang.Rustup", "rustup.install", "Rust (rustup)", D, "Rust toolchain", "Rust araç zinciri", "Rust 工具链");
            A(l, "Microsoft.DotNet.SDK.9", "dotnet-9.0-sdk", ".NET 9 SDK", D, ".NET development", ".NET geliştirme", ".NET 开发");
            A(l, "Microsoft.WindowsTerminal", "microsoft-windows-terminal", "Windows Terminal", D, "Modern terminal", "Modern terminal", "现代终端");
            A(l, "Microsoft.PowerShell", "powershell-core", "PowerShell 7", D, "Modern shell", "Modern kabuk", "现代 Shell");
            A(l, "Notepad++.Notepad++", "notepadplusplus", "Notepad++", D, "Fast text editor", "Hızlı metin editörü", "文本编辑器");
            A(l, "SublimeHQ.SublimeText.4", "sublimetext4", "Sublime Text 4", D, "Fast editor", "Hızlı editör", "极速编辑器");
            A(l, "Neovim.Neovim", "neovim", "Neovim", D, "Modal editor", "Modlu editör", "模态编辑器");
            A(l, "JetBrains.Toolbox", "jetbrainstoolbox", "JetBrains Toolbox", D, "IDE manager", "IDE yöneticisi", "IDE 管理器");
            A(l, "Docker.DockerDesktop", "docker-desktop", "Docker Desktop", D, "Containers", "Konteynerler", "容器平台");
            A(l, "Postman.Postman", "postman", "Postman", D, "API client", "API istemcisi", "API 调试");
            A(l, "Kitware.CMake", "cmake", "CMake", D, "Build system", "Derleme sistemi", "构建系统");
            A(l, "DBBrowserForSQLite.DBBrowserForSQLite", "sqlitebrowser", "DB Browser for SQLite", D, "SQLite editor", "SQLite editörü", "SQLite 管理");
            A(l, "WinSCP.WinSCP", "winscp", "WinSCP", D, "SFTP / FTP client", "SFTP / FTP istemcisi", "SFTP/FTP 客户端");
            A(l, "PuTTY.PuTTY", "putty", "PuTTY", D, "SSH client", "SSH istemcisi", "SSH 客户端");
            A(l, "WiresharkFoundation.Wireshark", "wireshark", "Wireshark", D, "Network analyzer", "Ağ analizcisi", "网络抓包分析");
            A(l, "Oracle.VirtualBox", "virtualbox", "VirtualBox", D, "Virtual machines", "Sanal makineler", "虚拟机");

            // ---- System utilities ----
            A(l, "7zip.7zip", "7zip", "7-Zip", U, "Archive manager", "Arşiv yöneticisi", "压缩工具");
            A(l, "M2Team.NanaZip", "nanazip", "NanaZip", U, "Modern 7-Zip fork", "Modern 7-Zip", "现代 7-Zip 分支");
            A(l, "RARLab.WinRAR", "winrar", "WinRAR", U, "RAR archiver", "RAR arşivleyici", "RAR 压缩");
            A(l, "voidtools.Everything", "everything", "Everything", U, "Instant file search", "Anında dosya arama", "秒搜文件");
            A(l, "Microsoft.PowerToys", "powertoys", "PowerToys", U, "Windows power tools", "Windows güç araçları", "微软效率工具集");
            A(l, "ShareX.ShareX", "sharex", "ShareX", U, "Screenshots & recording", "Ekran görüntüsü ve kayıt", "截图录屏");
            A(l, "Flameshot.Flameshot", "flameshot", "Flameshot", U, "Annotated screenshots", "Notlu ekran görüntüsü", "截图标注");
            A(l, "Greenshot.Greenshot", "greenshot", "Greenshot", U, "Lightweight capture", "Hafif ekran yakalama", "轻量截图");
            A(l, "AntibodySoftware.WizTree", "wiztree", "WizTree", U, "Disk space analyzer", "Disk alanı analizi", "磁盘空间分析");
            A(l, "Rufus.Rufus", "rufus", "Rufus", U, "Bootable USB creator", "Önyüklenebilir USB", "启动 U 盘制作");
            A(l, "Ventoy.Ventoy", "ventoy", "Ventoy", U, "Multi-ISO USB", "Çoklu ISO USB", "多 ISO 启动盘");
            A(l, "Balena.Etcher", "etcher", "balenaEtcher", U, "Flash images to USB/SD", "USB/SD'ye imaj yaz", "镜像烧录");
            A(l, "REALiX.HWiNFO", "hwinfo", "HWiNFO", U, "Hardware sensors", "Donanım sensörleri", "硬件监测");
            A(l, "CPUID.CPU-Z", "cpu-z", "CPU-Z", U, "CPU & RAM details", "İşlemci ve RAM bilgisi", "CPU/内存信息");
            A(l, "TechPowerUp.GPU-Z", "gpu-z", "GPU-Z", U, "GPU details", "Ekran kartı bilgisi", "显卡信息");
            A(l, "CPUID.HWMonitor", "hwmonitor", "HWMonitor", U, "Temps & voltages", "Sıcaklık ve voltaj", "温度电压监控");
            A(l, "CrystalDewWorld.CrystalDiskInfo", "crystaldiskinfo", "CrystalDiskInfo", U, "Drive health (S.M.A.R.T.)", "Disk sağlığı (S.M.A.R.T.)", "硬盘健康");
            A(l, "CrystalDewWorld.CrystalDiskMark", "crystaldiskmark", "CrystalDiskMark", U, "Drive benchmark", "Disk hız testi", "硬盘测速");
            A(l, "Guru3D.Afterburner", "msiafterburner", "MSI Afterburner", U, "GPU tuning & overlay", "GPU ayarı ve katman", "显卡超频监控");
            A(l, "BleachBit.BleachBit", "bleachbit", "BleachBit", U, "Open-source cleaner", "Açık kaynak temizleyici", "开源清理工具");
            A(l, "Klocman.BulkCrapUninstaller", "bulk-crap-uninstaller", "Bulk Crap Uninstaller", U, "Mass uninstaller", "Toplu kaldırıcı", "批量卸载");
            A(l, "RevoUninstaller.RevoUninstaller", "revo-uninstaller", "Revo Uninstaller", U, "Deep uninstaller", "Derin kaldırıcı", "深度卸载");
            A(l, "Microsoft.Sysinternals.Autoruns", "autoruns", "Autoruns", U, "Startup manager", "Başlangıç yöneticisi", "启动项管理");
            A(l, "Microsoft.Sysinternals.ProcessExplorer", "procexp", "Process Explorer", U, "Advanced task manager", "Gelişmiş görev yöneticisi", "高级任务管理器");
            A(l, "OO-Software.ShutUp10", "shutup10", "O&O ShutUp10++", U, "Privacy settings tool", "Gizlilik ayarları aracı", "隐私设置工具");
            A(l, "AutoHotkey.AutoHotkey", "autohotkey", "AutoHotkey", U, "Automation scripts", "Otomasyon betikleri", "自动化脚本");
            A(l, "Malwarebytes.Malwarebytes", "malwarebytes", "Malwarebytes", U, "Malware scanner", "Zararlı yazılım tarayıcı", "恶意软件扫描");
            A(l, "TeamViewer.TeamViewer", "teamviewer", "TeamViewer", U, "Remote support", "Uzaktan destek", "远程协助");
            A(l, "AnyDesk.AnyDesk", "anydesk", "AnyDesk", U, "Remote desktop", "Uzak masaüstü", "远程桌面");

            // ---- Media & creative ----
            A(l, "VideoLAN.VLC", "vlc", "VLC", M, "Plays everything", "Her şeyi oynatır", "全能播放器");
            A(l, "clsid2.mpc-hc", "mpc-hc-clsid2", "MPC-HC", M, "Lightweight player", "Hafif oynatıcı", "轻量播放器");
            A(l, "Daum.PotPlayer", "potplayer", "PotPlayer", M, "Feature-rich player", "Zengin özellikli oynatıcı", "功能丰富播放器");
            A(l, "OBSProject.OBSStudio", "obs-studio", "OBS Studio", M, "Recording & streaming", "Kayıt ve yayın", "录屏直播");
            A(l, "GIMP.GIMP.3", "gimp", "GIMP 3", M, "Image editor", "Görsel düzenleyici", "图像编辑");
            A(l, "dotPDN.PaintDotNet", "paint.net", "Paint.NET", M, "Simple image editor", "Basit görsel düzenleyici", "简易图像编辑");
            A(l, "KDE.Krita", "krita", "Krita", M, "Digital painting", "Dijital çizim", "数字绘画");
            A(l, "Inkscape.Inkscape", "inkscape", "Inkscape", M, "Vector graphics", "Vektör grafik", "矢量图形");
            A(l, "BlenderFoundation.Blender", "blender", "Blender", M, "3D creation suite", "3B tasarım", "三维创作");
            A(l, "IrfanSkiljan.IrfanView", "irfanview", "IrfanView", M, "Fast image viewer", "Hızlı resim görüntüleyici", "看图工具");
            A(l, "Audacity.Audacity", "audacity", "Audacity", M, "Audio editor", "Ses düzenleyici", "音频编辑");
            A(l, "PeterPawlowski.foobar2000", "foobar2000", "foobar2000", M, "Audio player", "Müzik çalar", "音乐播放器");
            A(l, "HandBrake.HandBrake", "handbrake", "HandBrake", M, "Video converter", "Video dönüştürücü", "视频转码");
            A(l, "KDE.Kdenlive", "kdenlive", "Kdenlive", M, "Video editor", "Video düzenleyici", "视频剪辑");
            A(l, "Meltytech.Shotcut", "shotcut", "Shotcut", M, "Video editor", "Video düzenleyici", "视频剪辑");
            A(l, "Gyan.FFmpeg", "ffmpeg", "FFmpeg", M, "Media toolkit (CLI)", "Medya araç seti (CLI)", "音视频命令行工具");
            A(l, "yt-dlp.yt-dlp", "yt-dlp", "yt-dlp", M, "Video downloader (CLI)", "Video indirici (CLI)", "视频下载（命令行）");
            A(l, "Spotify.Spotify", "spotify", "Spotify", M, "Music streaming", "Müzik akışı", "音乐流媒体");

            // ---- Productivity & documents ----
            A(l, "TheDocumentFoundation.LibreOffice", "libreoffice-fresh", "LibreOffice", P, "Office suite", "Ofis paketi", "办公套件");
            A(l, "ONLYOFFICE.DesktopEditors", "onlyoffice", "ONLYOFFICE", P, "MS Office-compatible", "MS Office uyumlu", "兼容 MS Office");
            A(l, "SumatraPDF.SumatraPDF", "sumatrapdf", "SumatraPDF", P, "Fast PDF reader", "Hızlı PDF okuyucu", "极速 PDF 阅读");
            A(l, "Adobe.Acrobat.Reader.64-bit", "adobereader", "Adobe Acrobat Reader", P, "PDF reader", "PDF okuyucu", "PDF 阅读器");
            A(l, "geeksoftwareGmbH.PDF24Creator", "pdf24", "PDF24 Creator", P, "PDF toolbox", "PDF araç kutusu", "PDF 工具箱");
            A(l, "Obsidian.Obsidian", "obsidian", "Obsidian", P, "Markdown notes", "Markdown notlar", "Markdown 笔记");
            A(l, "Notion.Notion", "notion", "Notion", P, "Notes & workspace", "Not ve çalışma alanı", "笔记与协作");
            A(l, "Joplin.Joplin", "joplin", "Joplin", P, "Open-source notes", "Açık kaynak notlar", "开源笔记");
            A(l, "Logseq.Logseq", "logseq", "Logseq", P, "Outliner notes", "Anahat notları", "大纲笔记");
            A(l, "DigitalScholar.Zotero", "zotero", "Zotero", P, "Reference manager", "Kaynakça yöneticisi", "文献管理");
            A(l, "calibre.calibre", "calibre", "calibre", P, "E-book manager", "E-kitap yöneticisi", "电子书管理");
            A(l, "Mozilla.Thunderbird", "thunderbird", "Thunderbird", P, "Email client", "E-posta istemcisi", "邮件客户端");

            // ---- Chat, security & VPN ----
            A(l, "Discord.Discord", "discord", "Discord", C, "Voice & community", "Sesli sohbet", "语音社区");
            A(l, "Telegram.TelegramDesktop", "telegram", "Telegram", C, "Cloud messaging", "Bulut mesajlaşma", "即时通讯");
            A(l, "9NKSQGP7F2NH", "", "WhatsApp", C, "Messaging (Store)", "Mesajlaşma (Store)", "即时通讯（商店）");
            A(l, "OpenWhisperSystems.Signal", "signal", "Signal", C, "Private messaging", "Gizli mesajlaşma", "私密通讯");
            A(l, "SlackTechnologies.Slack", "slack", "Slack", C, "Team chat", "Ekip sohbeti", "团队沟通");
            A(l, "Element.Element", "element-desktop", "Element", C, "Matrix chat", "Matrix sohbet", "Matrix 聊天");
            A(l, "Zoom.Zoom", "zoom", "Zoom", C, "Video meetings", "Video toplantı", "视频会议");
            A(l, "Bitwarden.Bitwarden", "bitwarden", "Bitwarden", C, "Password manager", "Şifre yöneticisi", "密码管理");
            A(l, "KeePassXCTeam.KeePassXC", "keepassxc", "KeePassXC", C, "Offline password vault", "Çevrimdışı şifre kasası", "离线密码库");
            A(l, "Proton.ProtonVPN", "protonvpn", "Proton VPN", C, "Privacy VPN", "Gizlilik VPN'i", "隐私 VPN");
            A(l, "MullvadVPN.MullvadVPN", "mullvad-app", "Mullvad VPN", C, "Anonymous VPN", "Anonim VPN", "匿名 VPN");
            A(l, "WireGuard.WireGuard", "wireguard", "WireGuard", C, "Fast VPN tunnel", "Hızlı VPN tüneli", "高速 VPN 隧道");
            A(l, "OpenVPNTechnologies.OpenVPN", "openvpn", "OpenVPN", C, "Classic VPN client", "Klasik VPN istemcisi", "经典 VPN 客户端");
            A(l, "Tailscale.Tailscale", "tailscale", "Tailscale", C, "Private mesh network", "Özel ağ (mesh)", "私有组网");

            // ---- Gaming & runtimes ----
            A(l, "Valve.Steam", "steam", "Steam", G, "PC game store", "PC oyun mağazası", "PC 游戏平台");
            A(l, "EpicGames.EpicGamesLauncher", "epicgameslauncher", "Epic Games Launcher", G, "Game store", "Oyun mağazası", "游戏平台");
            A(l, "GOG.Galaxy", "goggalaxy", "GOG Galaxy", G, "DRM-free games", "DRM'siz oyunlar", "无 DRM 游戏");
            A(l, "ElectronicArts.EADesktop", "ea-app", "EA app", G, "EA games", "EA oyunları", "EA 游戏");
            A(l, "Ubisoft.Connect", "ubisoft-connect", "Ubisoft Connect", G, "Ubisoft games", "Ubisoft oyunları", "育碧游戏");
            A(l, "Playnite.Playnite", "playnite", "Playnite", G, "Unified game library", "Birleşik oyun kütüphanesi", "统一游戏库");
            A(l, "PrismLauncher.PrismLauncher", "prismlauncher", "Prism Launcher", G, "Minecraft launcher", "Minecraft başlatıcı", "Minecraft 启动器");
            A(l, "Microsoft.VCRedist.2015+.x64", "vcredist140", "VC++ 2015-2022 x64", G, "Required by most games", "Çoğu oyun için gerekli", "游戏常用运行库");
            A(l, "Microsoft.VCRedist.2015+.x86", "", "VC++ 2015-2022 x86", G, "32-bit apps runtime", "32-bit uygulama kütüphanesi", "32 位运行库");
            A(l, "Microsoft.DotNet.DesktopRuntime.8", "dotnet-8.0-desktopruntime", ".NET 8 Desktop Runtime", G, "Runtime for .NET apps", ".NET uygulamaları için", ".NET 应用运行时");
            A(l, "Microsoft.DirectX", "directx", "DirectX End-User Runtime", G, "Legacy DirectX 9-11 files", "Eski DirectX 9-11 dosyaları", "旧版 DirectX 组件");
            A(l, "EclipseAdoptium.Temurin.21.JRE", "temurin21jre", "Java 21 (Temurin JRE)", G, "Java runtime", "Java çalışma ortamı", "Java 运行时");
            A(l, "qBittorrent.qBittorrent", "qbittorrent", "qBittorrent", G, "Open-source torrent", "Açık kaynak torrent", "开源 BT 下载");
            return l;
        }

        // ==================== WINGET ====================

        public static string WingetAliasPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"); }
        }

        /// <summary>Fast check (no process start): the App Installer execution alias exists.</summary>
        public static bool IsWingetAvailableQuick()
        {
            try
            {
                if (File.Exists(WingetAliasPath)) return true;
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in path.Split(';'))
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    try { if (File.Exists(Path.Combine(dir.Trim(), "winget.exe"))) return true; } catch { }
                }
            }
            catch { }
            return false;
        }

        public static bool IsWingetAvailable(out string versionText)
        {
            versionText = "";
            if (!IsWingetAvailableQuick()) return false;
            try
            {
                StringBuilder sb = new StringBuilder();
                int rc = WinNative.RunProcessStreaming("winget.exe", "--version", delegate(string line) { sb.Append(line); }, null, 30000);
                versionText = sb.ToString().Trim();
                Version v;
                if (TryParseVersion(versionText, out v)) _wingetVersion = v;
                return rc == 0 && !string.IsNullOrEmpty(versionText);
            }
            catch (Exception ex) { Log.Error("winget version", ex); return false; }
        }

        internal static bool TryParseVersion(string text, out Version v)
        {
            v = null;
            Match m = Regex.Match(text ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return false;
            v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
            return true;
        }

        internal static string CommonArgs(bool agreements)
        {
            string a = " --accept-source-agreements";
            if (agreements) a += " --accept-package-agreements";
            if (_wingetVersion == null || _wingetVersion >= new Version(1, 4)) a += " --disable-interactivity";
            return a;
        }

        internal static bool IsWingetSuccess(int rc)
        {
            uint u = unchecked((uint)rc);
            return rc == 0 || u == WG_NO_APPLICABLE_UPGRADE || u == WG_ALREADY_INSTALLED || u == WG_REBOOT_TO_FINISH || u == WG_REBOOT_INITIATED;
        }

        /// <summary>Exact installed package ids via 'winget export' (no truncated columns); falls back to 'winget list'.</summary>
        private static HashSet<string> WingetInstalledIds(Func<bool> isCancelled)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string tmp = Path.Combine(Path.GetTempPath(), "winforge-export-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                WinNative.RunProcessStreaming("winget.exe", "export -o \"" + tmp + "\"" + CommonArgs(false), null, isCancelled, 180000);
                if (File.Exists(tmp))
                    foreach (Match m in Regex.Matches(File.ReadAllText(tmp), "\"PackageIdentifier\"\\s*:\\s*\"([^\"]+)\""))
                        ids.Add(m.Groups[1].Value);
            }
            catch (Exception ex) { Log.Error("winget export", ex); }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            if (ids.Count > 0) return ids;

            StringBuilder sb = new StringBuilder();
            WinNative.RunProcessStreaming("winget.exe", "list" + CommonArgs(false), delegate(string line) { sb.AppendLine(line); }, isCancelled, 180000);
            foreach (string line in sb.ToString().Split('\n'))
                foreach (string tok in Regex.Split(line, @"\s+"))
                {
                    string t = tok.Trim().TrimEnd('…');
                    if (t.Length > 2) ids.Add(t);
                }
            return ids;
        }

        // ==================== CHOCOLATEY ====================

        public static string ChocoExe
        {
            get
            {
                string root = Environment.GetEnvironmentVariable("ChocolateyInstall");
                if (string.IsNullOrEmpty(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey");
                return Path.Combine(root, @"bin\choco.exe");
            }
        }

        public static bool IsChocoAvailableQuick() { return File.Exists(ChocoExe); }

        public static bool IsChocoAvailable(out string versionText)
        {
            versionText = "";
            if (!File.Exists(ChocoExe)) return false;
            StringBuilder sb = new StringBuilder();
            int rc = WinNative.RunProcessStreaming(ChocoExe, "--version", delegate(string l) { sb.Append(l); }, null, 30000);
            versionText = sb.ToString().Trim();
            return rc == 0 && versionText.Length > 0;
        }

        private static HashSet<string> ChocoInstalledIds(Func<bool> isCancelled)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string ver;
            if (!IsChocoAvailable(out ver)) return ids;
            Version v;
            bool v1 = TryParseVersion(ver, out v) && v.Major < 2;
            StringBuilder sb = new StringBuilder();
            WinNative.RunProcessStreaming(ChocoExe, "list --limit-output" + (v1 ? " --local-only" : ""), delegate(string l) { sb.AppendLine(l); }, isCancelled, 180000);
            foreach (string line in sb.ToString().Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int bar = line.IndexOf('|');
                if (bar > 0) ids.Add(line.Substring(0, bar).Trim());
            }
            return ids;
        }

        internal static bool IsChocoSuccess(int rc) { return rc == 0 || rc == 1641 || rc == 3010; }

        /// <summary>Installs Chocolatey with the official install script from community.chocolatey.org (admin required).</summary>
        public static bool InstallChocolatey(Action<string> log, Func<bool> isCancelled)
        {
            if (File.Exists(ChocoExe)) { if (log != null) log("[Choco] Chocolatey is already installed."); return true; }
            if (log != null) log("[Choco] Installing Chocolatey from https://community.chocolatey.org/install.ps1 ...");
            int rc = WinNative.RunPowerShellEncoded(
                "Set-ExecutionPolicy Bypass -Scope Process -Force; [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072; " +
                "Invoke-Expression ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1'))", log, isCancelled, 900000);
            bool ok = File.Exists(ChocoExe);
            if (log != null) log(ok ? "[Choco] Chocolatey installed." : "[Choco] Installation failed (exit " + rc + ").");
            return ok;
        }

        // ==================== COMMON OPERATIONS ====================

        public static int DetectInstalledApps(List<WingetAppItem> catalog, Func<bool> isCancelled)
        {
            return DetectInstalledApps(catalog, PkgManager.Winget, isCancelled);
        }

        public static int DetectInstalledApps(List<WingetAppItem> catalog, PkgManager mgr, Func<bool> isCancelled)
        {
            int found = 0;
            try
            {
                HashSet<string> ids = mgr == PkgManager.Winget ? WingetInstalledIds(isCancelled) : ChocoInstalledIds(isCancelled);
                foreach (WingetAppItem app in catalog)
                {
                    string id = app.IdFor(mgr);
                    app.IsInstalled = !string.IsNullOrEmpty(id) && ids.Contains(id);
                    if (app.IsInstalled) found++;
                }
            }
            catch (Exception ex) { Log.Error("detect apps", ex); }
            return found;
        }

        internal static string BuildWingetArgs(string verb, WingetAppItem app)
        {
            string args = verb + " --id \"" + app.Id + "\" --exact --source " + app.Source + " --silent";
            if (verb == "uninstall") args += " --all-versions";
            return args + CommonArgs(verb != "uninstall");
        }

        private static int RunOne(PkgManager mgr, string verb, WingetAppItem app, Action<string> onLog, Func<bool> isCancelled)
        {
            if (mgr == PkgManager.Winget)
            {
                int rc = WinNative.RunProcessStreaming("winget.exe", BuildWingetArgs(verb, app), onLog, isCancelled, 3600000);
                if (verb == "uninstall" && !IsWingetSuccess(rc) && rc != WinNative.ExitCancelled && unchecked((uint)rc) != WG_NO_PACKAGE_FOUND)
                {
                    // Older WinGet has no --all-versions; ARP-only entries may also not match the source.
                    rc = WinNative.RunProcessStreaming("winget.exe", "uninstall --id \"" + app.Id + "\" --exact --silent" + CommonArgs(false), onLog, isCancelled, 3600000);
                }
                return rc;
            }
            return WinNative.RunProcessStreaming(ChocoExe, verb + " " + app.ChocoId + " -y --no-progress", onLog, isCancelled, 3600000);
        }

        public static void InstallSelected(List<WingetAppItem> selected, Action<string> onLog, Action<int, int, string> onProgress, Func<bool> isCancelled, out int succeeded, out int failed)
        {
            RunBatch(PkgManager.Winget, "install", selected, onLog, onProgress, isCancelled, out succeeded, out failed);
        }

        /// <summary>verb = install | uninstall | upgrade.</summary>
        public static void RunBatch(PkgManager mgr, string verb, List<WingetAppItem> selected, Action<string> onLog, Action<int, int, string> onProgress, Func<bool> isCancelled, out int succeeded, out int failed)
        {
            succeeded = 0; failed = 0;
            if (mgr == PkgManager.Winget) { string v; IsWingetAvailable(out v); }
            for (int i = 0; i < selected.Count; i++)
            {
                if (isCancelled != null && isCancelled()) break;
                WingetAppItem app = selected[i];
                if (onProgress != null) onProgress(i, selected.Count, app.Name);
                if (!app.SupportedBy(mgr))
                {
                    failed++;
                    if (onLog != null) onLog("[SKIP] " + app.Name + " is not on Chocolatey — switch to WinGet for this app.");
                    continue;
                }
                if (onLog != null) onLog(string.Format("=== [{0}/{1}] {2} {3} ({4}) ===", i + 1, selected.Count, verb, app.Name, app.IdFor(mgr)));
                int rc = RunOne(mgr, verb, app, onLog, isCancelled);
                bool ok = mgr == PkgManager.Winget ? IsWingetSuccess(rc) : IsChocoSuccess(rc);
                if (!ok && verb == "uninstall" && mgr == PkgManager.Winget && unchecked((uint)rc) == WG_NO_PACKAGE_FOUND)
                {
                    ok = true;
                    if (onLog != null) onLog("[INFO] " + app.Name + " is not installed.");
                }
                if (ok)
                {
                    succeeded++;
                    app.IsInstalled = verb != "uninstall";
                    app.Selected = false;
                    if (onLog != null) onLog("[OK] " + app.Name);
                }
                else
                {
                    failed++;
                    if (onLog != null) onLog("[FAILED] " + app.Name + " (exit code " + rc + " / 0x" + unchecked((uint)rc).ToString("X8") + ")");
                }
            }
            if (onProgress != null) onProgress(selected.Count, selected.Count, "");
        }

        public static int UpgradeAllApps(Action<string> onLog, Func<bool> isCancelled)
        {
            return UpgradeAllApps(PkgManager.Winget, onLog, isCancelled);
        }

        public static int UpgradeAllApps(PkgManager mgr, Action<string> onLog, Func<bool> isCancelled)
        {
            int rc;
            if (mgr == PkgManager.Winget)
            {
                string v; IsWingetAvailable(out v);
                if (onLog != null) onLog("=== winget upgrade --all ===");
                rc = WinNative.RunProcessStreaming("winget.exe", "upgrade --all --silent --include-unknown" + CommonArgs(true), onLog, isCancelled, 7200000);
            }
            else
            {
                if (onLog != null) onLog("=== choco upgrade all ===");
                rc = WinNative.RunProcessStreaming(ChocoExe, "upgrade all -y --no-progress", onLog, isCancelled, 7200000);
            }
            if (onLog != null) onLog("=== Upgrade finished (exit code " + rc + ") ===");
            return rc;
        }

        /// <summary>Installs/repairs WinGet the official way (Microsoft.WinGet.Client module, Repair-WinGetPackageManager). Admin required.</summary>
        public static bool BootstrapWinget(Action<string> log, Func<bool> isCancelled)
        {
            if (log != null) log("[WinGet] Installing NuGet provider + Microsoft.WinGet.Client, then Repair-WinGetPackageManager -AllUsers ...");
            WinNative.RunPowerShellEncoded(
                "[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072; " +
                "Install-PackageProvider -Name NuGet -MinimumVersion 2.8.5.201 -Force -Scope AllUsers | Out-Null; " +
                "Set-PSRepository -Name PSGallery -InstallationPolicy Trusted -ErrorAction SilentlyContinue; " +
                "Install-Module -Name Microsoft.WinGet.Client -Force -Repository PSGallery -Scope AllUsers -AllowClobber | Out-Null; " +
                "Import-Module Microsoft.WinGet.Client -Force; " +
                "Repair-WinGetPackageManager -AllUsers -Force -Latest; " +
                "Write-Output ('winget: ' + (Get-Command winget.exe -ErrorAction SilentlyContinue).Source)", log, isCancelled, 1800000);
            string ver;
            bool ok = IsWingetAvailable(out ver);
            if (log != null) log(ok ? "[WinGet] Ready: " + ver : "[WinGet] WinGet is still unavailable. On LTSC/Server install 'App Installer' manually.");
            return ok;
        }
    }
}
