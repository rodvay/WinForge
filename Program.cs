using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("WinForge — Complete Reversible Windows Utility")]
[assembly: AssemblyDescription("Lightweight, zero-dependency, fully reversible Windows 10/11 utility: WinGet + Chocolatey app installer, 70 tweaks with exact-original backup, debloat, Windows Update modes, DNS, features, repairs and CLI automation (EN/TR/zh-CN).")]
[assembly: AssemblyProduct("WinForge")]
[assembly: AssemblyVersion("3.1.0.0")]
[assembly: AssemblyFileVersion("3.1.0.0")]

namespace WinForge
{
    internal sealed class LaunchConfig
    {
        public bool DemoMode;
        public string ForceLang;
        public int InitialTab;

        // Command-line automation (no window)
        public string ApplyProfile;
        public string Preset;            // "desktop" | "laptop"
        public bool RevertAll;
        public bool NoRestorePoint;
        public bool ShowHelp;
        public string LogFile;
        public string Error;

        public bool IsHeadless { get { return ShowHelp || Error != null || !string.IsNullOrEmpty(ApplyProfile) || !string.IsNullOrEmpty(Preset) || RevertAll; } }

        public static LaunchConfig Parse(string[] args)
        {
            LaunchConfig cfg = new LaunchConfig();
            if (args == null) return cfg;
            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim().ToLowerInvariant();
                bool hasNext = i + 1 < args.Length;
                if (a == "--demo") cfg.DemoMode = true;
                else if (a == "--lang" && hasNext)
                {
                    string l = (args[++i] ?? "").Trim().ToLowerInvariant();
                    if (l == "tr" || l == "en" || l == "zh") cfg.ForceLang = l;
                }
                else if (a == "--tab" && hasNext)
                {
                    int t;
                    if (int.TryParse(args[++i], out t) && t >= 0 && t <= 6) cfg.InitialTab = t;
                }
                else if (a == "--apply-profile" && hasNext) cfg.ApplyProfile = args[++i];
                else if (a == "--preset" && hasNext)
                {
                    string pr = (args[++i] ?? "").Trim().ToLowerInvariant();
                    if (pr == "desktop" || pr == "recommended") cfg.Preset = "desktop";
                    else if (pr == "laptop") cfg.Preset = "laptop";
                    else cfg.Error = "Unknown preset '" + pr + "' (use desktop or laptop).";
                }
                else if (a == "--revert-all") cfg.RevertAll = true;
                else if (a == "--no-restore-point") cfg.NoRestorePoint = true;
                else if (a == "--log" && hasNext) cfg.LogFile = args[++i];
                else if (a == "--help" || a == "-h" || a == "/?" || a == "-?") cfg.ShowHelp = true;
                else cfg.Error = "Unknown or incomplete argument: " + args[i];
            }
            return cfg;
        }
    }

    internal sealed class ClickZone
    {
        public RectangleF Rect;
        public string ActionKey;
        public object Payload;

        public ClickZone(RectangleF r, string key, object payload)
        {
            Rect = r; ActionKey = key; Payload = payload;
        }
    }

    /// <summary>What the MicroWin tab shows and edits.</summary>
    internal sealed class MicroWinState
    {
        public static readonly string[] OptionIds =
        {
            "apps", "legacy", "recall", "onedrive", "sponsored", "bypass", "bitlocker",
            "reserved", "privacy", "account", "winforge", "drivers", "pcdrivers", "cleanup"
        };

        public MicroWinOptions Options = new MicroWinOptions();
        public List<WimImageInfo> Images = new List<WimImageInfo>();
        public string IsoName = "";
        public long IsoBytes;
        public bool Reading;
        public string Error = "";
        public long WorkFreeBytes = -1;
        public bool OutputChosen;
        public string LastOutput = "";
        public long LastOutputBytes;
        private static int _appCount = -1;

        public MicroWinState() { Options.WorkDir = MicroWinEngine.DefaultWorkDir(); }

        public static int AppCount
        {
            get
            {
                if (_appCount < 0)
                {
                    int n = 0;
                    foreach (BloatAppItem b in DebloatEngine.BuildCatalog()) if (b.DefaultSafeBloat) n++;
                    _appCount = n;
                }
                return _appCount;
            }
        }

        public WimImageInfo Selected
        {
            get
            {
                foreach (WimImageInfo i in Images) if (i.Index == Options.ImageIndex) return i;
                return null;
            }
        }

        public bool Get(string id)
        {
            MicroWinOptions o = Options;
            switch (id)
            {
                case "apps": return o.RemoveApps;
                case "legacy": return o.RemoveLegacyComponents;
                case "recall": return o.DisableRecall;
                case "onedrive": return o.NoOneDrive;
                case "sponsored": return o.BlockSponsoredApps;
                case "bypass": return o.BypassRequirements;
                case "bitlocker": return o.DisableAutoEncryption;
                case "reserved": return o.DisableReservedStorage;
                case "privacy": return o.SkipPrivacyQuestions;
                case "account": return o.LocalAccount;
                case "winforge": return o.CopyWinForge;
                case "drivers": return !string.IsNullOrEmpty(o.DriverFolder);
                case "pcdrivers": return o.ExportHostDrivers;
                case "cleanup": return o.CleanupComponents;
            }
            return false;
        }

        /// <summary>Flips an on/off option. "account" and "drivers" are only switched off here; switching them on needs a dialog.</summary>
        public void Toggle(string id)
        {
            MicroWinOptions o = Options;
            switch (id)
            {
                case "apps": o.RemoveApps = !o.RemoveApps; break;
                case "legacy": o.RemoveLegacyComponents = !o.RemoveLegacyComponents; break;
                case "recall": o.DisableRecall = !o.DisableRecall; break;
                case "onedrive": o.NoOneDrive = !o.NoOneDrive; break;
                case "sponsored": o.BlockSponsoredApps = !o.BlockSponsoredApps; break;
                case "bypass": o.BypassRequirements = !o.BypassRequirements; break;
                case "bitlocker": o.DisableAutoEncryption = !o.DisableAutoEncryption; break;
                case "reserved": o.DisableReservedStorage = !o.DisableReservedStorage; break;
                case "privacy": o.SkipPrivacyQuestions = !o.SkipPrivacyQuestions; break;
                case "account": o.LocalAccount = false; break;
                case "winforge": o.CopyWinForge = !o.CopyWinForge; break;
                case "drivers": o.DriverFolder = null; break;
                case "pcdrivers": o.ExportHostDrivers = !o.ExportHostDrivers; break;
                case "cleanup": o.CleanupComponents = !o.CleanupComponents; break;
            }
        }
    }

    internal sealed class ForgeContentPanel : Control
    {
        public static readonly Color ColBg = Color.FromArgb(13, 17, 23);
        public static readonly Color ColCard = Color.FromArgb(22, 27, 34);
        public static readonly Color ColCardHover = Color.FromArgb(28, 35, 45);
        public static readonly Color ColBorder = Color.FromArgb(40, 49, 62);
        public static readonly Color ColBorderHover = Color.FromArgb(64, 78, 98);
        public static readonly Color ColTextPrimary = Color.FromArgb(240, 246, 252);
        public static readonly Color ColTextBody = Color.FromArgb(204, 212, 220);
        public static readonly Color ColTextSecondary = Color.FromArgb(139, 148, 158);
        public static readonly Color ColTextMuted = Color.FromArgb(110, 118, 129);
        public static readonly Color ColSafe = Color.FromArgb(52, 211, 153);
        public static readonly Color ColSafeBg = Color.FromArgb(18, 46, 36);
        public static readonly Color ColSafeBd = Color.FromArgb(36, 122, 92);
        public static readonly Color ColCyan = Color.FromArgb(56, 189, 248);
        public static readonly Color ColCyanBg = Color.FromArgb(18, 40, 56);
        public static readonly Color ColCyanBd = Color.FromArgb(42, 118, 162);
        public static readonly Color ColAmber = Color.FromArgb(251, 191, 36);
        public static readonly Color ColAmberBg = Color.FromArgb(48, 38, 18);
        public static readonly Color ColAmberBd = Color.FromArgb(150, 102, 22);
        public static readonly Color ColDanger = Color.FromArgb(248, 113, 113);
        public static readonly Color ColDangerBg = Color.FromArgb(52, 22, 26);
        public static readonly Color ColDangerHover = Color.FromArgb(74, 28, 34);
        public static readonly Color ColDangerBd = Color.FromArgb(165, 52, 60);
        public static readonly Color ColBtnBg = Color.FromArgb(30, 37, 48);
        public static readonly Color ColBtnHover = Color.FromArgb(44, 54, 68);
        public static readonly Color ColBtnBd = Color.FromArgb(58, 70, 88);
        public static readonly Color ColPrimaryBg = Color.FromArgb(16, 124, 88);
        public static readonly Color ColPrimaryHover = Color.FromArgb(20, 148, 105);
        public static readonly Color ColScrollTrack = Color.FromArgb(18, 23, 30);
        public static readonly Color ColScrollThumb = Color.FromArgb(54, 65, 82);
        public static readonly Color ColScrollThumbHov = Color.FromArgb(80, 96, 118);

        private float _scale = 1.0f;
        private string _lang = "en";
        private int _activeTab;
        private bool _isAdmin;
        private bool _isBusy;
        private string _appSearch = "";
        private int _scrollY;
        private int _contentHeight;
        private string _hoverKey = "";
        private object _hoverPayload;
        private bool _hoverScroll;
        private bool _draggingScroll;
        private int _dragStartY;
        private int _dragStartScroll;

        private readonly List<ClickZone> _zones = new List<ClickZone>();

        public List<WingetAppItem> Apps = new List<WingetAppItem>();
        public List<TweakDefinition> Tweaks = new List<TweakDefinition>();
        public List<BloatAppItem> BloatApps = new List<BloatAppItem>();
        public bool OneDriveInstalled = false;
        public UpdatePolicyState UpdateState = new UpdatePolicyState();
        public List<DnsPreset> DnsPresets = new List<DnsPreset>();
        public LiveDnsStatus DnsStatus = new LiveDnsStatus();
        /// <summary>User preference: encrypt DNS (DoH) when a provider is applied.</summary>
        public bool DohPreference = true;
        public List<WinFeatureItem> WinFeatures = new List<WinFeatureItem>();
        public List<RepairActionItem> Repairs = new List<RepairActionItem>();
        public List<ControlPanelShortcut> Shortcuts = new List<ControlPanelShortcut>();
        public AdvancedStatus AdvStatus = new AdvancedStatus();
        public RegistryScanResult RegScan = new RegistryScanResult();
        public int WingetState = -1;          // -1 checking, 0 missing, 1 available
        public bool WingetOk { get { return WingetState == 1; } }
        public string WingetVersion = "";
        public PkgManager Manager = PkgManager.Winget;
        public bool ChocoOk;
        public bool TweaksReady = true;
        public bool FeaturesReady;
        public string OtherUserWarning = "";
        public MicroWinState MicroWin = new MicroWinState();

        public event Action<string, object> ActionInvoked;

        private Font _fSection;
        private Font _fTitle;
        private Font _fSub;
        private Font _fSmall;
        private Font _fBadge;
        private Font _fBtn;
        private Font _fBig;

        public ForgeContentPanel()
        {
            DoubleBuffered = true;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable,
                true);
            BackColor = ColBg;
            RebuildFonts();
        }

        public void Configure(float scale, string lang, int tab, bool isAdmin, bool isBusy)
        {
            bool tabChanged = (_activeTab != tab);
            _scale = scale;
            _lang = lang ?? "en";
            _activeTab = tab;
            _isAdmin = isAdmin;
            _isBusy = isBusy;
            if (tabChanged) _scrollY = 0;
            RebuildFonts();
            Invalidate();
        }

        public void SetAppSearch(string query)
        {
            _appSearch = (query ?? "").Trim();
            _scrollY = 0;
            Invalidate();
        }

        private float Sf(float v) { return v * _scale; }
        private float PtToPx(float pt) { return pt * (96f / 72f) * _scale; }
        private int ScrollW() { return (int)Math.Round(10f * _scale); }
        private string T(string en, string tr, string zh) { return Loc.T(_lang, en, tr, zh); }

        private void RebuildFonts()
        {
            DisposeFonts();
            string fam = Loc.FontFamily(_lang);
            _fSection = new Font(fam, PtToPx(8.6f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fTitle = new Font(fam, PtToPx(9.4f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fSub = new Font(fam, PtToPx(8.0f), FontStyle.Regular, GraphicsUnit.Pixel);
            _fSmall = new Font("Segoe UI", PtToPx(7.6f), FontStyle.Regular, GraphicsUnit.Pixel);
            _fBadge = new Font(fam, PtToPx(6.9f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fBtn = new Font(fam, PtToPx(8.3f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fBig = new Font(fam, PtToPx(11.5f), FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private void DisposeFonts()
        {
            if (_fSection != null) { _fSection.Dispose(); _fSection = null; }
            if (_fTitle != null) { _fTitle.Dispose(); _fTitle = null; }
            if (_fSub != null) { _fSub.Dispose(); _fSub = null; }
            if (_fSmall != null) { _fSmall.Dispose(); _fSmall = null; }
            if (_fBadge != null) { _fBadge.Dispose(); _fBadge = null; }
            if (_fBtn != null) { _fBtn.Dispose(); _fBtn = null; }
            if (_fBig != null) { _fBig.Dispose(); _fBig = null; }
        }

        private int MaxScroll() { return Math.Max(0, _contentHeight - ClientSize.Height); }

        private void ClampScroll()
        {
            int max = MaxScroll();
            if (_scrollY > max) _scrollY = max;
            if (_scrollY < 0) _scrollY = 0;
        }

        private RectangleF GetScrollThumbRect()
        {
            if (_contentHeight <= ClientSize.Height || ClientSize.Height <= 0) return RectangleF.Empty;
            float trackX = ClientSize.Width - ScrollW();
            float trackH = ClientSize.Height;
            float thumbH = Math.Max(Sf(32f), trackH * ((float)ClientSize.Height / _contentHeight));
            float ratio = (float)_scrollY / Math.Max(1, MaxScroll());
            return new RectangleF(trackX + Sf(2f), ratio * (trackH - thumbH), ScrollW() - Sf(4f), thumbH);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); ClampScroll(); Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (MaxScroll() <= 0) return;
            _scrollY -= (e.Delta / 120) * (int)Math.Round(56f * _scale);
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_draggingScroll)
            {
                RectangleF thumb = GetScrollThumbRect();
                float avail = Math.Max(1f, ClientSize.Height - thumb.Height);
                _scrollY = _dragStartScroll + (int)Math.Round(((e.Y - _dragStartY) / avail) * MaxScroll());
                ClampScroll();
                Invalidate();
                return;
            }

            RectangleF tr = GetScrollThumbRect();
            bool onScroll = !tr.IsEmpty && e.X >= ClientSize.Width - ScrollW() - Sf(2f);

            string newKey = "";
            object newPayload = null;
            if (!onScroll)
            {
                for (int i = _zones.Count - 1; i >= 0; i--)
                {
                    if (_zones[i].Rect.Contains(e.Location))
                    {
                        newKey = _zones[i].ActionKey;
                        newPayload = _zones[i].Payload;
                        break;
                    }
                }
            }

            if (newKey != _hoverKey || !object.Equals(newPayload, _hoverPayload) || onScroll != _hoverScroll)
            {
                _hoverKey = newKey;
                _hoverPayload = newPayload;
                _hoverScroll = onScroll;
                Cursor = (!string.IsNullOrEmpty(newKey) || onScroll) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!string.IsNullOrEmpty(_hoverKey) || _hoverScroll)
            {
                _hoverKey = ""; _hoverPayload = null; _hoverScroll = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;

            RectangleF tr = GetScrollThumbRect();
            if (!tr.IsEmpty && e.X >= ClientSize.Width - ScrollW() - Sf(2f))
            {
                _draggingScroll = true; _dragStartY = e.Y; _dragStartScroll = _scrollY;
                Capture = true;
                return;
            }

            for (int i = _zones.Count - 1; i >= 0; i--)
            {
                if (_zones[i].Rect.Contains(e.Location))
                {
                    if (ActionInvoked != null)
                        ActionInvoked(_zones[i].ActionKey, _zones[i].Payload);
                    break;
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingScroll) { _draggingScroll = false; Capture = false; }
        }

        private bool IsHovered(string key, object payload)
        {
            return _hoverKey == key && object.Equals(_hoverPayload, payload);
        }

        private void AddZone(RectangleF r, string key, object payload)
        {
            if (r.Bottom >= 0 && r.Top <= ClientSize.Height)
                _zones.Add(new ClickZone(r, key, payload));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(ColBg);

            _zones.Clear();
            float availW = ClientSize.Width - ScrollW() - Sf(8f);
            if (availW < Sf(200f)) availW = ClientSize.Width;

            if (_activeTab == 0) _contentHeight = PaintAppsTab(g, availW);
            else if (_activeTab == 1) _contentHeight = PaintTweaksTab(g, availW);
            else if (_activeTab == 2) _contentHeight = PaintDebloatTab(g, availW);
            else if (_activeTab == 3) _contentHeight = PaintUpdatesTab(g, availW);
            else if (_activeTab == 4) _contentHeight = PaintRepairTab(g, availW);
            else if (_activeTab == 5) _contentHeight = PaintAdvancedTab(g, availW);
            else _contentHeight = PaintMicroWinTab(g, availW);

            if (_scrollY > MaxScroll()) _scrollY = MaxScroll();

            if (_contentHeight > ClientSize.Height)
            {
                float trackX = ClientSize.Width - ScrollW();
                using (SolidBrush tb = new SolidBrush(ColScrollTrack))
                    g.FillRectangle(tb, trackX, 0, ScrollW(), ClientSize.Height);

                RectangleF thumb = GetScrollThumbRect();
                using (GraphicsPath tp = Rounded(thumb, Sf(3f)))
                using (SolidBrush sb = new SolidBrush((_hoverScroll || _draggingScroll) ? ColScrollThumbHov : ColScrollThumb))
                    g.FillPath(sb, tp);
            }
        }

        // ==================== TAB 0: APPS (WINGET) ====================
        private int PaintAppsTab(Graphics g, float availW)
        {
            float y = -_scrollY;

            // Package manager switch (WinGet / Chocolatey) + actions on the selection
            float pmH = Sf(30f);
            RectangleF seg = new RectangleF(0, y, Sf(224f), pmH);
            RectangleF segW = new RectangleF(seg.X, seg.Y, seg.Width * 0.5f, seg.Height);
            RectangleF segC = new RectangleF(segW.Right, seg.Y, seg.Width * 0.5f, seg.Height);
            DrawBox(g, seg, Sf(7f), ColBtnBg, ColBtnBd);
            DrawSegment(g, segW, "WinGet", Manager == PkgManager.Winget, IsHovered("pm_winget", null));
            DrawSegment(g, segC, "Chocolatey", Manager == PkgManager.Chocolatey, IsHovered("pm_choco", null));
            if (!_isBusy) { AddZone(segW, "pm_winget", null); AddZone(segC, "pm_choco", null); }

            bool mgrOk = Manager == PkgManager.Winget ? WingetOk : ChocoOk;
            string mgrTxt;
            if (Manager == PkgManager.Winget)
                mgrTxt = WingetState < 0 ? T("Checking WinGet...", "WinGet denetleniyor...", "正在检测 WinGet...")
                       : (WingetState == 1 ? T("WinGet ready", "WinGet hazır", "WinGet 可用") + (string.IsNullOrEmpty(WingetVersion) ? "" : " · " + WingetVersion)
                                           : T("WinGet not found", "WinGet bulunamadı", "未找到 WinGet"));
            else
                mgrTxt = ChocoOk ? T("Chocolatey ready", "Chocolatey hazır", "Chocolatey 可用") : T("Chocolatey not installed", "Chocolatey kurulu değil", "未安装 Chocolatey");

            int selSupported = 0;
            foreach (WingetAppItem a in Apps) if (a.Selected && a.SupportedBy(Manager)) selSupported++;
            bool canSelAct = !_isBusy && mgrOk && selSupported > 0;

            RectangleF rUpSel = new RectangleF(availW - Sf(150f), y, Sf(150f), pmH);
            DrawPillBtn(g, rUpSel, selSupported > 0 ? string.Format(T("Upgrade ({0})", "Güncelle ({0})", "更新所选 ({0})"), selSupported) : T("Upgrade Selected", "Seçileni Güncelle", "更新所选"),
                IsHovered("app_upgrade_sel", null), false, canSelAct);
            if (canSelAct) AddZone(rUpSel, "app_upgrade_sel", null);

            RectangleF rUnSel = new RectangleF(rUpSel.X - Sf(158f), y, Sf(150f), pmH);
            DrawDangerPillBtn(g, rUnSel, selSupported > 0 ? string.Format(T("Uninstall ({0})", "Kaldır ({0})", "卸载所选 ({0})"), selSupported) : T("Uninstall Selected", "Seçileni Kaldır", "卸载所选"),
                IsHovered("app_uninstall", null), canSelAct);
            if (canSelAct) AddZone(rUnSel, "app_uninstall", null);

            DrawText(g, mgrTxt, _fSub, mgrOk ? ColSafe : (Manager == PkgManager.Winget && WingetState < 0 ? ColTextSecondary : ColAmber),
                new RectangleF(seg.Right + Sf(12f), y, Math.Max(Sf(40f), rUnSel.X - seg.Right - Sf(20f)), pmH), StringAlignment.Near);
            y += pmH + Sf(12f);

            bool needWinget = Manager == PkgManager.Winget && WingetState == 0;
            bool needChoco = Manager == PkgManager.Chocolatey && !ChocoOk;
            if (needWinget || needChoco)
            {
                RectangleF warn = new RectangleF(0, y, availW, Sf(44f));
                DrawBox(g, warn, Sf(9f), ColAmberBg, ColAmberBd);
                string msg = needWinget
                    ? T("WinGet was not found on this PC. Install it here (admin) or get 'App Installer' from Microsoft Store.",
                        "Bu bilgisayarda WinGet bulunamadı. Buradan kurun (yönetici) veya Microsoft Store'dan 'Uygulama Yükleyici'yi alın.",
                        "当前系统未检测到 WinGet。可在此安装（需管理员），或从微软商店安装「应用安装程序」。")
                    : T("Chocolatey is not installed. Install it with the official script (admin) to use Chocolatey packages.",
                        "Chocolatey kurulu değil. Chocolatey paketlerini kullanmak için resmi betikle kurun (yönetici).",
                        "尚未安装 Chocolatey。使用官方脚本安装（需管理员）后即可使用 Chocolatey 软件包。");
                DrawText(g, msg, _fSub, ColAmber, new RectangleF(warn.X + Sf(14f), warn.Y, warn.Width - Sf(196f), warn.Height), StringAlignment.Near);
                RectangleF ib = new RectangleF(warn.Right - Sf(174f), warn.Y + Sf(8f), Sf(162f), Sf(28f));
                string ikey = needWinget ? "winget_install" : "choco_install";
                bool canInst = _isAdmin && !_isBusy;
                DrawPillBtn(g, ib, needWinget ? T("Install WinGet", "WinGet'i Kur", "安装 WinGet") : T("Install Chocolatey", "Chocolatey'yi Kur", "安装 Chocolatey"),
                    IsHovered(ikey, null), true, canInst);
                if (canInst) AddZone(ib, ikey, null);
                y += Sf(54f);
            }

            int cols = availW >= Sf(540f) ? 2 : 1;
            float gap = Sf(10f);
            float cardW = (availW - gap * (cols - 1)) / cols;
            float cardH = Sf(54f);

            AppGroup[] groups = new AppGroup[]
            {
                AppGroup.Browsers, AppGroup.Developer, AppGroup.Utilities,
                AppGroup.Media, AppGroup.Productivity, AppGroup.Communication, AppGroup.GamingRuntimes
            };

            foreach (AppGroup grp in groups)
            {
                List<WingetAppItem> matches = new List<WingetAppItem>();
                foreach (WingetAppItem app in Apps)
                {
                    if (app.Group != grp) continue;
                    if (!string.IsNullOrEmpty(_appSearch))
                    {
                        bool hit = app.Name.IndexOf(_appSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   app.Id.IndexOf(_appSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   app.GetTag(_lang).IndexOf(_appSearch, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!hit) continue;
                    }
                    matches.Add(app);
                }

                if (matches.Count == 0) continue;

                // Section header
                if (y + Sf(24f) >= 0 && y <= ClientSize.Height)
                {
                    DrawText(g, WingetEngine.GetGroupName(grp, _lang).ToUpper(Loc.Culture(_lang)), _fSection, ColCyan,
                        new RectangleF(Sf(2f), y + Sf(4f), availW, Sf(20f)), StringAlignment.Near);
                }
                y += Sf(28f);

                for (int i = 0; i < matches.Count; i++)
                {
                    int col = i % cols;
                    float x = col * (cardW + gap);
                    RectangleF cr = new RectangleF(x, y, cardW, cardH);

                    if (cr.Bottom >= -4 && cr.Top <= ClientSize.Height + 4)
                    {
                        WingetAppItem app = matches[i];
                        bool supported = app.SupportedBy(Manager);
                        bool hov = supported && IsHovered("app_toggle", app);
                        DrawBox(g, cr, Sf(9f), hov ? ColCardHover : ColCard, app.Selected ? ColSafeBd : (hov ? ColBorderHover : ColBorder));
                        if (supported) AddZone(cr, "app_toggle", app);

                        // Checkbox
                        float cb = Sf(17f);
                        RectangleF cbRc = new RectangleF(cr.X + Sf(12f), cr.Y + (cr.Height - cb) * 0.5f, cb, cb);
                        DrawCheckbox(g, cbRc, app.Selected, ColSafe);

                        // Name + optional INSTALLED badge
                        float tx = cr.X + Sf(38f);
                        float nameMaxW = cr.Width - Sf(50f);
                        SizeF nSz = MeasureTight(g, app.Name, _fTitle);
                        float drawNW = Math.Min(nSz.Width + Sf(4f), nameMaxW - (app.IsInstalled ? Sf(74f) : 0f));
                        DrawTextTight(g, app.Name, _fTitle, supported ? ColTextPrimary : ColTextMuted, new RectangleF(tx, cr.Y + Sf(8f), drawNW, Sf(19f)));

                        if (app.IsInstalled)
                        {
                            DrawTag(g, tx + drawNW + Sf(6f), cr.Y + Sf(9f),
                                T("INSTALLED", "KURULU", "已安装"), ColSafeBg, ColSafeBd, ColSafe, cr.Right - Sf(10f));
                        }

                        // Subline: description + WinGet ID
                        string sub = supported
                            ? app.GetTag(_lang) + "  ·  " + app.IdFor(Manager)
                            : T("Not available on Chocolatey — switch to WinGet", "Chocolatey'de yok — WinGet'e geçin", "Chocolatey 无此软件 — 请切换到 WinGet");
                        DrawText(g, sub, _fSub, supported ? ColTextSecondary : ColTextMuted, new RectangleF(tx, cr.Y + Sf(29f), nameMaxW, Sf(17f)), StringAlignment.Near);
                    }

                    if (col == cols - 1 || i == matches.Count - 1)
                        y += cardH + Sf(8f);
                }

                y += Sf(8f);
            }

            return (int)Math.Ceiling(y + _scrollY + Sf(8f));
        }

        private void DrawSegment(Graphics g, RectangleF r, string text, bool active, bool hovered)
        {
            if (active)
            {
                RectangleF inner = new RectangleF(r.X + Sf(2f), r.Y + Sf(2f), r.Width - Sf(4f), r.Height - Sf(4f));
                DrawBox(g, inner, Sf(6f), Color.FromArgb(24, 46, 42), Color.FromArgb(42, 148, 112));
            }
            DrawText(g, text, _fBtn, active ? ColSafe : (hovered ? ColTextPrimary : ColTextSecondary), r, StringAlignment.Center);
        }

        private string TweakCategoryTitle(TweakCategory cat, int n)
        {
            string t;
            if (cat == TweakCategory.Essential) t = T("ESSENTIAL TWEAKS", "TEMEL AYARLAR", "基础优化");
            else if (cat == TweakCategory.Privacy) t = T("PRIVACY, AI & BROWSER POLICIES", "GİZLİLİK, YAPAY ZEKA VE TARAYICI İLKELERİ", "隐私、AI 与浏览器策略");
            else if (cat == TweakCategory.UiExplorer) t = T("UI & FILE EXPLORER", "ARAYÜZ VE DOSYA GEZGİNİ", "界面与资源管理器");
            else if (cat == TweakCategory.Performance) t = T("PERFORMANCE & POWER", "PERFORMANS VE GÜÇ", "性能与电源");
            else t = T("ADVANCED — CAUTION (NEVER PART OF A PRESET)", "GELİŞMİŞ — DİKKAT (PROFİLLERE DAHİL DEĞİL)", "高级 — 谨慎使用（不包含在任何推荐配置中）");
            return t + "  ·  " + n;
        }

        // ==================== TAB 1: TWEAKS ====================
        private int PaintTweaksTab(Graphics g, float availW)
        {
            float y = -_scrollY;
            bool canEdit = !_isBusy && TweaksReady;

            // Sub-toolbar inside Tweaks tab (Desktop / Laptop presets + Revert + Restart Explorer + Apply)
            float tbH = Sf(30f);
            float bx = 0f;
            RectangleF rDesk = new RectangleF(bx, y, Sf(126f), tbH);
            DrawPillBtn(g, rDesk, T("Desktop Preset", "Masaüstü Profili", "台式机推荐"), IsHovered("tweak_preset", null), false, canEdit);
            if (canEdit) AddZone(rDesk, "tweak_preset", null);
            bx = rDesk.Right + Sf(7f);

            RectangleF rLap = new RectangleF(bx, y, Sf(118f), tbH);
            DrawPillBtn(g, rLap, T("Laptop Preset", "Dizüstü Profili", "笔记本推荐"), IsHovered("tweak_preset_laptop", null), false, canEdit);
            if (canEdit) AddZone(rLap, "tweak_preset_laptop", null);
            bx = rLap.Right + Sf(7f);

            RectangleF rRevert = new RectangleF(bx, y, Sf(134f), tbH);
            DrawPillBtn(g, rRevert, T("Revert All Defaults", "Varsayılana Dön", "全部恢复默认"), IsHovered("tweak_revert_all", null), false, canEdit);
            if (canEdit) AddZone(rRevert, "tweak_revert_all", null);
            bx = rRevert.Right + Sf(7f);

            RectangleF rExp = new RectangleF(bx, y, Sf(128f), tbH);
            DrawPillBtn(g, rExp, T("Restart Explorer", "Gezgini Yenile", "重启资源管理器"), IsHovered("restart_explorer", null), false, canEdit);
            if (canEdit) AddZone(rExp, "restart_explorer", null);

            // Count pending changes
            int pending = 0;
            foreach (TweakDefinition t in Tweaks)
                if (t.IsChangePending) pending++;

            RectangleF rApply = new RectangleF(availW - Sf(172f), y, Sf(172f), tbH);
            string applyLbl = pending > 0
                ? string.Format(T("Apply Changes ({0})", "Uygula ({0})", "应用更改 ({0})"), pending)
                : T("No Pending Changes", "Değişiklik Yok", "暂无待应用更改");
            DrawPillBtn(g, rApply, applyLbl, IsHovered("tweak_apply", null), pending > 0, canEdit && pending > 0);
            if (canEdit && pending > 0) AddZone(rApply, "tweak_apply", null);

            y += tbH + Sf(14f);

            if (!string.IsNullOrEmpty(OtherUserWarning))
            {
                RectangleF ow = new RectangleF(0, y, availW, Sf(44f));
                DrawBox(g, ow, Sf(9f), ColDangerBg, ColDangerBd);
                DrawText(g, OtherUserWarning, _fSub, ColDanger, new RectangleF(ow.X + Sf(14f), ow.Y, ow.Width - Sf(28f), ow.Height), StringAlignment.Near);
                y += Sf(52f);
            }
            if (!TweaksReady)
            {
                DrawText(g, T("Reading the current state of every tweak...", "Tüm ayarların mevcut durumu okunuyor...", "正在读取每项优化的当前状态..."),
                    _fSub, ColTextSecondary, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
                y += Sf(26f);
            }

            TweakCategory[] cats = new TweakCategory[] { TweakCategory.Essential, TweakCategory.Privacy, TweakCategory.UiExplorer, TweakCategory.Performance, TweakCategory.Advanced };
            foreach (TweakCategory cat in cats)
            {
                int catCount = 0;
                foreach (TweakDefinition t0 in Tweaks) if (t0.Category == cat) catCount++;
                if (catCount == 0) continue;
                string secName = TweakCategoryTitle(cat, catCount);

                if (y + Sf(24f) >= 0 && y <= ClientSize.Height)
                    DrawText(g, secName, _fSection, cat == TweakCategory.Advanced ? ColAmber : ColCyan, new RectangleF(Sf(2f), y + Sf(2f), availW, Sf(20f)), StringAlignment.Near);
                y += Sf(26f);

                foreach (TweakDefinition t in Tweaks)
                {
                    if (t.Category != cat) continue;
                    float rowH = Sf(62f);
                    RectangleF cr = new RectangleF(0, y, availW, rowH);

                    if (cr.Bottom >= -4 && cr.Top <= ClientSize.Height + 4)
                    {
                        bool hov = t.IsAvailable && IsHovered("tweak_toggle", t);
                        bool isChanged = t.IsChangePending;
                        Color bd = isChanged ? ColAmberBd : (hov ? ColBorderHover : ColBorder);
                        DrawBox(g, cr, Sf(9f), hov ? ColCardHover : ColCard, bd);
                        if (canEdit && t.IsAvailable) AddZone(cr, "tweak_toggle", t);

                        float tx = cr.X + Sf(14f);
                        float rightEdge = cr.Right - Sf(76f);
                        string title = t.GetName(_lang);
                        SizeF tSz = MeasureTight(g, title, _fTitle);
                        float drawW = Math.Min(tSz.Width + Sf(4f), rightEdge - tx - Sf(120f));
                        DrawTextTight(g, title, _fTitle, ColTextPrimary, new RectangleF(tx, cr.Y + Sf(9f), drawW, Sf(20f)));

                        float tagX = tx + drawW + Sf(8f);
                        if (t.RequiresAdmin)
                            tagX = DrawTag(g, tagX, cr.Y + Sf(11f), T("ADMIN", "YÖNETİCİ", "需管理员"), ColAmberBg, ColAmberBd, ColAmber, rightEdge);
                        else
                            tagX = DrawTag(g, tagX, cr.Y + Sf(11f), T("SAFE", "GÜVENLİ", "安全"), ColSafeBg, ColSafeBd, ColSafe, rightEdge);

                        if (t.Caution)
                            tagX = DrawTag(g, tagX, cr.Y + Sf(11f), T("CAUTION", "DİKKAT", "谨慎"), ColDangerBg, ColDangerBd, ColDanger, rightEdge);
                        if (t.RebootRequired)
                            tagX = DrawTag(g, tagX, cr.Y + Sf(11f), T("REBOOT", "YENİDEN BAŞLAT", "需重启"), ColBtnBg, ColBtnBd, ColTextSecondary, rightEdge);
                        if (!t.IsAvailable)
                            tagX = DrawTag(g, tagX, cr.Y + Sf(11f), T("NOT AVAILABLE", "MEVCUT DEĞİL", "不可用"), ColBtnBg, ColBtnBd, ColTextSecondary, rightEdge);
                        if (isChanged)
                        {
                            string pTxt = t.DesiredState ? T("PENDING ON", "AÇILACAK", "待开启") : T("PENDING OFF", "KAPATILACAK", "待还原");
                            DrawTag(g, tagX, cr.Y + Sf(11f), pTxt, ColCyanBg, ColCyanBd, ColCyan, rightEdge);
                        }

                        string sub = t.IsAvailable ? t.GetDesc(_lang) + "  ·  " + t.TargetHint : t.GetUnavailableReason(_lang);
                        DrawText(g, sub, _fSub, ColTextSecondary, new RectangleF(tx, cr.Y + Sf(33f), rightEdge - tx - Sf(8f), Sf(19f)), StringAlignment.Near);

                        // Modern Toggle Switch on right
                        DrawToggleSwitch(g, new RectangleF(cr.Right - Sf(58f), cr.Y + (cr.Height - Sf(22f)) * 0.5f, Sf(42f), Sf(22f)),
                            t.IsAvailable ? t.DesiredState : t.IsCurrentlyApplied, (t.RequiresAdmin && !_isAdmin) || !t.IsAvailable);
                    }

                    y += rowH + Sf(8f);
                }

                y += Sf(10f);
            }

            return (int)Math.Ceiling(y + _scrollY + Sf(8f));
        }

        // ==================== TAB 2: DEBLOAT (APPX BLOATWARE & ONEDRIVE) ====================
        private int PaintDebloatTab(Graphics g, float availW)
        {
            float y = -_scrollY;

            // Toolbar
            float tbH = Sf(30f);
            float bx = 0f;
            RectangleF rScan = new RectangleF(bx, y, Sf(134f), tbH);
            DrawPillBtn(g, rScan, T("Scan Installed", "Kuruluları Tara", "扫描已安装"), IsHovered("bloat_scan", null), false, !_isBusy);
            if (!_isBusy) AddZone(rScan, "bloat_scan", null);
            bx = rScan.Right + Sf(8f);

            RectangleF rSafe = new RectangleF(bx, y, Sf(152f), tbH);
            DrawPillBtn(g, rSafe, T("Select Safe Bloat", "Güvenli Bloat Seç", "勾选常见预装"), IsHovered("bloat_select_safe", null), false, !_isBusy);
            if (!_isBusy) AddZone(rSafe, "bloat_select_safe", null);
            bx = rSafe.Right + Sf(8f);

            int selCnt = 0;
            foreach (BloatAppItem b in BloatApps) if (b.Selected) selCnt++;

            RectangleF rClr = new RectangleF(bx, y, Sf(82f), tbH);
            DrawPillBtn(g, rClr, T("Clear", "Temizle", "清空"), IsHovered("bloat_clear", null), false, !_isBusy && selCnt > 0);
            if (!_isBusy && selCnt > 0) AddZone(rClr, "bloat_clear", null);

            RectangleF rRem = new RectangleF(availW - Sf(186f), y, Sf(186f), tbH);
            string remLbl = selCnt > 0
                ? string.Format(T("Remove Selected ({0})", "Seçilenleri Kaldır ({0})", "卸载所选 ({0})"), selCnt)
                : T("Select Apps to Remove", "Kaldırılacak Seçin", "请勾选要卸载的应用");
            DrawDangerPillBtn(g, rRem, remLbl, IsHovered("bloat_remove", null), !_isBusy && selCnt > 0);
            if (!_isBusy && selCnt > 0) AddZone(rRem, "bloat_remove", null);

            y += tbH + Sf(12f);

            // Dedicated Microsoft OneDrive Card
            float odH = Sf(84f);
            RectangleF od = new RectangleF(0, y, availW, odH);
            if (od.Bottom >= -4 && od.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, od, Sf(10f), ColCard, ColBorder);
                float tx = od.X + Sf(16f);
                float maxX = od.Right - Sf(16f);
                string tOd = T("Microsoft OneDrive", "Microsoft OneDrive", "Microsoft OneDrive 网盘");
                float wOd = Math.Min(MeasureTight(g, tOd, _fTitle).Width + Sf(4f), Sf(260f));
                DrawTextTight(g, tOd, _fTitle, ColTextPrimary, new RectangleF(tx, od.Y + Sf(9f), wOd, Sf(19f)));
                if (OneDriveInstalled)
                    DrawTag(g, tx + wOd + Sf(8f), od.Y + Sf(10f), T("INSTALLED", "KURULU", "已安装"), ColCyanBg, ColCyanBd, ColCyan, maxX);
                else
                    DrawTag(g, tx + wOd + Sf(8f), od.Y + Sf(10f), T("REMOVED", "KALDIRILDI", "已卸载"), ColSafeBg, ColSafeBd, ColSafe, maxX);

                DrawText(g, T("Official OneDriveSetup.exe uninstall + sidebar/startup cleanup. Blocked while Desktop/Documents are backed up into OneDrive. Reinstall anytime.",
                    "Resmi OneDriveSetup.exe ile kaldırır, kenar çubuğu/başlangıç kayıtlarını temizler. Masaüstü/Belgeler OneDrive'a yedekleniyorsa engellenir. İstediğinizde geri kurun.",
                    "调用官方 OneDriveSetup.exe 卸载并清理侧边栏与自启动；若桌面/文档正备份到 OneDrive 则会阻止操作。随时可重装。"),
                    _fSub, ColTextSecondary, new RectangleF(tx, od.Y + Sf(31f), od.Width - Sf(32f), Sf(17f)), StringAlignment.Near);

                float by = od.Bottom - Sf(33f);
                RectangleF bOdRem = new RectangleF(tx, by, Sf(158f), Sf(25f));
                DrawDangerPillBtn(g, bOdRem, T("Remove OneDrive", "OneDrive'ı Kaldır", "卸载 OneDrive"), IsHovered("onedrive_remove", null), !_isBusy && OneDriveInstalled);
                if (!_isBusy && OneDriveInstalled) AddZone(bOdRem, "onedrive_remove", null);

                RectangleF bOdInst = new RectangleF(bOdRem.Right + Sf(8f), by, Sf(196f), Sf(25f));
                DrawPillBtn(g, bOdInst, T("Reinstall OneDrive", "OneDrive'ı Yeniden Kur", "重装 OneDrive"), IsHovered("onedrive_reinstall", null), !OneDriveInstalled, !_isBusy && !OneDriveInstalled);
                if (!_isBusy && !OneDriveInstalled) AddZone(bOdInst, "onedrive_reinstall", null);
            }
            y += odH + Sf(14f);

            DrawText(g, string.Format(T("PREINSTALLED APPS ({0}) · 'SELECT SAFE BLOAT' PICKS ONLY PROMO / LEGACY APPS · STORE & WINGET ARE NEVER LISTED",
                "ÖNYÜKLÜ UYGULAMALAR ({0}) · 'GÜVENLİ BLOAT SEÇ' YALNIZCA REKLAM / ESKİ UYGULAMALARI SEÇER · MAĞAZA VE WINGET LİSTEDE YOK",
                "系统预装应用（{0} 项）·「勾选常见预装」仅选择推广/旧版应用 · 商店与 WinGet 永不列出"), BloatApps.Count),
                _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);

            int cols = availW >= Sf(540f) ? 2 : 1;
            float gap = Sf(10f);
            float cardW = (availW - gap * (cols - 1)) / cols;
            float cardH = Sf(52f);

            for (int i = 0; i < BloatApps.Count; i++)
            {
                int col = i % cols;
                float x = col * (cardW + gap);
                RectangleF cr = new RectangleF(x, y, cardW, cardH);

                if (cr.Bottom >= -4 && cr.Top <= ClientSize.Height + 4)
                {
                    BloatAppItem item = BloatApps[i];
                    bool hov = IsHovered("bloat_toggle", item);
                    DrawBox(g, cr, Sf(9f), hov ? ColCardHover : ColCard, item.Selected ? ColDangerBd : (hov ? ColBorderHover : ColBorder));
                    if (!_isBusy) AddZone(cr, "bloat_toggle", item);

                    float cb = Sf(17f);
                    DrawCheckbox(g, new RectangleF(cr.X + Sf(12f), cr.Y + (cr.Height - cb) * 0.5f, cb, cb), item.Selected, ColDanger);

                    float tx = cr.X + Sf(38f);
                    float maxW = cr.Width - Sf(50f);
                    string name = item.GetName(_lang);
                    float drawNW = Math.Min(MeasureTight(g, name, _fTitle).Width + Sf(4f), maxW - Sf(84f));
                    DrawTextTight(g, name, _fTitle, item.IsInstalled ? ColTextPrimary : ColTextSecondary, new RectangleF(tx, cr.Y + Sf(7f), drawNW, Sf(19f)));

                    if (item.IsInstalled)
                        DrawTag(g, tx + drawNW + Sf(6f), cr.Y + Sf(8f), T("INSTALLED", "KURULU", "已安装"), ColAmberBg, ColAmberBd, ColAmber, cr.Right - Sf(10f));
                    else
                        DrawTag(g, tx + drawNW + Sf(6f), cr.Y + Sf(8f), T("ABSENT", "YOK", "未安装"), ColSafeBg, ColSafeBd, ColSafe, cr.Right - Sf(10f));

                    DrawText(g, item.GetNote(_lang) + "  ·  " + item.PackageName, _fSub, ColTextSecondary,
                        new RectangleF(tx, cr.Y + Sf(27f), maxW, Sf(17f)), StringAlignment.Near);
                }

                if (col == cols - 1 || i == BloatApps.Count - 1)
                    y += cardH + Sf(8f);
            }

            return (int)Math.Ceiling(y + _scrollY + Sf(8f));
        }

        // ==================== TAB 3: WINDOWS UPDATE & 1-CLICK DNS ====================
        private int PaintUpdatesTab(Graphics g, float availW)
        {
            float y = -_scrollY;

            if (!_isAdmin)
            {
                RectangleF banner = new RectangleF(0, y, availW, Sf(44f));
                DrawBox(g, banner, Sf(9f), ColAmberBg, ColAmberBd);
                DrawText(g, T("Windows Update policies live in HKLM and require Administrator rights.",
                    "Windows Update ilkeleri HKLM altında bulunur ve Yönetici izni gerektirir.",
                    "Windows 更新策略位于系统注册表 HKLM，需要管理员权限才能更改。"),
                    _fSub, ColAmber, new RectangleF(banner.X + Sf(14f), banner.Y, banner.Width - Sf(170f), banner.Height), StringAlignment.Near);

                RectangleF elevBtn = new RectangleF(banner.Right - Sf(148f), banner.Y + Sf(7f), Sf(136f), Sf(30f));
                DrawPillBtn(g, elevBtn, T("Run as Admin ↗", "Yönetici Aç ↗", "以管理员运行 ↗"), IsHovered("elevate", null), false, true);
                AddZone(elevBtn, "elevate", null);
                y += Sf(56f);
            }

            // Live Policy Status Card
            RectangleF statCard = new RectangleF(0, y, availW, Sf(68f));
            DrawBox(g, statCard, Sf(10f), ColCard, ColBorder);
            DrawText(g, T("CURRENT WINDOWS UPDATE POLICY", "MEVCUT WINDOWS UPDATE DURUMU", "当前 WINDOWS 更新策略状态"),
                _fSection, ColTextMuted, new RectangleF(Sf(16f), y + Sf(10f), availW - Sf(32f), Sf(18f)), StringAlignment.Near);

            string statusSummary;
            Color stCol;
            if (UpdateState.Mode == UpdateMode.Disabled)
            {
                statusSummary = T("Windows Update is DISABLED — no security patches are installed",
                    "Windows Update DEVRE DIŞI — güvenlik yamaları yüklenmiyor",
                    "Windows 更新已禁用 — 不会安装任何安全补丁");
                stCol = ColDanger;
            }
            else if (UpdateState.Mode == UpdateMode.Recommended)
            {
                statusSummary = T("Recommended — features +365 d · quality +4 d · no driver updates · no forced restart",
                    "Önerilen — özellik +365 g · kalite +4 g · sürücü güncellemesi yok · zorla yeniden başlatma yok",
                    "推荐模式 — 功能更新 +365 天 · 质量更新 +4 天 · 不更新驱动 · 不强制重启");
                stCol = ColSafe;
            }
            else if (UpdateState.Mode == UpdateMode.Custom)
            {
                List<string> parts = new List<string>();
                if (UpdateState.FeatureDeferDays > 0 || UpdateState.QualityDeferDays > 0)
                    parts.Add(string.Format(T("features +{0} d / quality +{1} d", "özellik +{0} g / kalite +{1} g", "功能 +{0} 天 / 质量 +{1} 天"), UpdateState.FeatureDeferDays, UpdateState.QualityDeferDays));
                if (UpdateState.ExcludeDrivers) parts.Add(T("no driver updates", "sürücü güncellemesi yok", "不更新驱动"));
                if (UpdateState.PreventAutoReboot) parts.Add(T("no forced restart", "zorla yeniden başlatma yok", "不强制重启"));
                statusSummary = T("Custom policy — ", "Özel ilke — ", "自定义策略 — ") + (parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : T("other update policies are set", "başka güncelleme ilkeleri ayarlı", "存在其他更新策略"));
                stCol = ColAmber;
            }
            else
            {
                statusSummary = T("Windows Default — feature and quality updates are delivered normally",
                    "Windows Varsayılanı — özellik ve kalite güncellemeleri normal şekilde gelir",
                    "Windows 默认 — 按微软默认节奏接收功能与质量更新");
                stCol = ColCyan;
            }

            DrawText(g, statusSummary, _fBig, stCol,
                new RectangleF(Sf(16f), y + Sf(32f), availW - Sf(32f), Sf(26f)), StringAlignment.Near);
            y += Sf(82f);

            // 3 mode cards side by side: Default / Recommended / Disabled
            float gap = Sf(12f);
            float pW = (availW - gap * 2f) / 3f;
            float pH = Sf(164f);
            bool canWu = _isAdmin && !_isBusy;

            y = DrawUpdateModeCard(g, new RectangleF(0, y, pW, pH), UpdateState.Mode == UpdateMode.Default, ColCyanBd,
                T("Windows Default", "Windows Varsayılanı", "Windows 默认"), ColTextPrimary,
                T("Removes every update policy set by WinForge and turns the update services back on. Stock Microsoft behaviour.",
                  "WinForge'un koyduğu tüm güncelleme ilkelerini kaldırır ve servisleri yeniden açar. Standart Microsoft davranışı.",
                  "清除 WinForge 设置的所有更新策略并重新启用更新服务，恢复微软默认行为。"),
                "wu_default", T("Restore Default", "Varsayılana Dön", "恢复默认"), 0, canWu);
            DrawUpdateModeCard(g, new RectangleF(pW + gap, y - pH, pW, pH), UpdateState.Mode == UpdateMode.Recommended, ColSafeBd,
                T("Recommended", "Önerilen", "推荐"), ColSafe,
                T("Security patches keep flowing. Feature upgrades wait 365 days, quality updates 4 days. No driver updates, no forced restarts.",
                  "Güvenlik yamaları gelmeye devam eder. Özellik güncellemeleri 365 gün, kalite 4 gün bekler. Sürücü güncellemesi ve zorla yeniden başlatma yok.",
                  "继续接收安全补丁；功能更新延迟 365 天、质量更新延迟 4 天；不更新驱动、不强制重启。"),
                "wu_security", T("Apply Recommended", "Önerileni Uygula", "应用推荐模式"), 1, canWu);
            DrawUpdateModeCard(g, new RectangleF((pW + gap) * 2f, y - pH, pW, pH), UpdateState.Mode == UpdateMode.Disabled, ColDangerBd,
                T("Disable Updates", "Güncellemeleri Kapat", "禁用更新"), ColDanger,
                T("Stops Windows Update services, tasks and policies. No security patches at all — only for offline or test PCs.",
                  "Windows Update servislerini, görevlerini ve ilkelerini durdurur. Hiç güvenlik yaması gelmez — yalnızca çevrimdışı/test bilgisayarları için.",
                  "停止 Windows 更新服务、计划任务并设置策略；将完全没有安全补丁 — 仅适用于离线或测试电脑。"),
                "wu_disable", T("Disable Updates", "Güncellemeleri Kapat", "禁用更新"), 2, canWu);

            y += Sf(18f);

            // Extra Independent Toggles
            DrawText(g, T("FINE-GRAINED UPDATE CONTROLS", "EK GÜNCELLEME SEÇENEKLERİ", "独立更新控制项"), _fSection, ColCyan,
                new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);

            y = DrawUpdateToggleCard(g, y, availW, "wu_toggle_drivers",
                T("Exclude Driver Updates from Windows Update", "Windows Update'in Sürücü Kurmasını Engelle", "禁止 Windows 更新自动覆盖硬件驱动"),
                T("Prevents Windows Update from overwriting your AMD / NVIDIA / audio drivers automatically.",
                  "Windows Update'in ekran kartı (AMD/NVIDIA) veya ses sürücülerinizi otomatik değiştirmesini engeller.",
                  "防止 Windows Update 自动覆盖您手动安装的 AMD / NVIDIA 显卡或声卡驱动。"),
                UpdateState.ExcludeDrivers);

            y = DrawUpdateToggleCard(g, y, availW, "wu_toggle_reboot",
                T("Prevent Forced Auto-Restart While Signed In", "Oturum Açıkken Otomatik Yeniden Başlatmayı Engelle", "禁止用户登录期间强制自动重启"),
                T("Stops Windows Update from forcibly rebooting your PC while you are logged in.",
                  "Bilgisayarınız açıkken Windows Update'in habersiz yeniden başlatma yapmasını önler.",
                  "防止 Windows Update 在您挂机或工作期间未经允许自动重启电脑。"),
                UpdateState.PreventAutoReboot);

            y += Sf(14f);

            // ==================== 1-CLICK DNS SWITCHER ====================
            string adapTxt = !string.IsNullOrEmpty(DnsStatus.PrimaryAdapterName)
                ? string.Format(T("1-CLICK DNS SWITCHER   ·   ACTIVE ADAPTER: {0}  ({1})",
                                  "TEK TIK DNS DEĞİŞTİRİCİ   ·   AKTİF BAĞDAŞTIRICI: {0}  ({1})",
                                  "一键 DNS 切换   ·   当前活动网卡: {0}  ({1})"),
                                DnsStatus.PrimaryAdapterName, DnsStatus.CurrentDnsDisplay)
                : T("1-CLICK DNS SWITCHER (ADMIN REQUIRED)", "TEK TIK DNS DEĞİŞTİRİCİ (YÖNETİCİ GEREKLİ)", "一键 DNS 切换（需管理员权限）");
            DrawText(g, adapTxt, _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);

            int dCols = availW >= Sf(600f) ? 3 : 2;
            float dGap = Sf(8f);
            float dw = (availW - dGap * (dCols - 1)) / dCols;
            float dh = Sf(62f);
            bool wide = dCols == 3;
            bool canDns = _isAdmin && !_isBusy && DnsStatus.ActiveAdapters.Count > 0;

            // Encrypted DNS (DoH) spans two columns with "Fastest" in the third; on narrow windows it takes a row of its own
            RectangleF dohR = new RectangleF(0, y, wide ? dw * 2 + dGap : availW, dh);
            if (dohR.Bottom >= -4 && dohR.Top <= ClientSize.Height + 4) DrawDohCard(g, dohR);
            if (wide)
                foreach (DnsPreset fp in DnsPresets)
                    if (fp.IsFastest)
                    {
                        RectangleF fr = new RectangleF(2 * (dw + dGap), y, dw, dh);
                        if (fr.Bottom >= -4 && fr.Top <= ClientSize.Height + 4) DrawDnsCard(g, fr, fp, canDns);
                        break;
                    }
            y += dh + Sf(8f);

            List<DnsPreset> grid = new List<DnsPreset>();
            foreach (DnsPreset gp in DnsPresets) if (!(wide && gp.IsFastest)) grid.Add(gp);
            for (int i = 0; i < grid.Count; i++)
            {
                int col = i % dCols;
                RectangleF dr = new RectangleF(col * (dw + dGap), y, dw, dh);
                if (dr.Bottom >= -4 && dr.Top <= ClientSize.Height + 4) DrawDnsCard(g, dr, grid[i], canDns);
                if (col == dCols - 1 || i == grid.Count - 1)
                    y += dh + Sf(8f);
            }

            return (int)Math.Ceiling(y + _scrollY + Sf(12f));
        }

        private void DrawDnsCard(Graphics g, RectangleF dr, DnsPreset p, bool canClick)
        {
            bool isAct = !p.IsFastest && string.Equals(DnsStatus.ActivePresetId, p.Id, StringComparison.OrdinalIgnoreCase);
            bool hov = canClick && IsHovered("dns_apply", p);
            DrawBox(g, dr, Sf(9f), hov ? ColCardHover : ColCard, isAct ? ColSafeBd : (hov ? ColBorderHover : ColBorder));
            if (canClick) AddZone(dr, "dns_apply", p);

            DrawText(g, p.GetName(_lang), _fTitle, isAct ? ColSafe : ColTextPrimary,
                new RectangleF(dr.X + Sf(10f), dr.Y + Sf(7f), dr.Width - Sf(20f), Sf(18f)), StringAlignment.Near);
            string ipLine = p.IsDhcp ? T("Automatic (DHCP)", "Otomatik (DHCP)", "自动获取 (DHCP)")
                          : p.IsFastest ? T("Cloudflare or Google", "Cloudflare veya Google", "Cloudflare 或 Google")
                          : p.PrimaryV4 + " / " + p.SecondaryV4 + (isAct && DnsStatus.DohActive ? "  ·  DoH" : "");
            DrawText(g, ipLine, _fSmall, isAct ? ColCyan : ColTextBody,
                new RectangleF(dr.X + Sf(10f), dr.Y + Sf(26f), dr.Width - Sf(20f), Sf(15f)), StringAlignment.Near);
            DrawText(g, p.GetTag(_lang), _fSmall, ColTextSecondary,
                new RectangleF(dr.X + Sf(10f), dr.Y + Sf(41f), dr.Width - Sf(20f), Sf(15f)), StringAlignment.Near);
        }

        /// <summary>Encrypted DNS (DoH) switch: the preference used for every DNS change, applied at once to the current provider.</summary>
        private void DrawDohCard(Graphics g, RectangleF cr)
        {
            bool supported = DnsStatus.DohSupported;
            bool canClick = supported && _isAdmin && !_isBusy;
            bool hov = canClick && IsHovered("dns_doh_toggle", null);
            DrawBox(g, cr, Sf(9f), hov ? ColCardHover : ColCard, DnsStatus.DohActive ? ColSafeBd : (hov ? ColBorderHover : ColBorder));
            if (canClick) AddZone(cr, "dns_doh_toggle", null);

            float tx = cr.X + Sf(14f);
            float rightEdge = cr.Right - Sf(70f);
            string title = T("Encrypted DNS (DNS over HTTPS)", "Şifreli DNS (DNS over HTTPS)", "加密 DNS（DNS over HTTPS）");
            float tw = Math.Max(Sf(40f), Math.Min(MeasureTight(g, title, _fTitle).Width + Sf(4f), rightEdge - tx - Sf(70f)));
            DrawTextTight(g, title, _fTitle, ColTextPrimary, new RectangleF(tx, cr.Y + Sf(9f), tw, Sf(20f)));
            if (!supported)
                DrawTag(g, tx + tw + Sf(8f), cr.Y + Sf(11f), T("NOT AVAILABLE", "MEVCUT DEĞİL", "不可用"), ColDangerBg, ColDangerBd, ColDanger, rightEdge);
            else if (DnsStatus.DohActive)
                DrawTag(g, tx + tw + Sf(8f), cr.Y + Sf(11f), T("ACTIVE", "AKTİF", "已启用"), ColSafeBg, ColSafeBd, ColSafe, rightEdge);
            string desc = !supported
                ? T("Needs Windows 11 or Server 2022; plain DNS is used.", "Windows 11 veya Server 2022 gerekir; normal DNS kullanılır.", "需要 Windows 11 或 Server 2022，将使用普通 DNS。")
                : T("Encrypts lookups to the provider you pick. Turn off on networks that block DoH.",
                    "Seçtiğiniz sağlayıcıya giden sorguları şifreler. DoH'u engelleyen ağlarda kapatın.",
                    "加密发往所选服务商的查询。在屏蔽 DoH 的网络中请关闭。");
            DrawText(g, desc, _fSub, ColTextSecondary, new RectangleF(tx, cr.Y + Sf(33f), rightEdge - tx, Sf(19f)), StringAlignment.Near);
            DrawToggleSwitch(g, new RectangleF(cr.Right - Sf(58f), cr.Y + (cr.Height - Sf(22f)) * 0.5f, Sf(42f), Sf(22f)), supported && DohPreference, !canClick);
        }

        /// <summary>Draws one Windows Update mode card and returns the y below it. style: 0 normal, 1 primary, 2 danger.</summary>
        private float DrawUpdateModeCard(Graphics g, RectangleF c, bool active, Color activeBd, string title, Color titleCol, string desc, string key, string btnText, int style, bool enabled)
        {
            DrawBox(g, c, Sf(11f), ColCard, active ? activeBd : ColBorder);
            float tw = Math.Min(MeasureTight(g, title, _fBig).Width + Sf(4f), c.Width - Sf(32f));
            DrawTextTight(g, title, _fBig, titleCol, new RectangleF(c.X + Sf(16f), c.Y + Sf(14f), tw, Sf(24f)));
            if (active)
                DrawTag(g, c.X + Sf(16f) + tw + Sf(8f), c.Y + Sf(18f), T("ACTIVE", "AKTİF", "当前"), ColSafeBg, ColSafeBd, ColSafe, c.Right - Sf(10f));
            DrawTextWrap(g, desc, _fSub, ColTextSecondary, new RectangleF(c.X + Sf(16f), c.Y + Sf(44f), c.Width - Sf(32f), c.Height - Sf(94f)));
            RectangleF btn = new RectangleF(c.X + Sf(16f), c.Bottom - Sf(42f), Math.Min(Sf(176f), c.Width - Sf(32f)), Sf(28f));
            if (style == 2) DrawDangerPillBtn(g, btn, btnText, IsHovered(key, null), enabled);
            else DrawPillBtn(g, btn, btnText, IsHovered(key, null), style == 1, enabled);
            if (enabled) AddZone(btn, key, null);
            return c.Bottom;
        }

        private float DrawUpdateToggleCard(Graphics g, float y, float availW, string key, string title, string desc, bool isOn)
        {
            float rowH = Sf(62f);
            RectangleF cr = new RectangleF(0, y, availW, rowH);
            bool hov = _isAdmin && !_isBusy && IsHovered(key, null);
            DrawBox(g, cr, Sf(9f), hov ? ColCardHover : ColCard, hov ? ColBorderHover : ColBorder);
            if (_isAdmin && !_isBusy) AddZone(cr, key, null);

            DrawText(g, title, _fTitle, ColTextPrimary, new RectangleF(cr.X + Sf(14f), cr.Y + Sf(10f), cr.Width - Sf(84f), Sf(20f)), StringAlignment.Near);
            DrawText(g, desc, _fSub, ColTextSecondary, new RectangleF(cr.X + Sf(14f), cr.Y + Sf(32f), cr.Width - Sf(84f), Sf(19f)), StringAlignment.Near);
            DrawToggleSwitch(g, new RectangleF(cr.Right - Sf(58f), cr.Y + (cr.Height - Sf(22f)) * 0.5f, Sf(42f), Sf(22f)), isOn, !_isAdmin);

            return y + rowH + Sf(8f);
        }

        // ==================== TAB 3: REPAIR & TOOLS ====================
        private int PaintRepairTab(Graphics g, float availW)
        {
            float y = -_scrollY;

            DrawText(g, string.Format(T("WINDOWS REPAIR & MAINTENANCE TOOLS ({0})", "WINDOWS ONARIM VE BAKIM ARAÇLARI ({0})", "Windows 修复与维护工具（{0} 项）"), Repairs.Count),
                _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);

            foreach (RepairActionItem rep in Repairs)
            {
                float rowH = Sf(62f);
                RectangleF cr = new RectangleF(0, y, availW, rowH);
                if (cr.Bottom >= -4 && cr.Top <= ClientSize.Height + 4)
                {
                    DrawBox(g, cr, Sf(9f), ColCard, ColBorder);

                    float tx = cr.X + Sf(14f);
                    float rightEdge = cr.Right - Sf(102f);
                    string title = rep.GetName(_lang);
                    SizeF tSz = MeasureTight(g, title, _fTitle);
                    float drawW = Math.Min(tSz.Width + Sf(4f), rightEdge - tx - Sf(80f));
                    DrawTextTight(g, title, _fTitle, ColTextPrimary, new RectangleF(tx, cr.Y + Sf(9f), drawW, Sf(20f)));

                    if (rep.RequiresAdmin)
                        DrawTag(g, tx + drawW + Sf(8f), cr.Y + Sf(11f), T("ADMIN", "YÖNETİCİ", "需管理员"), ColAmberBg, ColAmberBd, ColAmber, rightEdge);
                    else
                        DrawTag(g, tx + drawW + Sf(8f), cr.Y + Sf(11f), T("SAFE", "GÜVENLİ", "安全"), ColSafeBg, ColSafeBd, ColSafe, rightEdge);

                    DrawText(g, rep.GetDesc(_lang) + "  ·  " + rep.CommandHint, _fSub, ColTextSecondary,
                        new RectangleF(tx, cr.Y + Sf(33f), rightEdge - tx - Sf(8f), Sf(19f)), StringAlignment.Near);

                    bool canRun = !_isBusy && (!rep.RequiresAdmin || _isAdmin);
                    RectangleF btn = new RectangleF(cr.Right - Sf(90f), cr.Y + (cr.Height - Sf(28f)) * 0.5f, Sf(76f), Sf(28f));
                    DrawPillBtn(g, btn, T("Run", "Çalıştır", "运行"), IsHovered("repair_run", rep), false, canRun);
                    if (canRun) AddZone(btn, "repair_run", rep);
                }
                y += rowH + Sf(8f);
            }

            y += Sf(12f);
            DrawText(g, string.Format(T("WINDOWS FEATURES ({0}) · ENABLE / DISABLE WITH OFFICIAL TOOLS · ADMIN",
                "WINDOWS ÖZELLİKLERİ ({0}) · RESMİ ARAÇLARLA AÇ / KAPAT · YÖNETİCİ",
                "Windows 功能（{0} 项）· 使用官方工具启用 / 关闭 · 需管理员"), WinFeatures.Count),
                _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);

            foreach (WinFeatureItem feat in WinFeatures)
            {
                float fH = Sf(58f);
                RectangleF fr = new RectangleF(0, y, availW, fH);
                if (fr.Bottom >= -4 && fr.Top <= ClientSize.Height + 4)
                {
                    DrawBox(g, fr, Sf(9f), ColCard, feat.State == FeatureState.Enabled ? ColSafeBd : ColBorder);
                    float tx = fr.X + Sf(14f);
                    float rightEdge = fr.Right - Sf(178f);
                    string fTitle = feat.GetName(_lang);
                    float fDrawW = Math.Min(MeasureTight(g, fTitle, _fTitle).Width + Sf(4f), Math.Max(Sf(60f), rightEdge - tx - Sf(170f)));
                    DrawTextTight(g, fTitle, _fTitle, ColTextPrimary, new RectangleF(tx, fr.Y + Sf(8f), fDrawW, Sf(19f)));

                    string stTxt; Color sBg, sBd, sFg;
                    if (feat.State == FeatureState.Enabled) { stTxt = T("ON", "AÇIK", "已启用"); sBg = ColSafeBg; sBd = ColSafeBd; sFg = ColSafe; }
                    else if (feat.State == FeatureState.Disabled) { stTxt = T("OFF", "KAPALI", "未启用"); sBg = ColBtnBg; sBd = ColBtnBd; sFg = ColTextSecondary; }
                    else if (feat.State == FeatureState.Partial) { stTxt = T("PARTIAL", "KISMİ", "部分启用"); sBg = ColAmberBg; sBd = ColAmberBd; sFg = ColAmber; }
                    else if (feat.State == FeatureState.NotAvailable) { stTxt = T("NOT AVAILABLE", "MEVCUT DEĞİL", "不可用"); sBg = ColDangerBg; sBd = ColDangerBd; sFg = ColDanger; }
                    else
                    {
                        stTxt = !FeaturesReady ? T("CHECKING...", "DENETLENİYOR...", "检测中...")
                              : (_isAdmin ? T("UNKNOWN", "BİLİNMİYOR", "未知") : T("STATE NEEDS ADMIN", "DURUM İÇİN YÖNETİCİ", "需管理员查看"));
                        sBg = ColBtnBg; sBd = ColBtnBd; sFg = ColTextMuted;
                    }
                    float fTag = DrawTag(g, tx + fDrawW + Sf(8f), fr.Y + Sf(10f), stTxt, sBg, sBd, sFg, rightEdge);
                    if (feat.RebootRequired)
                        DrawTag(g, fTag, fr.Y + Sf(10f), T("REBOOT", "YENİDEN BAŞLAT", "需重启"), ColBtnBg, ColBtnBd, ColTextSecondary, rightEdge);
                    DrawText(g, feat.GetDesc(_lang) + "  ·  " + feat.FeatureHint, _fSub, ColTextSecondary, new RectangleF(tx, fr.Y + Sf(30f), rightEdge - tx, Sf(18f)), StringAlignment.Near);

                    bool canRun = !_isBusy && _isAdmin && feat.State != FeatureState.NotAvailable;
                    RectangleF bEn = new RectangleF(fr.Right - Sf(166f), fr.Y + (fr.Height - Sf(26f)) * 0.5f, Sf(76f), Sf(26f));
                    DrawPillBtn(g, bEn, T("Enable", "Etkinleştir", "启用"), IsHovered("feat_enable", feat), false, canRun);
                    if (canRun) AddZone(bEn, "feat_enable", feat);

                    RectangleF bDis = new RectangleF(fr.Right - Sf(84f), fr.Y + (fr.Height - Sf(26f)) * 0.5f, Sf(72f), Sf(26f));
                    DrawPillBtn(g, bDis, T("Disable", "Kapat", "关闭"), IsHovered("feat_disable", feat), false, canRun);
                    if (canRun) AddZone(bDis, "feat_disable", feat);
                }
                y += fH + Sf(8f);
            }

            y += Sf(12f);
            DrawText(g, string.Format(T("CLASSIC WINDOWS CONTROL PANELS ({0} · 1-CLICK LAUNCH)", "KLASİK WINDOWS YÖNETİM PANELLERİ ({0} · TEK TIK)", "经典 Windows 管理面板快捷入口（{0} 项）"), Shortcuts.Count),
                _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);

            int cols = availW >= Sf(640f) ? 5 : 3;
            float gap = Sf(8f);
            float sw = (availW - gap * (cols - 1)) / cols;
            float sh = Sf(40f);

            for (int i = 0; i < Shortcuts.Count; i++)
            {
                int col = i % cols;
                float x = col * (sw + gap);
                RectangleF sr = new RectangleF(x, y, sw, sh);
                if (sr.Bottom >= -4 && sr.Top <= ClientSize.Height + 4)
                {
                    ControlPanelShortcut sc = Shortcuts[i];
                    bool hov = IsHovered("shortcut_open", sc);
                    DrawBox(g, sr, Sf(8f), hov ? ColBtnHover : ColCard, hov ? ColSafeBd : ColBorder);
                    AddZone(sr, "shortcut_open", sc);
                    DrawText(g, sc.GetName(_lang), _fBtn, hov ? ColTextPrimary : ColTextBody, sr, StringAlignment.Center);
                }
                if (col == cols - 1 || i == Shortcuts.Count - 1)
                    y += sh + Sf(8f);
            }

            return (int)Math.Ceiling(y + _scrollY + Sf(10f));
        }

        // ==================== TAB 4: ADVANCED (OPTIONAL EXPERT TOOLS) ====================
        private int PaintAdvancedTab(Graphics g, float availW)
        {
            float y = -_scrollY;

            // Optional expert warning banner
            RectangleF banner = new RectangleF(0, y, availW, Sf(36f));
            DrawBox(g, banner, Sf(8f), ColAmberBg, ColAmberBd);
            string banTxt = !_isAdmin
                ? T("Optional Expert Tools — Click 'Admin ↗' for Defender/Edge/Store/BitLocker controls. Safe HKCU Registry Cleanup works without Admin.",
                    "İsteğe Bağlı Uzman Araçları — Defender/Edge/Store için 'Yönetici ↗' tıklayın. Güvenli HKCU Kayıt Defteri Temizliği yönetici gerektirmez.",
                    "可选高级工具 — 管理 Defender / Edge / 应用商店需点击右上角「管理员 ↗」；安全注册表清理无需管理员权限。")
                : T("Optional Expert Tools — Excluded from Recommended Preset. Every action asks confirmation & offers 1-click Restore or .reg backup.",
                    "İsteğe Bağlı Uzman Araçları — Önerilen ayarlara dahil değildir. Her işlem onay ister ve tek tıkla geri yükleme / .reg yedeği sunar.",
                    "可选高级工具 — 不会随一键推荐自动开启；每项操作均需二次确认，并提供一键恢复或 .reg 自动备份。");
            DrawText(g, banTxt, _fSub, ColAmber, new RectangleF(banner.X + Sf(14f), banner.Y, banner.Width - Sf(28f), banner.Height), StringAlignment.Near);
            y += Sf(44f);

            float cardH = Sf(94f);

            // --- CARD 1: WINDOWS DEFENDER POLICY ---
            RectangleF c1 = new RectangleF(0, y, availW, cardH);
            if (c1.Bottom >= -4 && c1.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, c1, Sf(10f), ColCard, ColBorder);
                float tx = c1.X + Sf(16f);
                float maxX = c1.Right - Sf(16f);
                string t1 = T("Windows Defender Real-Time Protection", "Windows Defender Gerçek Zamanlı Koruma", "Windows Defender 实时保护策略");
                float w1 = Math.Min(MeasureTight(g, t1, _fTitle).Width + Sf(4f), Sf(360f));
                DrawTextTight(g, t1, _fTitle, ColTextPrimary, new RectangleF(tx, c1.Y + Sf(9f), w1, Sf(19f)));
                float nx = DrawTag(g, tx + w1 + Sf(8f), c1.Y + Sf(10f), T("EXPERT", "UZMAN", "高级"), ColAmberBg, ColAmberBd, ColAmber, maxX);
                nx = DrawTag(g, nx, c1.Y + Sf(10f), T("ADMIN", "YÖNETİCİ", "需管理员"), ColAmberBg, ColAmberBd, ColAmber, maxX);

                if (AdvStatus.DefenderRealTimeEnabled)
                {
                    nx = DrawTag(g, nx, c1.Y + Sf(10f), T("ACTIVE", "AKTİF", "运行中"), ColSafeBg, ColSafeBd, ColSafe, maxX);
                    if (AdvStatus.DefenderTamperProtected)
                        DrawTag(g, nx, c1.Y + Sf(10f), T("TAMPER PROTECTION ON", "KURCALAMA KORUMASI AÇIK", "篡改保护已开启"), ColCyanBg, ColCyanBd, ColCyan, maxX);
                }
                else
                {
                    DrawTag(g, nx, c1.Y + Sf(10f), T("POLICY DISABLED", "DEVRE DIŞI", "策略已禁用"), ColDangerBg, ColDangerBd, ColDanger, maxX);
                }

                string d1 = T(
                    "Applies official Group Policy & MpPreference. Never bypasses Tamper Protection — turn it off in Windows Security first if active.",
                    "Resmi Grup İlkesi ve MpPreference kullanır. Kurcalama Koruması açıksa önce Windows Güvenliği'nden kapatmanız gerekir.",
                    "使用微软官方组策略与 MpPreference 控制；绝不绕过防篡改机制，若篡改保护开启请先在 Windows 安全中心手动关闭。");
                DrawText(g, d1, _fSub, ColTextSecondary, new RectangleF(tx, c1.Y + Sf(32f), c1.Width - Sf(32f), Sf(17f)), StringAlignment.Near);

                float by = c1.Bottom - Sf(36f);
                float bx = tx;
                RectangleF bDefDis = new RectangleF(bx, by, Sf(188f), Sf(26f));
                DrawDangerPillBtn(g, bDefDis, T("Disable Defender Policy", "Defender'ı Devre Dışı Bırak", "禁用 Defender 策略"), IsHovered("adv_def_disable", null), !_isBusy && _isAdmin);
                if (!_isBusy && _isAdmin) AddZone(bDefDis, "adv_def_disable", null);
                bx = bDefDis.Right + Sf(8f);

                RectangleF bDefRes = new RectangleF(bx, by, Sf(152f), Sf(26f));
                DrawPillBtn(g, bDefRes, T("Restore Defender", "Defender'ı Geri Aç", "恢复 Defender 保护"), IsHovered("adv_def_restore", null), !AdvStatus.DefenderRealTimeEnabled, !_isBusy && _isAdmin);
                if (!_isBusy && _isAdmin) AddZone(bDefRes, "adv_def_restore", null);
                bx = bDefRes.Right + Sf(8f);

                RectangleF bDefSec = new RectangleF(bx, by, Sf(166f), Sf(26f));
                DrawPillBtn(g, bDefSec, T("Windows Security ↗", "Windows Güvenliği ↗", "打开安全中心 ↗"), IsHovered("adv_def_security", null), false, true);
                AddZone(bDefSec, "adv_def_security", null);
            }
            y += cardH + Sf(8f);

            // --- CARD 2: MICROSOFT EDGE ---
            RectangleF c2 = new RectangleF(0, y, availW, cardH);
            if (c2.Bottom >= -4 && c2.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, c2, Sf(10f), ColCard, ColBorder);
                float tx = c2.X + Sf(16f);
                float maxX = c2.Right - Sf(16f);
                string t2 = T("Microsoft Edge Browser", "Microsoft Edge Tarayıcısı", "Microsoft Edge 浏览器");
                float w2 = Math.Min(MeasureTight(g, t2, _fTitle).Width + Sf(4f), Sf(280f));
                DrawTextTight(g, t2, _fTitle, ColTextPrimary, new RectangleF(tx, c2.Y + Sf(9f), w2, Sf(19f)));
                float nx = DrawTag(g, tx + w2 + Sf(8f), c2.Y + Sf(10f), T("EXPERT", "UZMAN", "高级"), ColAmberBg, ColAmberBd, ColAmber, maxX);
                nx = DrawTag(g, nx, c2.Y + Sf(10f), T("ADMIN", "YÖNETİCİ", "需管理员"), ColAmberBg, ColAmberBd, ColAmber, maxX);

                if (AdvStatus.EdgeInstalled)
                {
                    string verTxt = !string.IsNullOrEmpty(AdvStatus.EdgeVersion) ? (" " + AdvStatus.EdgeVersion) : "";
                    DrawTag(g, nx, c2.Y + Sf(10f), T("INSTALLED", "KURULU", "已安装") + verTxt, ColCyanBg, ColCyanBd, ColCyan, maxX);
                }
                else
                {
                    DrawTag(g, nx, c2.Y + Sf(10f), T("REMOVED", "KALDIRILDI", "已卸载"), ColSafeBg, ColSafeBd, ColSafe, maxX);
                }

                string d2 = T(
                    "Uses Edge's official setup.exe / WinGet to remove or reinstall Microsoft Edge. Leaves Edge WebView2 Runtime 100% intact.",
                    "Edge'i resmi setup.exe / WinGet ile kaldırır veya yeniden kurar. Windows uygulamaları için Edge WebView2'ye kesinlikle dokunmaz.",
                    "调用微软官方安装程序 / WinGet 卸载或重装 Edge 浏览器，完整保留 Edge WebView2 运行时，不影响其他应用。");
                DrawText(g, d2, _fSub, ColTextSecondary, new RectangleF(tx, c2.Y + Sf(32f), c2.Width - Sf(32f), Sf(17f)), StringAlignment.Near);

                float by = c2.Bottom - Sf(36f);
                float bx = tx;
                bool canRemEdge = !_isBusy && _isAdmin && AdvStatus.EdgeInstalled;
                RectangleF bEdgeRem = new RectangleF(bx, by, Sf(156f), Sf(26f));
                DrawDangerPillBtn(g, bEdgeRem, T("Remove Edge", "Edge'i Kaldır", "卸载 Edge 浏览器"), IsHovered("adv_edge_remove", null), canRemEdge);
                if (canRemEdge) AddZone(bEdgeRem, "adv_edge_remove", null);
                bx = bEdgeRem.Right + Sf(8f);

                bool canInstEdge = !_isBusy && WingetOk;
                RectangleF bEdgeInst = new RectangleF(bx, by, Sf(186f), Sf(26f));
                DrawPillBtn(g, bEdgeInst, T("Reinstall Edge (WinGet)", "Edge'i Yeniden Kur", "重装 Edge (WinGet)"), IsHovered("adv_edge_reinstall", null), !AdvStatus.EdgeInstalled, canInstEdge);
                if (canInstEdge) AddZone(bEdgeInst, "adv_edge_reinstall", null);
            }
            y += cardH + Sf(8f);

            // --- CARD 3: MICROSOFT STORE ---
            RectangleF c3 = new RectangleF(0, y, availW, cardH);
            if (c3.Bottom >= -4 && c3.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, c3, Sf(10f), ColCard, ColBorder);
                float tx = c3.X + Sf(16f);
                float maxX = c3.Right - Sf(16f);
                string t3 = T("Microsoft Store", "Microsoft Store (Mağaza)", "Microsoft Store 应用商店");
                float w3 = Math.Min(MeasureTight(g, t3, _fTitle).Width + Sf(4f), Sf(280f));
                DrawTextTight(g, t3, _fTitle, ColTextPrimary, new RectangleF(tx, c3.Y + Sf(9f), w3, Sf(19f)));
                float nx = DrawTag(g, tx + w3 + Sf(8f), c3.Y + Sf(10f), T("EXPERT", "UZMAN", "高级"), ColAmberBg, ColAmberBd, ColAmber, maxX);
                nx = DrawTag(g, nx, c3.Y + Sf(10f), T("ADMIN", "YÖNETİCİ", "需管理员"), ColAmberBg, ColAmberBd, ColAmber, maxX);

                if (AdvStatus.StoreInstalled)
                    DrawTag(g, nx, c3.Y + Sf(10f), T("INSTALLED", "KURULU", "已安装"), ColCyanBg, ColCyanBd, ColCyan, maxX);
                else
                    DrawTag(g, nx, c3.Y + Sf(10f), T("REMOVED", "KALDIRILDI", "已卸载"), ColSafeBg, ColSafeBd, ColSafe, maxX);

                string d3 = T(
                    "Removes Microsoft.WindowsStore via official Appx cmdlet or restores it cleanly with Microsoft's wsreset -i. WinGet stays intact.",
                    "Resmi Appx komutuyla Microsoft Store'u kaldırır veya wsreset -i ile eksiksiz geri kurar. WinGet zarar görmez.",
                    "通过官方 Appx 命令卸载微软商店，或使用微软内置 wsreset -i 一键重装；不影响 WinGet 软件包管理器。");
                DrawText(g, d3, _fSub, ColTextSecondary, new RectangleF(tx, c3.Y + Sf(32f), c3.Width - Sf(32f), Sf(17f)), StringAlignment.Near);

                float by = c3.Bottom - Sf(36f);
                float bx = tx;
                bool canRemSt = !_isBusy && _isAdmin && AdvStatus.StoreInstalled;
                RectangleF bStRem = new RectangleF(bx, by, Sf(156f), Sf(26f));
                DrawDangerPillBtn(g, bStRem, T("Remove Store", "Store'u Kaldır", "卸载微软商店"), IsHovered("adv_store_remove", null), canRemSt);
                if (canRemSt) AddZone(bStRem, "adv_store_remove", null);
                bx = bStRem.Right + Sf(8f);

                bool canInstSt = !_isBusy;
                RectangleF bStInst = new RectangleF(bx, by, Sf(198f), Sf(26f));
                DrawPillBtn(g, bStInst, T("Reinstall Store (wsreset -i)", "Store'u Geri Kur (wsreset)", "重装微软商店 (wsreset -i)"), IsHovered("adv_store_reinstall", null), !AdvStatus.StoreInstalled, canInstSt);
                if (canInstSt) AddZone(bStInst, "adv_store_reinstall", null);
            }
            y += cardH + Sf(8f);

            // --- CARD 3b: BITLOCKER ---
            RectangleF cb = new RectangleF(0, y, availW, cardH);
            if (cb.Bottom >= -4 && cb.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, cb, Sf(10f), ColCard, ColBorder);
                float tx = cb.X + Sf(16f);
                float maxX = cb.Right - Sf(16f);
                string tb = T("BitLocker Drive Encryption (system drive)", "BitLocker Sürücü Şifrelemesi (sistem sürücüsü)", "BitLocker 驱动器加密（系统盘）");
                float wb = Math.Min(MeasureTight(g, tb, _fTitle).Width + Sf(4f), Sf(360f));
                DrawTextTight(g, tb, _fTitle, ColTextPrimary, new RectangleF(tx, cb.Y + Sf(9f), wb, Sf(19f)));
                float nx = DrawTag(g, tx + wb + Sf(8f), cb.Y + Sf(10f), T("EXPERT", "UZMAN", "高级"), ColAmberBg, ColAmberBd, ColAmber, maxX);
                nx = DrawTag(g, nx, cb.Y + Sf(10f), T("ADMIN", "YÖNETİCİ", "需管理员"), ColAmberBg, ColAmberBd, ColAmber, maxX);

                int conv = AdvStatus.BitLockerConversion;
                string pct = AdvStatus.BitLockerPercent >= 0 ? " " + AdvStatus.BitLockerPercent + "%" : "";
                if (conv == 0) nx = DrawTag(g, nx, cb.Y + Sf(10f), T("NOT ENCRYPTED", "ŞİFRELİ DEĞİL", "未加密"), ColSafeBg, ColSafeBd, ColSafe, maxX);
                else if (conv == 1) nx = DrawTag(g, nx, cb.Y + Sf(10f), T("ENCRYPTED", "ŞİFRELİ", "已加密"), ColCyanBg, ColCyanBd, ColCyan, maxX);
                else if (conv == 2) nx = DrawTag(g, nx, cb.Y + Sf(10f), T("ENCRYPTING", "ŞİFRELENİYOR", "加密中") + pct, ColCyanBg, ColCyanBd, ColCyan, maxX);
                else if (conv == 3) nx = DrawTag(g, nx, cb.Y + Sf(10f), T("DECRYPTING", "ŞİFRE ÇÖZÜLÜYOR", "解密中") + pct, ColAmberBg, ColAmberBd, ColAmber, maxX);
                else if (conv == 4 || conv == 5) nx = DrawTag(g, nx, cb.Y + Sf(10f), T("PAUSED", "DURAKLATILDI", "已暂停") + pct, ColAmberBg, ColAmberBd, ColAmber, maxX);
                else nx = DrawTag(g, nx, cb.Y + Sf(10f), _isAdmin ? T("STATUS UNKNOWN", "DURUM BİLİNMİYOR", "状态未知") : T("STATUS NEEDS ADMIN", "DURUM İÇİN YÖNETİCİ", "需管理员查看"), ColBtnBg, ColBtnBd, ColTextMuted, maxX);
                if (AdvStatus.BitLockerAutoEncryptBlocked)
                    DrawTag(g, nx, cb.Y + Sf(10f), T("AUTO-ENCRYPTION BLOCKED", "OTO ŞİFRELEME ENGELLİ", "已阻止自动加密"), ColBtnBg, ColBtnBd, ColTextSecondary, maxX);

                string db = T(
                    "Decrypts C: with manage-bde -off (runs in the background) and blocks automatic Device Encryption. Save your recovery key first.",
                    "C: sürücüsünün şifresini manage-bde -off ile çözer (arka planda sürer) ve otomatik Cihaz Şifrelemesini engeller. Önce kurtarma anahtarınızı saklayın.",
                    "使用 manage-bde -off 解密 C: 盘（后台进行）并阻止自动设备加密。请先备份恢复密钥。");
                DrawText(g, db, _fSub, ColTextSecondary, new RectangleF(tx, cb.Y + Sf(32f), cb.Width - Sf(32f), Sf(17f)), StringAlignment.Near);

                float by = cb.Bottom - Sf(36f);
                bool canBl = !_isBusy && _isAdmin;
                RectangleF bBlOff = new RectangleF(tx, by, Sf(176f), Sf(26f));
                DrawDangerPillBtn(g, bBlOff, T("Turn Off BitLocker", "BitLocker'ı Kapat", "关闭 BitLocker"), IsHovered("adv_bl_disable", null), canBl);
                if (canBl) AddZone(bBlOff, "adv_bl_disable", null);
                RectangleF bBlOn = new RectangleF(bBlOff.Right + Sf(8f), by, Sf(196f), Sf(26f));
                DrawPillBtn(g, bBlOn, T("Allow BitLocker Again", "BitLocker'a Yeniden İzin Ver", "重新允许 BitLocker"), IsHovered("adv_bl_allow", null), false, canBl);
                if (canBl) AddZone(bBlOn, "adv_bl_allow", null);
            }
            y += cardH + Sf(8f);

            // --- CARD 4: SAFE BACKUP-FIRST REGISTRY CLEANUP ---
            float regH = Sf(114f);
            RectangleF c4 = new RectangleF(0, y, availW, regH);
            if (c4.Bottom >= -4 && c4.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, c4, Sf(10f), ColCard, RegScan.Scanned && RegScan.TotalCount > 0 ? ColSafeBd : ColBorder);
                float tx = c4.X + Sf(16f);
                float maxX = c4.Right - Sf(16f);
                string t4 = T("Safe Registry Cleanup (HKCU)", "Güvenli Kayıt Defteri Temizliği (HKCU)", "安全注册表清理（自动 .reg 备份）");
                float w4 = Math.Min(MeasureTight(g, t4, _fTitle).Width + Sf(4f), Sf(340f));
                DrawTextTight(g, t4, _fTitle, ColTextPrimary, new RectangleF(tx, c4.Y + Sf(9f), w4, Sf(19f)));
                float nx = DrawTag(g, tx + w4 + Sf(8f), c4.Y + Sf(10f), T("SAFE", "GÜVENLİ", "安全"), ColSafeBg, ColSafeBd, ColSafe, maxX);
                nx = DrawTag(g, nx, c4.Y + Sf(10f), T("AUTO .REG BACKUP", "OTO .REG YEDEK", "自动 .reg 备份"), ColCyanBg, ColCyanBd, ColCyan, maxX);

                if (RegScan.Scanned)
                {
                    string cntTag = RegScan.TotalCount > 0
                        ? string.Format(T("{0} STALE FOUND", "{0} KALINTI", "发现 {0} 项"), RegScan.TotalCount)
                        : T("CLEAN", "TEMİZ", "已洁净");
                    DrawTag(g, nx, c4.Y + Sf(10f), cntTag,
                        RegScan.TotalCount > 0 ? ColAmberBg : ColSafeBg,
                        RegScan.TotalCount > 0 ? ColAmberBd : ColSafeBd,
                        RegScan.TotalCount > 0 ? ColAmber : ColSafe, maxX);
                }

                string d4 = T(
                    "Scans dead local .exe refs in MuiCache, AppCompat Store, AppSwitched & RunMRU/TypedPaths. Never touches CLSID, drivers, or USB drives.",
                    "MuiCache, AppCompat, AppSwitched silinmiş .exe kayıtları ve RunMRU/TypedPaths tarar. CLSID, sürücü veya harici disklere dokunmaz.",
                    "仅扫描 MuiCache、AppCompat、AppSwitched 失效本地程序残留及 RunMRU/TypedPaths 历史，绝不触碰 CLSID、驱动或系统服务。");
                DrawText(g, d4, _fSub, ColTextSecondary, new RectangleF(tx, c4.Y + Sf(32f), c4.Width - Sf(32f), Sf(17f)), StringAlignment.Near);

                string summary = RegScan.Scanned
                    ? string.Format(
                        T("Scan Result — MuiCache: {0}  ·  AppCompat: {1}  ·  AppSwitched: {2}  ·  RunMRU / TypedPaths: {3}   (Total: {4})",
                          "Tarama Sonucu — MuiCache: {0}  ·  AppCompat: {1}  ·  AppSwitched: {2}  ·  RunMRU / TypedPaths: {3}   (Toplam: {4})",
                          "扫描结果 — MuiCache: {0}  ·  AppCompat: {1}  ·  AppSwitched: {2}  ·  运行/路径历史: {3}   （共 {4} 项）"),
                        RegScan.MuiCacheCount, RegScan.AppCompatCount, RegScan.AppSwitchedCount, RegScan.MruCount, RegScan.TotalCount)
                    : T("Click 'Scan Registry' for a read-only check. 'Backup & Clean' saves a double-click restorable .reg file first.",
                        "Salt okunur tarama için 'Kayıt Defterini Tara' tıklayın. 'Yedekle ve Temizle' önce geri yüklenebilir .reg yedeği alır.",
                        "点击「扫描注册表」进行只读检查；「备份并清理」会先导出可双击还原的标准 .reg 备份文件。");
                DrawText(g, summary, _fSmall, RegScan.Scanned ? ColCyan : ColTextMuted,
                    new RectangleF(tx, c4.Y + Sf(52f), c4.Width - Sf(32f), Sf(16f)), StringAlignment.Near);

                float by = c4.Bottom - Sf(36f);
                float bx = tx;
                RectangleF bRegScan = new RectangleF(bx, by, Sf(148f), Sf(26f));
                DrawPillBtn(g, bRegScan, T("Scan Registry", "Kayıt Defterini Tara", "扫描注册表"), IsHovered("adv_reg_scan", null), false, !_isBusy);
                if (!_isBusy) AddZone(bRegScan, "adv_reg_scan", null);
                bx = bRegScan.Right + Sf(8f);

                bool canClean = !_isBusy && RegScan.Scanned && RegScan.TotalCount > 0;
                string clnLbl = RegScan.TotalCount > 0
                    ? string.Format(T("Backup & Clean ({0})", "Yedekle & Temizle ({0})", "备份并清理 ({0})"), RegScan.TotalCount)
                    : T("Backup & Clean", "Yedekle & Temizle", "备份并清理");
                RectangleF bRegClean = new RectangleF(bx, by, Sf(178f), Sf(26f));
                DrawPillBtn(g, bRegClean, clnLbl, IsHovered("adv_reg_clean", null), canClean, canClean);
                if (canClean) AddZone(bRegClean, "adv_reg_clean", null);
                bx = bRegClean.Right + Sf(8f);

                RectangleF bBackups = new RectangleF(bx, by, Sf(164f), Sf(26f));
                DrawPillBtn(g, bBackups, T("Open Backups Folder", "Yedek Klasörünü Aç", "打开备份目录"), IsHovered("adv_open_backups", null), false, true);
                AddZone(bBackups, "adv_open_backups", null);
            }
            y += regH + Sf(6f);

            return (int)Math.Ceiling(y + _scrollY + Sf(6f));
        }

        private void DrawDangerPillBtn(Graphics g, RectangleF r, string text, bool hovered, bool enabled)
        {
            Color bg, bd, fg;
            if (!enabled) { bg = ColCard; bd = Color.FromArgb(34, 42, 54); fg = ColTextMuted; }
            else { bg = hovered ? ColDangerHover : ColDangerBg; bd = hovered ? ColDanger : ColDangerBd; fg = ColDanger; }
            DrawBox(g, r, Sf(7f), bg, bd);
            DrawText(g, text, _fBtn, fg, r, StringAlignment.Center);
        }

        // ==================== TAB 6: MICROWIN (LEAN WINDOWS 11 ISO) ====================
        private string Gb(long bytes)
        {
            double v = Math.Max(0, bytes) / (double)MicroWinEngine.GB;
            return v.ToString(v >= 100 ? "0" : "0.0", Loc.Culture(_lang)) + " GB";
        }

        private void MicroWinOptionText(string id, out string title, out string desc)
        {
            MicroWinOptions o = MicroWin.Options;
            switch (id)
            {
                case "apps":
                    title = T("Remove preinstalled apps", "Önyüklü uygulamaları kaldır", "移除预装应用");
                    desc = string.Format(T("Up to {0} promo & sponsored apps — the Debloat tab's safe list", "En fazla {0} tanıtım ve sponsorlu uygulama — Bloatware güvenli listesi", "最多 {0} 款推广应用 — 与“内置精简”页的安全列表相同"), MicroWinState.AppCount);
                    break;
                case "legacy":
                    title = T("Remove legacy components", "Eski bileşenleri kaldır", "移除旧版组件");
                    desc = T("Internet Explorer, WordPad, Steps Recorder, old Media Player…", "Internet Explorer, WordPad, Adım Kaydedici, eski Media Player…", "IE、写字板、步骤记录器、旧版媒体播放器等");
                    break;
                case "recall":
                    title = T("Turn off Recall", "Recall'u kapat", "关闭 Recall");
                    desc = T("Turns off the AI snapshot feature and blocks it by policy", "Yapay zekâ ekran kaydı özelliği kapanır, ilkeyle engellenir", "关闭 AI 快照功能并通过策略禁止");
                    break;
                case "onedrive":
                    title = T("No automatic OneDrive", "OneDrive otomatik kurulmasın", "不自动安装 OneDrive");
                    desc = T("New users don't get OneDrive installed at first sign-in", "Yeni kullanıcılara ilk girişte OneDrive kurulmaz", "新用户首次登录时不会安装 OneDrive");
                    break;
                case "sponsored":
                    title = T("Block sponsored apps & tips", "Sponsorlu uygulama ve önerileri engelle", "阻止推广应用与提示");
                    desc = T("No silent game installs, new Outlook, Dev Home or suggestions", "Sessiz oyun kurulumu, yeni Outlook, Dev Home ve öneri yok", "不静默安装游戏、新版 Outlook、Dev Home，无推荐");
                    break;
                case "bypass":
                    title = T("Skip hardware & internet checks", "Donanım ve internet şartını atla", "跳过硬件与联网检查");
                    desc = T("Installs without TPM 2.0, Secure Boot, 4 GB RAM or internet", "TPM 2.0, Güvenli Önyükleme, 4 GB RAM, internet gerekmez", "无需 TPM 2.0、安全启动、4 GB 内存或联网");
                    break;
                case "bitlocker":
                    title = T("No automatic BitLocker encryption", "Otomatik BitLocker şifrelemesi olmasın", "不自动启用 BitLocker 加密");
                    desc = T("Windows won't encrypt the drive by itself during setup", "Windows kurulumda diski kendiliğinden şifrelemez", "安装期间 Windows 不会自动加密磁盘");
                    break;
                case "reserved":
                    title = T("Turn off reserved storage", "Ayrılmış depolamayı kapat", "关闭保留存储");
                    desc = T("Frees the ~7 GB that Windows keeps aside for updates", "Güncellemeler için ayrılan ~7 GB alan serbest kalır", "释放为更新预留的约 7 GB 空间");
                    break;
                case "privacy":
                    title = T("Skip setup questions", "Kurulum sorularını atla", "跳过设置问题");
                    desc = T("Hides the license and privacy pages; privacy options off", "Lisans ve gizlilik sayfaları atlanır; gizlilik seçenekleri kapalı", "跳过许可与隐私页面，隐私选项全部关闭");
                    break;
                case "account":
                    title = T("Create a local account", "Yerel hesap oluştur", "创建本地账户");
                    desc = o.LocalAccount
                        ? string.Format(T("“{0}” · administrator · no Microsoft account needed", "“{0}” · yönetici · Microsoft hesabı gerekmez", "“{0}” · 管理员 · 无需微软账户"), o.UserName)
                        : T("An administrator account instead of a Microsoft account", "Microsoft hesabı yerine yerel yönetici hesabı", "使用本地管理员账户代替微软账户");
                    break;
                case "winforge":
                    title = T("Add WinForge to the new system", "Yeni sisteme WinForge ekle", "在新系统中加入 WinForge");
                    desc = string.Format(T("WinForge {0} on the desktop and in Start after setup", "WinForge {0} kurulumdan sonra masaüstünde ve Başlat'ta", "安装后 WinForge {0} 位于桌面和开始菜单"), AppInfo.Version);
                    break;
                case "drivers":
                    title = T("Add drivers from a folder", "Klasörden sürücü ekle", "从文件夹添加驱动");
                    desc = !string.IsNullOrEmpty(o.DriverFolder) ? o.DriverFolder
                        : T("Storage, network or chipset drivers (.inf) Windows lacks", "Windows'ta olmayan depolama, ağ, yonga seti sürücüleri (.inf)", "Windows 缺少的存储、网卡或芯片组驱动 (.inf)");
                    break;
                case "pcdrivers":
                    title = T("Add this PC's drivers", "Bu bilgisayarın sürücülerini ekle", "加入本机驱动程序");
                    desc = T("Copies the drivers installed on this PC into the new Windows", "Bu bilgisayarda kurulu sürücüler yeni Windows'a kopyalanır", "将本机已安装的驱动复制到新系统");
                    break;
                default:
                    title = T("Shrink the image", "Görüntüyü küçült", "压缩映像");
                    desc = T("Component cleanup: smaller ISO, up to ~30 minutes longer", "Bileşen temizliği: daha küçük ISO, en fazla ~30 dakika daha uzun", "组件清理：ISO 更小，最多额外耗时约 30 分钟");
                    break;
            }
        }

        private static string CommonImagePrefix(List<WimImageInfo> images)
        {
            const string p = "Windows 11 ";
            foreach (WimImageInfo im in images)
                if (!im.Title.StartsWith(p, StringComparison.OrdinalIgnoreCase) || im.Title.Length <= p.Length) return "";
            return p;
        }

        private int PaintMicroWinTab(Graphics g, float availW)
        {
            MicroWinState mw = MicroWin;
            MicroWinOptions o = mw.Options;
            WimImageInfo sel = mw.Selected;
            bool can = !_isBusy && !mw.Reading;
            float pad = Sf(14f);
            float y = -_scrollY;

            DrawText(g, T("MICROWIN · YOUR OWN LEAN WINDOWS 11 ISO", "MICROWIN · KENDİ SADE WINDOWS 11 ISO'NUZ", "MICROWIN · 制作您自己的精简 Windows 11 ISO"),
                _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(22f);
            DrawText(g, T("Takes an official Microsoft ISO, removes the clutter and builds a new bootable ISO. This PC is not changed.",
                          "Resmi Microsoft ISO'sundaki gereksizleri ayıklar ve yeni, önyüklenebilir bir ISO oluşturur. Bu bilgisayar değişmez.",
                          "基于微软官方 ISO，移除冗余内容并生成新的可启动 ISO。不会更改本机。"),
                _fSub, ColTextSecondary, new RectangleF(Sf(2f), y, availW, Sf(18f)), StringAlignment.Near);
            y += Sf(28f);

            // 1 · source ISO
            float h1 = Sf(66f);
            RectangleF c1 = new RectangleF(0, y, availW, h1);
            if (c1.Bottom >= -4 && c1.Top <= ClientSize.Height + 4)
            {
                bool good = sel != null && mw.Error.Length == 0;
                DrawBox(g, c1, Sf(9f), ColCard, good ? ColSafeBd : (mw.Error.Length > 0 ? ColDangerBd : ColBorder));
                RectangleF bPick = new RectangleF(c1.Right - pad - Sf(112f), c1.Y + (h1 - Sf(28f)) * 0.5f, Sf(112f), Sf(28f));
                DrawPillBtn(g, bPick, T("Choose ISO…", "ISO Seç…", "选择 ISO…"), IsHovered("mw_pick_iso", null), string.IsNullOrEmpty(o.IsoPath), can);
                if (can) AddZone(bPick, "mw_pick_iso", null);
                RectangleF bDl = new RectangleF(bPick.X - Sf(8f) - Sf(162f), bPick.Y, Sf(162f), Sf(28f));
                DrawPillBtn(g, bDl, T("Download from Microsoft ↗", "Microsoft'tan İndir ↗", "从微软官网下载 ↗"), IsHovered("mw_download", null), false, true);
                AddZone(bDl, "mw_download", null);

                float tx = c1.X + pad, right = bDl.X - Sf(12f);
                DrawTextTight(g, T("1 · Windows 11 ISO", "1 · Windows 11 ISO", "1 · Windows 11 ISO"), _fTitle, ColTextPrimary, new RectangleF(tx, c1.Y + Sf(10f), right - tx, Sf(20f)));
                string sub; Color subCol = ColTextSecondary;
                if (mw.Reading) sub = T("Reading the editions in the ISO…", "ISO'daki sürümler okunuyor…", "正在读取 ISO 中的版本…");
                else if (mw.Error.Length > 0) { sub = mw.Error; subCol = ColDanger; }
                else if (!string.IsNullOrEmpty(o.IsoPath)) { sub = mw.IsoName + "  ·  " + Gb(mw.IsoBytes); subCol = ColTextBody; }
                else sub = T("Download the Windows 11 (x64) ISO from Microsoft, then choose the file here.",
                             "Windows 11 (x64) ISO'sunu Microsoft'tan indirin, sonra dosyayı burada seçin.",
                             "请先从微软官网下载 Windows 11 (x64) ISO，然后在此选择该文件。");
                DrawText(g, sub, _fSub, subCol, new RectangleF(tx, c1.Y + Sf(35f), right - tx, Sf(20f)), StringAlignment.Near);
            }
            y += h1 + Sf(8f);

            // 2 · edition
            if (mw.Images.Count > 0)
            {
                string prefix = CommonImagePrefix(mw.Images);
                float chipH = Sf(28f), gap = Sf(8f), cx0 = pad, cx1 = availW - pad;
                List<RectangleF> chips = new List<RectangleF>();
                List<string> labels = new List<string>();
                float cx = cx0, cy = 0f;
                foreach (WimImageInfo im in mw.Images)
                {
                    string lbl = im.Title.Substring(prefix.Length);
                    float w = Math.Min(cx1 - cx0, MeasureTight(g, lbl, _fBtn).Width + Sf(26f));
                    if (cx > cx0 && cx + w > cx1) { cx = cx0; cy += chipH + gap; }
                    chips.Add(new RectangleF(cx, cy, w, chipH));
                    labels.Add(lbl);
                    cx += w + gap;
                }
                float chipsTop = Sf(38f);
                float h2 = chipsTop + cy + chipH + Sf(36f);
                RectangleF c2 = new RectangleF(0, y, availW, h2);
                if (c2.Bottom >= -4 && c2.Top <= ClientSize.Height + 4)
                {
                    DrawBox(g, c2, Sf(9f), ColCard, ColBorder);
                    string head = T("2 · Edition", "2 · Sürüm", "2 · 版本") + (prefix.Length > 0 ? "  ·  " + prefix.Trim() : "");
                    DrawTextTight(g, head, _fTitle, ColTextPrimary, new RectangleF(pad, c2.Y + Sf(10f), availW - pad * 2f, Sf(20f)));
                    for (int i = 0; i < chips.Count; i++)
                    {
                        WimImageInfo im = mw.Images[i];
                        RectangleF r = new RectangleF(chips[i].X, c2.Y + chipsTop + chips[i].Y, chips[i].Width, chipH);
                        bool isSel = sel != null && im.Index == sel.Index;
                        bool ok = im.Supported && can;
                        if (isSel)
                        {
                            DrawBox(g, r, Sf(7f), ColCyanBg, ColCyan);
                            DrawText(g, labels[i], _fBtn, ColCyan, r, StringAlignment.Center);
                        }
                        else DrawPillBtn(g, r, labels[i], IsHovered("mw_edition", im), false, ok);
                        if (ok && !isSel) AddZone(r, "mw_edition", im);
                    }
                    string info = sel == null ? T("Choose the edition to build.", "Oluşturulacak sürümü seçin.", "请选择要制作的版本。")
                        : string.Format(T("{0} · build {1} · {2} · {3} · {4} when installed", "{0} · derleme {1} · {2} · {3} · kurulu boyut {4}", "{0} · 版本号 {1} · {2} · {3} · 安装后 {4}"),
                            sel.EditionId.Length > 0 ? sel.EditionId : sel.Title, sel.VersionText, sel.ArchName, sel.DefaultLanguage, Gb(sel.TotalBytes));
                    DrawText(g, info, _fSub, ColTextSecondary, new RectangleF(pad, c2.Bottom - Sf(28f), availW - pad * 2f, Sf(18f)), StringAlignment.Near);
                }
                y += h2 + Sf(8f);
            }

            // 3 · options
            y += Sf(6f);
            DrawText(g, T("3 · WHAT MICROWIN CHANGES", "3 · MICROWIN NELERİ DEĞİŞTİRİR", "3 · MICROWIN 定制内容"), _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);
            int cols = availW >= Sf(660f) ? 2 : 1;
            float ogap = Sf(8f), oh = Sf(54f);
            float ow = (availW - ogap * (cols - 1)) / cols;
            string[] ids = MicroWinState.OptionIds;
            for (int i = 0; i < ids.Length; i++)
            {
                int col = i % cols;
                RectangleF r = new RectangleF(col * (ow + ogap), y, ow, oh);
                if (r.Bottom >= -4 && r.Top <= ClientSize.Height + 4) PaintMicroWinOption(g, r, ids[i], can);
                if (col == cols - 1 || i == ids.Length - 1) y += oh + ogap;
            }

            // 4 · create
            y += Sf(6f);
            DrawText(g, T("4 · CREATE", "4 · OLUŞTUR", "4 · 生成"), _fSection, ColCyan, new RectangleF(Sf(2f), y, availW, Sf(20f)), StringAlignment.Near);
            y += Sf(26f);
            float h4 = Sf(160f);
            RectangleF c4 = new RectangleF(0, y, availW, h4);
            if (c4.Bottom >= -4 && c4.Top <= ClientSize.Height + 4)
            {
                DrawBox(g, c4, Sf(9f), ColCard, ColBorder);
                float lx = c4.X + pad, vx = lx + Sf(118f), bw = Sf(92f);

                float ry = c4.Y + Sf(12f);
                RectangleF bOut = new RectangleF(c4.Right - pad - bw, ry, bw, Sf(26f));
                DrawText(g, T("Save as", "Kayıt yeri", "保存到"), _fSub, ColTextSecondary, new RectangleF(lx, ry, vx - lx - Sf(6f), Sf(26f)), StringAlignment.Near);
                DrawText(g, string.IsNullOrEmpty(o.OutputIso) ? T("(choose an ISO and an edition first)", "(önce ISO ve sürüm seçin)", "（请先选择 ISO 和版本）") : o.OutputIso,
                    _fSub, ColTextBody, new RectangleF(vx, ry, bOut.X - vx - Sf(10f), Sf(26f)), StringAlignment.Near);
                bool canOut = can && sel != null;
                DrawPillBtn(g, bOut, T("Change…", "Değiştir…", "更改…"), IsHovered("mw_out", null), false, canOut);
                if (canOut) AddZone(bOut, "mw_out", null);

                ry += Sf(34f);
                RectangleF bWork = new RectangleF(c4.Right - pad - bw, ry, bw, Sf(26f));
                long need = MicroWinEngine.RequiredWorkBytes(mw.IsoBytes > 0 ? mw.IsoBytes : 6L * MicroWinEngine.GB);
                string workTxt = (o.WorkDir ?? "") + (mw.WorkFreeBytes >= 0
                    ? "  ·  " + string.Format(T("{0} free, about {1} needed", "{0} boş, yaklaşık {1} gerekli", "可用 {0}，约需 {1}"), Gb(mw.WorkFreeBytes), Gb(need)) : "");
                bool lowSpace = mw.WorkFreeBytes >= 0 && mw.WorkFreeBytes < need;
                DrawText(g, T("Work folder", "Çalışma klasörü", "工作文件夹"), _fSub, ColTextSecondary, new RectangleF(lx, ry, vx - lx - Sf(6f), Sf(26f)), StringAlignment.Near);
                DrawText(g, workTxt, _fSub, lowSpace ? ColDanger : ColTextBody, new RectangleF(vx, ry, bWork.X - vx - Sf(10f), Sf(26f)), StringAlignment.Near);
                DrawPillBtn(g, bWork, T("Change…", "Değiştir…", "更改…"), IsHovered("mw_workdir", null), false, can);
                if (can) AddZone(bWork, "mw_workdir", null);

                ry += Sf(36f);
                DrawText(g, T("Takes about 20–60 minutes. All work happens in the work folder, which is deleted afterwards.",
                              "Yaklaşık 20–60 dakika sürer. Tüm işlem çalışma klasöründe yapılır; klasör sonra silinir.",
                              "约需 20–60 分钟。所有操作都在工作文件夹中进行，完成后自动删除。"),
                    _fSub, ColTextMuted, new RectangleF(lx, ry, availW - pad * 2f, Sf(20f)), StringAlignment.Near);

                RectangleF bBuild = new RectangleF(c4.Right - pad - Sf(200f), c4.Bottom - Sf(12f) - Sf(32f), Sf(200f), Sf(32f));
                bool ready = can && _isAdmin && sel != null && sel.Supported && !string.IsNullOrEmpty(o.OutputIso);
                DrawPillBtn(g, bBuild, T("Create MicroWin ISO", "MicroWin ISO Oluştur", "生成 MicroWin ISO"), IsHovered("mw_build", null), true, ready);
                if (ready) AddZone(bBuild, "mw_build", null);

                float hintRight = bBuild.X - Sf(12f);
                string hint = ""; Color hc = ColTextSecondary;
                if (!_isAdmin) { hint = T("Needs administrator rights — click 'Admin ↗' at the top.", "Yönetici izni gerekir — üstteki 'Yönetici ↗' butonuna tıklayın.", "需要管理员权限 — 请点击顶部「管理员 ↗」。"); hc = ColAmber; }
                else if (sel == null) hint = T("Choose a Windows 11 ISO and an edition first.", "Önce bir Windows 11 ISO'su ve sürüm seçin.", "请先选择 Windows 11 ISO 和版本。");
                else if (mw.LastOutput.Length > 0)
                {
                    RectangleF bOpen = new RectangleF(bBuild.X - Sf(8f) - Sf(118f), bBuild.Y, Sf(118f), Sf(32f));
                    DrawPillBtn(g, bOpen, T("Show the ISO", "ISO'yu Göster", "打开所在位置"), IsHovered("mw_open", null), false, !_isBusy);
                    if (!_isBusy) AddZone(bOpen, "mw_open", null);
                    hintRight = bOpen.X - Sf(12f);
                    hint = "✓ " + System.IO.Path.GetFileName(mw.LastOutput) + "  ·  " + Gb(mw.LastOutputBytes);
                    hc = ColSafe;
                }
                else if (lowSpace) { hint = T("Not enough free space for the work folder — choose another drive.", "Çalışma klasörü için yeterli boş alan yok — başka sürücü seçin.", "工作文件夹空间不足 — 请选择其他磁盘。"); hc = ColDanger; }
                if (hint.Length > 0)
                    DrawText(g, hint, _fSub, hc, new RectangleF(lx, bBuild.Y, Math.Max(Sf(40f), hintRight - lx), bBuild.Height), StringAlignment.Near);
            }
            y += h4 + Sf(8f);

            return (int)Math.Ceiling(y + _scrollY + Sf(8f));
        }

        private void PaintMicroWinOption(Graphics g, RectangleF r, string id, bool can)
        {
            bool on = MicroWin.Get(id);
            bool hasBtn = on && (id == "account" || id == "drivers");
            string btnKey = id == "account" ? "mw_account" : "mw_drivers";
            RectangleF btn = hasBtn ? new RectangleF(r.Right - Sf(12f) - Sf(84f), r.Y + (r.Height - Sf(26f)) * 0.5f, Sf(84f), Sf(26f)) : RectangleF.Empty;
            RectangleF zone = hasBtn ? new RectangleF(r.X, r.Y, btn.X - Sf(6f) - r.X, r.Height) : r;
            bool hov = can && IsHovered("mw_opt", id);
            DrawBox(g, r, Sf(9f), hov ? ColCardHover : ColCard, on ? ColCyanBd : (hov ? ColBorderHover : ColBorder));
            DrawCheckbox(g, new RectangleF(r.X + Sf(14f), r.Y + (r.Height - Sf(18f)) * 0.5f, Sf(18f), Sf(18f)), on, ColCyan);
            string title, desc;
            MicroWinOptionText(id, out title, out desc);
            float tx = r.X + Sf(44f), right = (hasBtn ? btn.X : r.Right) - Sf(10f);
            DrawTextTight(g, title, _fTitle, on ? ColTextPrimary : ColTextBody, new RectangleF(tx, r.Y + Sf(8f), right - tx, Sf(20f)));
            DrawText(g, desc, _fSub, ColTextSecondary, new RectangleF(tx, r.Y + Sf(29f), right - tx, Sf(18f)), StringAlignment.Near);
            if (can) AddZone(zone, "mw_opt", id);
            if (hasBtn)
            {
                DrawPillBtn(g, btn, T("Change…", "Değiştir…", "更改…"), IsHovered(btnKey, null), false, can);
                if (can) AddZone(btn, btnKey, null);
            }
        }

        // ==================== SHARED DRAWING HELPERS ====================
        private void DrawCheckbox(Graphics g, RectangleF r, bool isChecked, Color activeColor)
        {
            if (isChecked)
            {
                DrawBox(g, r, Sf(4.5f), activeColor, activeColor);
                using (Pen p = new Pen(ColBg, Math.Max(1.7f, Sf(1.9f))))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f),
                        new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.74f),
                        new PointF(r.X + r.Width * 0.78f, r.Y + r.Height * 0.28f)
                    });
                }
            }
            else
            {
                DrawBox(g, r, Sf(4.5f), ColBg, Color.FromArgb(72, 84, 102));
            }
        }

        private void DrawToggleSwitch(Graphics g, RectangleF r, bool isOn, bool locked)
        {
            Color trackBg = locked ? Color.FromArgb(24, 30, 38) : (isOn ? Color.FromArgb(18, 128, 92) : Color.FromArgb(36, 44, 56));
            Color trackBd = locked ? Color.FromArgb(42, 50, 62) : (isOn ? ColSafe : Color.FromArgb(62, 74, 92));
            DrawBox(g, r, r.Height * 0.5f, trackBg, trackBd);

            float pad = Sf(3f);
            float knobD = r.Height - pad * 2f;
            float knobX = isOn ? (r.Right - pad - knobD) : (r.X + pad);
            using (SolidBrush kb = new SolidBrush(locked ? ColTextMuted : Color.White))
                g.FillEllipse(kb, knobX, r.Y + pad, knobD, knobD);
        }

        private void DrawPillBtn(Graphics g, RectangleF r, string text, bool hovered, bool primary, bool enabled)
        {
            Color bg, bd, fg;
            if (!enabled) { bg = ColCard; bd = Color.FromArgb(34, 42, 54); fg = ColTextMuted; }
            else if (primary) { bg = hovered ? ColPrimaryHover : ColPrimaryBg; bd = ColSafe; fg = Color.White; }
            else { bg = hovered ? ColBtnHover : ColBtnBg; bd = hovered ? Color.FromArgb(78, 94, 116) : ColBtnBd; fg = ColTextBody; }

            DrawBox(g, r, Sf(7f), bg, bd);
            DrawText(g, text, _fBtn, fg, r, StringAlignment.Center);
        }

        private float DrawTag(Graphics g, float x, float y, string text, Color bg, Color bd, Color fg, float maxX)
        {
            SizeF sz = MeasureTight(g, text, _fBadge);
            float w = sz.Width + Sf(12f), h = Sf(16.5f);
            if (x + w > maxX) return maxX;
            RectangleF r = new RectangleF(x, y, w, h);
            DrawBox(g, r, Sf(4.5f), bg, bd);
            DrawText(g, text, _fBadge, fg, r, StringAlignment.Center);
            return x + w + Sf(6f);
        }

        private static SizeF MeasureTight(Graphics g, string text, Font font)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                return g.MeasureString(text, font, PointF.Empty, sf);
            }
        }

        private static void DrawTextTight(Graphics g, string text, Font font, Color color, RectangleF r)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = StringAlignment.Near; sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, font, b, r, sf);
            }
        }

        private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF r, StringAlignment align)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = align; sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, font, b, r, sf);
            }
        }

        private static void DrawTextWrap(Graphics g, string text, Font font, Color color, RectangleF r)
        {
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, font, b, r);
        }

        private static void DrawBox(Graphics g, RectangleF r, float rad, Color fill, Color border)
        {
            using (GraphicsPath p = Rounded(r, rad))
            using (SolidBrush fb = new SolidBrush(fill))
            using (Pen bp = new Pen(border, 1f)) { g.FillPath(fb, p); g.DrawPath(bp, p); }
        }

        private static GraphicsPath Rounded(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180f, 90f); p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f); p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure(); return p;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }
    }

    /// <summary>Dark dialog for MicroWin's local account: user name and password (typed twice).</summary>
    internal sealed class MicroWinAccountDialog : Form
    {
        private static readonly Color DBg = Color.FromArgb(13, 17, 23);
        private static readonly Color DCard = Color.FromArgb(22, 27, 34);
        private static readonly Color DText = Color.FromArgb(204, 212, 220);
        private static readonly Color DMuted = Color.FromArgb(139, 148, 158);
        private readonly string _lang;
        private readonly TextBox _name, _pw, _pw2;
        private readonly Label _err;
        private readonly List<Font> _fonts = new List<Font>();

        public string AccountName { get { return _name.Text; } }
        public string AccountPassword { get { return _pw.Text; } }

        private string T(string en, string tr, string zh) { return Loc.T(_lang, en, tr, zh); }

        public MicroWinAccountDialog(string lang, float scale, string name, string password)
        {
            _lang = lang ?? "en";
            float s = scale <= 0 ? 1f : scale;
            Func<float, int> S = delegate(float v) { return (int)Math.Round(v * s); };
            string fam = Loc.FontFamily(_lang);
            Font fNorm = new Font(fam, 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            Font fBold = new Font(fam, 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            Font fSmall = new Font(fam, 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fonts.Add(fNorm); _fonts.Add(fBold); _fonts.Add(fSmall);

            AutoScaleMode = AutoScaleMode.None;
            Font = fNorm;
            Text = T("MicroWin · Local account", "MicroWin · Yerel hesap", "MicroWin · 本地账户");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = DBg; ForeColor = DText;
            ClientSize = new Size(S(420), S(356));

            int x = S(20), w = S(380), y = S(16);
            _name = AddField(T("User name (up to 20 characters)", "Kullanıcı adı (en fazla 20 karakter)", "用户名（最多 20 个字符）"), x, ref y, w, S, fNorm, false);
            _name.MaxLength = 20;
            _name.Text = name ?? "";
            _pw = AddField(T("Password (may be empty)", "Parola (boş bırakılabilir)", "密码（可留空）"), x, ref y, w, S, fNorm, true);
            _pw.MaxLength = 127;
            _pw.Text = password ?? "";
            _pw2 = AddField(T("Confirm password", "Parolayı tekrar girin", "确认密码"), x, ref y, w, S, fNorm, true);
            _pw2.MaxLength = 127;
            _pw2.Text = password ?? "";

            Label note = new Label();
            note.Font = fSmall; note.ForeColor = DMuted; note.BackColor = DBg;
            note.SetBounds(x, y + S(2), w, S(64));
            note.Text = T("Windows Setup creates this administrator account and skips the Microsoft account. The password is stored in the ISO's answer file, where anyone with the ISO can read it — change it after setup if you share the ISO.",
                          "Windows Kurulumu bu yönetici hesabını oluşturur ve Microsoft hesabını atlar. Parola ISO'daki yanıt dosyasında saklanır ve ISO'ya sahip herkes okuyabilir — ISO'yu paylaşacaksanız kurulumdan sonra parolayı değiştirin.",
                          "Windows 安装程序会创建此管理员账户并跳过微软账户。密码保存在 ISO 的应答文件中，任何拿到 ISO 的人都能读取 — 如需分享 ISO，请在安装后修改密码。");
            Controls.Add(note);
            y += S(70);

            _err = new Label();
            _err.Font = fSmall; _err.ForeColor = Color.FromArgb(248, 113, 113); _err.BackColor = DBg;
            _err.SetBounds(x, y, w, S(36));
            Controls.Add(_err);

            Button ok = MakeButton(T("OK", "Tamam", "确定"), true, fBold);
            ok.SetBounds(ClientSize.Width - S(20) - S(100) * 2 - S(10), ClientSize.Height - S(16) - S(32), S(100), S(32));
            ok.Click += delegate { TryAccept(); };
            Button cancel = MakeButton(T("Cancel", "İptal", "取消"), false, fBold);
            cancel.SetBounds(ClientSize.Width - S(20) - S(100), ok.Top, S(100), S(32));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        private TextBox AddField(string label, int x, ref int y, int w, Func<float, int> S, Font font, bool password)
        {
            Label l = new Label();
            l.Text = label; l.Font = font; l.ForeColor = DMuted; l.BackColor = DBg;
            l.SetBounds(x, y, w, S(20));
            Controls.Add(l);
            TextBox t = new TextBox();
            t.Font = font; t.BackColor = DCard; t.ForeColor = Color.FromArgb(240, 246, 252);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.UseSystemPasswordChar = password;
            t.SetBounds(x, y + S(22), w, S(26));
            Controls.Add(t);
            y += S(60);
            return t;
        }

        private static Button MakeButton(string text, bool primary, Font font)
        {
            Button b = new Button();
            b.Text = text; b.Font = font;
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = primary ? Color.FromArgb(16, 124, 88) : Color.FromArgb(30, 37, 48);
            b.ForeColor = primary ? Color.White : Color.FromArgb(204, 212, 220);
            b.FlatAppearance.BorderColor = primary ? Color.FromArgb(52, 211, 153) : Color.FromArgb(58, 70, 88);
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(20, 148, 105) : Color.FromArgb(44, 54, 68);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private void TryAccept()
        {
            string why;
            if (!MicroWinEngine.IsValidAccountName(_name.Text, _lang, out why)) { _err.Text = why; _name.Focus(); return; }
            if (_pw.Text != _pw2.Text)
            {
                _err.Text = T("The passwords do not match.", "Parolalar aynı değil.", "两次输入的密码不一致。");
                _pw2.Focus(); _pw2.SelectAll();
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WinNative.ApplyDarkTitleBar(Handle, DBg, Color.FromArgb(240, 246, 252));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) foreach (Font f in _fonts) f.Dispose();
        }
    }

    internal sealed class MainForm : Form
    {
        private const int LogicalW = 960;
        private const int LogicalH = 700;

        private static readonly Color ColBg = Color.FromArgb(13, 17, 23);
        private static readonly Color ColCard = Color.FromArgb(22, 27, 34);
        private static readonly Color ColBorder = Color.FromArgb(42, 51, 64);
        private static readonly Color ColDivider = Color.FromArgb(32, 40, 52);
        private static readonly Color ColTextPrimary = Color.FromArgb(240, 246, 252);
        private static readonly Color ColTextBody = Color.FromArgb(204, 212, 220);
        private static readonly Color ColTextSecondary = Color.FromArgb(139, 148, 158);
        private static readonly Color ColTextMuted = Color.FromArgb(110, 118, 129);
        private static readonly Color ColSafe = Color.FromArgb(52, 211, 153);
        private static readonly Color ColCyan = Color.FromArgb(56, 189, 248);
        private static readonly Color ColAmber = Color.FromArgb(251, 191, 36);
        private static readonly Color ColBtnNormal = Color.FromArgb(28, 35, 45);
        private static readonly Color ColBtnHover = Color.FromArgb(40, 49, 63);
        private static readonly Color ColBtnBd = Color.FromArgb(52, 63, 80);
        private static readonly Color ColPrimaryBg = Color.FromArgb(16, 124, 88);
        private static readonly Color ColPrimaryHover = Color.FromArgb(20, 148, 105);

        private readonly LaunchConfig _cfg;
        private readonly UserPrefs _prefs;
        private readonly ForgeContentPanel _content;
        private readonly TextBox _txtSearch;
        private readonly TextBox _txtConsole;
        private readonly Icon _appIcon;
        private readonly bool _isAdmin;
        private readonly string _osBadge;

        private float _scale = 1.0f;
        private int _activeTab;
        private bool _isBusy;
        private volatile bool _cancelFlag;
        private volatile bool _microWinRunning;
        private bool _closeWhenIdle;
        private bool _consoleOpen;
        private float _progressRatio;
        private string _statusText = "";
        private bool _statusIsSuccess;

        private readonly List<ClickZone> _chromeZones = new List<ClickZone>();
        private string _hoverKey = "";
        private volatile bool _restorePointMade;

        private Font _fBrand;
        private Font _fSmallPill;
        private Font _fLangZh;
        private Font _fTab;
        private Font _fBtn;
        private Font _fStatus;
        private Font _fSearch;
        private Font _fConsole;

        public MainForm(LaunchConfig cfg)
        {
            _cfg = cfg ?? new LaunchConfig();
            _prefs = _cfg.DemoMode ? new UserPrefs() : UserPrefs.Load();
            if (!string.IsNullOrEmpty(_cfg.ForceLang)) _prefs.Language = _cfg.ForceLang;
            _activeTab = _cfg.InitialTab;
            _isAdmin = _cfg.DemoMode ? true : WinNative.IsAdministrator();
            _osBadge = _cfg.DemoMode ? "Windows 11 · Build 26200" : WinNative.GetWindowsVersionBadge();

            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ColBg;
            DoubleBuffered = true;
            KeyPreview = true;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw,
                true);

            _appIcon = LoadAppIcon();
            if (_appIcon != null) Icon = _appIcon;

            _txtSearch = new TextBox();
            _txtSearch.BackColor = ColCard;
            _txtSearch.ForeColor = ColTextPrimary;
            _txtSearch.BorderStyle = BorderStyle.FixedSingle;
            _txtSearch.TextChanged += delegate { _content.SetAppSearch(_txtSearch.Text); };
            Controls.Add(_txtSearch);

            _content = new ForgeContentPanel();
            _content.ActionInvoked += OnContentAction;
            Controls.Add(_content);

            _txtConsole = new TextBox();
            _txtConsole.Multiline = true;
            _txtConsole.ReadOnly = true;
            _txtConsole.ScrollBars = ScrollBars.Vertical;
            _txtConsole.BackColor = Color.FromArgb(10, 14, 19);
            _txtConsole.ForeColor = Color.FromArgb(176, 206, 194);
            _txtConsole.BorderStyle = BorderStyle.FixedSingle;
            _txtConsole.Visible = false;
            Controls.Add(_txtConsole);

            InitializeData();
            UpdateWindowTitle();
            UpdateDpiScale(GetInitialDpi());
            ClientSize = new Size(S(LogicalW), S(LogicalH));
            MinimumSize = new Size(S(840), S(580));

            if (!_cfg.DemoMode)
                StartBackgroundChecks();
        }

        private string Lang { get { return _prefs.Language ?? "en"; } }
        private string T(string en, string tr, string zh) { return Loc.T(Lang, en, tr, zh); }

        private static Icon LoadAppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }

        private float GetInitialDpi()
        {
            using (Graphics g = CreateGraphics()) return g.DpiX > 0 ? g.DpiX : 96f;
        }

        private void InitializeData()
        {
            _content.Apps = WingetEngine.BuildVerifiedCatalog();
            _content.Tweaks = TweaksEngine.BuildCatalog();
            _content.BloatApps = DebloatEngine.BuildCatalog();
            _content.DnsPresets = DnsEngine.BuildPresets();
            _content.DohPreference = _prefs.Doh;
            _content.WinFeatures = UpdatesAndRepairEngine.BuildWindowsFeatures();
            _content.Repairs = UpdatesAndRepairEngine.BuildRepairActions();
            _content.Shortcuts = UpdatesAndRepairEngine.BuildLegacyShortcuts();

            if (_cfg.DemoMode)
            {
                _content.WingetState = 1;
                _content.WingetVersion = "v1.30";
                _content.TweaksReady = true;
                _content.FeaturesReady = true;
                foreach (WingetAppItem a in _content.Apps)
                {
                    if (a.Id == "Google.Chrome" || a.Id == "Microsoft.VisualStudioCode" || a.Id == "Git.Git" || a.Id == "7zip.7zip")
                        a.IsInstalled = true;
                    if (a.Id == "Mozilla.Firefox" || a.Id == "OpenJS.NodeJS.LTS" || a.Id == "Notepad++.Notepad++")
                        a.Selected = true;
                }
                foreach (TweakDefinition tw in _content.Tweaks)
                {
                    bool on = tw.Id == "show_file_ext" || tw.Id == "dark_mode" || tw.Id == "classic_context_menu" || tw.Id == "disable_bing_search" || tw.Id == "enable_game_mode" || tw.Id == "disable_ad_id" || tw.Id == "services_manual";
                    tw.IsCurrentlyApplied = on;
                    tw.DesiredState = on;
                    if (tw.Id == "explorer_this_pc" || tw.Id == "taskbar_end_task")
                        tw.DesiredState = true;
                }
                foreach (WinFeatureItem f in _content.WinFeatures)
                    f.State = (f.Id == "feat_netfx" || f.Id == "feat_wsl") ? FeatureState.Enabled : FeatureState.Disabled;
                _content.OneDriveInstalled = true;
                foreach (BloatAppItem b in _content.BloatApps)
                {
                    if (b.PackageName == "Clipchamp.Clipchamp" || b.PackageName == "Microsoft.WindowsFeedbackHub" || b.PackageName == "Microsoft.BingNews" || b.PackageName == "MSTeams" || b.PackageName == "Microsoft.OutlookForWindows" || b.PackageName == "Microsoft.GetHelp")
                        b.IsInstalled = true;
                    if (b.PackageName == "Clipchamp.Clipchamp" || b.PackageName == "Microsoft.BingNews" || b.PackageName == "MSTeams")
                        b.Selected = true;
                }
                _content.UpdateState = new UpdatePolicyState();
                _content.UpdateState.Mode = UpdateMode.Recommended;
                _content.UpdateState.IsSecurityDeferred = true;
                _content.UpdateState.FeatureDeferDays = 365;
                _content.UpdateState.QualityDeferDays = 4;
                _content.UpdateState.ExcludeDrivers = true;
                _content.UpdateState.PreventAutoReboot = true;

                _content.DnsStatus = new LiveDnsStatus();
                _content.DnsStatus.ActiveAdapters.Add("Ethernet");
                _content.DnsStatus.PrimaryAdapterName = "Ethernet";
                _content.DnsStatus.CurrentDnsDisplay = "1.1.1.1, 1.0.0.1";
                _content.DnsStatus.ActivePresetId = "cloudflare";
                _content.DnsStatus.DohSupported = true;
                _content.DnsStatus.DohActive = true;

                _content.AdvStatus = new AdvancedStatus();
                _content.AdvStatus.DefenderRealTimeEnabled = true;
                _content.AdvStatus.DefenderTamperProtected = true;
                _content.AdvStatus.DefenderChecked = true;
                _content.AdvStatus.EdgeInstalled = true;
                _content.AdvStatus.EdgeVersion = "158.0";
                _content.AdvStatus.StoreInstalled = true;
                _content.AdvStatus.StoreChecked = true;
                _content.AdvStatus.BitLockerProtection = 1;
                _content.AdvStatus.BitLockerConversion = 1;
                _content.AdvStatus.BitLockerPercent = 100;

                _content.RegScan = new RegistryScanResult();
                _content.RegScan.Scanned = true;
                _content.RegScan.MuiCacheCount = 19;
                _content.RegScan.AppCompatCount = 14;
                _content.RegScan.AppSwitchedCount = 7;
                _content.RegScan.MruCount = 6;
                for (int i = 0; i < 46; i++)
                    _content.RegScan.Entries.Add(new RegistryJunkEntry());

                MicroWinState mw = _content.MicroWin;
                mw.Options.IsoPath = @"C:\Users\Demo\Downloads\Win11_25H2_English_x64.iso";
                mw.IsoName = "Win11_25H2_English_x64.iso";
                mw.IsoBytes = 7713587200L;
                string[,] eds =
                {
                    { "Home", "Core" }, { "Home N", "CoreN" }, { "Home Single Language", "CoreSingleLanguage" }, { "Education", "Education" },
                    { "Education N", "EducationN" }, { "Pro", "Professional" }, { "Pro N", "ProfessionalN" }, { "Pro Education", "ProfessionalEducation" },
                    { "Pro Education N", "ProfessionalEducationN" }, { "Pro for Workstations", "ProfessionalWorkstation" }, { "Pro N for Workstations", "ProfessionalWorkstationN" }
                };
                for (int i = 0; i < eds.GetLength(0); i++)
                {
                    WimImageInfo im = new WimImageInfo();
                    im.Index = i + 1; im.Name = "Windows 11 " + eds[i, 0]; im.DisplayName = im.Name; im.EditionId = eds[i, 1];
                    im.InstallationType = "Client"; im.Arch = 9; im.Major = 10; im.Build = 26200; im.SpBuild = 6584;
                    im.DefaultLanguage = "en-US"; im.TotalBytes = 19450000000L;
                    mw.Images.Add(im);
                }
                mw.Options.ImageIndex = 6;
                mw.Options.OutputIso = @"C:\Users\Demo\Downloads\MicroWin-Win11-26200-Professional-en-US.iso";
                mw.Options.LocalAccount = true;
                mw.Options.UserName = "Alex";
                mw.Options.WorkDir = @"C:\WinForge-MicroWin";
                mw.WorkFreeBytes = 122600000000L;
            }
            else
            {
                // Live tweak states, WinGet, Defender/Store/BitLocker, Appx and feature states load in the background.
                _content.TweaksReady = false;
                _content.OneDriveInstalled = DebloatEngine.IsOneDriveInstalled();
                _content.UpdateState = UpdatesAndRepairEngine.ReadUpdatePolicy();
                _content.DnsStatus = DnsEngine.ReadLiveDnsStatus(_content.DnsPresets);
                _content.AdvStatus = AdvancedEngine.ReadFastStatus();
                _content.ChocoOk = WingetEngine.IsChocoAvailableQuick();
            }
            _statusText = string.Format(T(
                "Ready · {0} apps · {1} reversible tweaks · {2} debloat items · Updates & DNS · {3} features · {4} repairs · MicroWin.",
                "Hazır · {0} uygulama · {1} geri alınabilir ayar · {2} bloatware · Güncelleme ve DNS · {3} özellik · {4} onarım · MicroWin.",
                "就绪 · {0} 款软件 · {1} 项可还原优化 · {2} 项预装精简 · 更新与 DNS · {3} 项功能 · {4} 项修复 · MicroWin。"),
                _content.Apps.Count, _content.Tweaks.Count, _content.BloatApps.Count, _content.WinFeatures.Count, _content.Repairs.Count);
        }

        private static void TryStep(string context, Action a)
        {
            try { a(); }
            catch (Exception ex) { Log.Error("startup check " + context, ex); }
        }

        private void StartBackgroundChecks()
        {
            QueueSafe(delegate
            {
                TryStep("session", delegate
                {
                    string shellUser;
                    if (SessionInfo.IsElevatedAsOtherUser(out shellUser))
                    {
                        string me = Environment.UserDomainName + "\\" + Environment.UserName;
                        string warn = string.Format(T(
                            "WinForge runs as {0}, but this desktop belongs to {1}. Per-user tweaks would change {0}'s settings — sign in with an administrator account instead.",
                            "WinForge {0} olarak çalışıyor ama bu masaüstü {1} hesabına ait. Kullanıcı ayarları {0} hesabına uygulanır — bunun yerine yönetici hesabıyla oturum açın.",
                            "WinForge 正以 {0} 身份运行，但当前桌面属于 {1}；按用户的优化会改到 {0} 的设置上 — 请直接用管理员账户登录。"), me, shellUser);
                        Log.Write("[WARN] " + warn);
                        SafeInvoke(delegate { _content.OtherUserWarning = warn; _content.Invalidate(); });
                    }
                });

                TryStep("tweaks", delegate { TweaksEngine.RefreshLiveStates(_content.Tweaks); });
                SafeInvoke(delegate { _content.TweaksReady = true; _content.Invalidate(); Invalidate(); });

                TryStep("winget", delegate
                {
                    string ver;
                    bool ok = WingetEngine.IsWingetAvailable(out ver);
                    bool choco = WingetEngine.IsChocoAvailableQuick();
                    SafeInvoke(delegate
                    {
                        _content.WingetState = ok ? 1 : 0;
                        _content.WingetVersion = ver ?? "";
                        _content.ChocoOk = choco;
                        _content.Invalidate(); Invalidate();
                    });
                });

                TryStep("advanced", delegate
                {
                    AdvancedStatus adv = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = adv; _content.Invalidate(); });
                });

                TryStep("appx", delegate { DebloatEngine.ScanInstalledBloat(_content.BloatApps); });
                SafeInvoke(delegate { _content.Invalidate(); });

                TryStep("features", delegate { UpdatesAndRepairEngine.RefreshFeatureStates(_content.WinFeatures); });
                SafeInvoke(delegate { _content.FeaturesReady = true; _content.Invalidate(); });
            });
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WinNative.ApplyDarkTitleBar(Handle, ColBg, ColTextPrimary);
            UpdateSearchPlaceholder();
            try
            {
                uint winDpi = WinNative.GetDpiForWindow(Handle);
                if (winDpi >= 72 && Math.Abs((winDpi / 96f) - _scale) > 0.01f)
                {
                    UpdateDpiScale(winDpi);
                    ClientSize = new Size(S(LogicalW), S(LogicalH));
                    MinimumSize = new Size(S(840), S(580));
                }
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WinNative.WM_DPICHANGED)
            {
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (newDpi >= 72)
                {
                    UpdateDpiScale(newDpi);
                    MinimumSize = Size.Empty;
                    try
                    {
                        if (m.LParam != IntPtr.Zero)
                        {
                            NativeRect r = (NativeRect)Marshal.PtrToStructure(m.LParam, typeof(NativeRect));
                            if (r.Right > r.Left && r.Bottom > r.Top)
                                SetBounds(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                        }
                    }
                    catch { }
                    MinimumSize = new Size(S(840), S(580));
                    Invalidate();
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutAll(); Invalidate(); }

        private int S(float v) { return (int)Math.Round(v * _scale); }
        private float Sf(float v) { return v * _scale; }
        private float PtToPx(float pt) { return pt * (96f / 72f) * _scale; }

        private void UpdateDpiScale(float dpi)
        {
            _scale = dpi / 96f;
            RebuildFonts();
            _content.Configure(_scale, Lang, _activeTab, _isAdmin, _isBusy);
            LayoutAll();
        }

        private void RebuildFonts()
        {
            DisposeFonts();
            string fam = Loc.FontFamily(Lang);
            _fBrand = new Font("Segoe UI", PtToPx(11.5f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fSmallPill = new Font(fam, PtToPx(7.6f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fLangZh = new Font("Microsoft YaHei UI", PtToPx(7.5f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fTab = new Font(fam, PtToPx(8.8f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fBtn = new Font(fam, PtToPx(8.3f), FontStyle.Bold, GraphicsUnit.Pixel);
            _fStatus = new Font(fam, PtToPx(8.4f), FontStyle.Regular, GraphicsUnit.Pixel);
            _fSearch = new Font(fam, PtToPx(8.8f), FontStyle.Regular, GraphicsUnit.Pixel);
            _fConsole = new Font("Consolas", PtToPx(8.5f), FontStyle.Regular, GraphicsUnit.Pixel);
            _txtSearch.Font = _fSearch;
            _txtConsole.Font = _fConsole;
        }

        private void DisposeFonts()
        {
            if (_fBrand != null) { _fBrand.Dispose(); _fBrand = null; }
            if (_fSmallPill != null) { _fSmallPill.Dispose(); _fSmallPill = null; }
            if (_fLangZh != null) { _fLangZh.Dispose(); _fLangZh = null; }
            if (_fTab != null) { _fTab.Dispose(); _fTab = null; }
            if (_fBtn != null) { _fBtn.Dispose(); _fBtn = null; }
            if (_fStatus != null) { _fStatus.Dispose(); _fStatus = null; }
            if (_fSearch != null) { _fSearch.Dispose(); _fSearch = null; }
            if (_fConsole != null) { _fConsole.Dispose(); _fConsole = null; }
        }

        private void UpdateSearchPlaceholder()
        {
            if (_txtSearch != null && !_txtSearch.IsDisposed)
                WinNative.SetCueBanner(_txtSearch.Handle, string.Format(T("Search {0} apps...", "{0} uygulama içinde ara...", "搜索 {0} 款软件..."), _content != null ? _content.Apps.Count : 0));
        }

        private void UpdateWindowTitle()
        {
            Text = "WinForge " + AppInfo.Version + " — " + T("Safe Windows Utility & Tweaker",
                "Güvenli Windows Araç ve Optimizasyon Paketi",
                "安全透明的 Windows 装机优化与维护工具箱");
            UpdateSearchPlaceholder();
        }

        private void LayoutAll()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int pad = S(20f);

            int consoleH = _consoleOpen ? S(132f) : 0;
            int footerH = S(54f) + consoleH;

            bool showSearchBar = (_activeTab == 0);
            int contentTop = showSearchBar ? S(142f) : S(104f);

            _txtSearch.Visible = showSearchBar;
            if (showSearchBar)
                _txtSearch.SetBounds(pad, S(104f), S(236f), S(26f));

            int contentH = Math.Max(S(140f), h - contentTop - footerH - S(8f));
            _content.SetBounds(pad, contentTop, Math.Max(S(300f), w - pad * 2), contentH);

            _txtConsole.Visible = _consoleOpen;
            if (_consoleOpen)
                _txtConsole.SetBounds(pad, h - footerH + S(8f), Math.Max(S(300f), w - pad * 2), consoleH - S(12f));
        }

        private void AppendLog(string line)
        {
            Log.Write(line);
            SafeInvoke(delegate
            {
                if (_txtConsole.TextLength > 24000) _txtConsole.Clear();
                _txtConsole.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine);
            });
        }

        /// <summary>ThreadPool work that can never crash the process: errors are logged and the busy state is cleared.</summary>
        private void QueueSafe(WaitCallback body)
        {
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                try { body(st); }
                catch (Exception ex)
                {
                    Log.Error("background task", ex);
                    AppendLog("[ERROR] " + ex.Message);
                    SafeInvoke(delegate
                    {
                        _isBusy = false; _progressRatio = 1f;
                        _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                        _statusText = T("Task stopped by an unexpected error — details are in the Console and the log file.",
                            "İşlem beklenmeyen bir hatayla durdu — ayrıntılar Konsolda ve günlük dosyasında.",
                            "任务因意外错误而停止 — 详情见控制台与日志文件。");
                        _statusIsSuccess = false;
                        Invalidate();
                    });
                }
            });
        }

        private void SafeInvoke(MethodInvoker m)
        {
            try
            {
                if (!IsDisposed && !Disposing && IsHandleCreated)
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed && !Disposing) m();
                    });
            }
            catch { }
        }

        private void SetLanguage(string lang)
        {
            if (string.Equals(_prefs.Language, lang, StringComparison.OrdinalIgnoreCase)) return;
            _prefs.Language = lang;
            if (!_cfg.DemoMode) _prefs.Save();
            RebuildFonts();
            UpdateWindowTitle();
            _content.Configure(_scale, Lang, _activeTab, _isAdmin, _isBusy);
            Invalidate();
        }

        private void SwitchTab(int tab)
        {
            if (_activeTab == tab) return;
            _activeTab = tab;
            if (tab == 6 && !_cfg.DemoMode) MicroWinRefreshFreeSpace();
            _content.Configure(_scale, Lang, _activeTab, _isAdmin, _isBusy);
            LayoutAll();
            Invalidate();
        }

        private void SetBusy(bool busy, string statusMsg, bool openConsole)
        {
            _isBusy = busy;
            _cancelFlag = false;
            if (!string.IsNullOrEmpty(statusMsg)) { _statusText = statusMsg; _statusIsSuccess = false; }
            if (openConsole && !_consoleOpen) { _consoleOpen = true; LayoutAll(); }
            _content.Configure(_scale, Lang, _activeTab, _isAdmin, _isBusy);
            Invalidate();
        }

        private void OnContentAction(string key, object payload)
        {
            if (key.StartsWith("mw_", StringComparison.Ordinal)) { OnMicroWinAction(key, payload); return; }
            if (key == "app_toggle")
            {
                WingetAppItem app = payload as WingetAppItem;
                if (app != null && !_isBusy && app.SupportedBy(_content.Manager)) { app.Selected = !app.Selected; _content.Invalidate(); Invalidate(); }
            }
            else if (key == "pm_winget" || key == "pm_choco")
            {
                if (_isBusy) return;
                PkgManager mgr = key == "pm_choco" ? PkgManager.Chocolatey : PkgManager.Winget;
                _content.Manager = mgr;
                if (mgr == PkgManager.Chocolatey && !_cfg.DemoMode) _content.ChocoOk = WingetEngine.IsChocoAvailableQuick();
                int dropped = 0;
                foreach (WingetAppItem a in _content.Apps)
                    if (a.Selected && !a.SupportedBy(mgr)) { a.Selected = false; dropped++; }
                _statusText = mgr == PkgManager.Chocolatey
                    ? T("Package manager: Chocolatey (apps without a Chocolatey package are greyed out).", "Paket yöneticisi: Chocolatey (Chocolatey paketi olmayanlar gri gösterilir).", "包管理器：Chocolatey（无 Chocolatey 包的软件显示为灰色）。")
                    : T("Package manager: WinGet.", "Paket yöneticisi: WinGet.", "包管理器：WinGet。");
                if (dropped > 0) _statusText += " " + string.Format(T("{0} selection(s) cleared.", "{0} seçim kaldırıldı.", "已取消 {0} 项勾选。"), dropped);
                _statusIsSuccess = false;
                _content.Invalidate(); Invalidate();
            }
            else if (key == "app_uninstall") RunAppBatch("uninstall");
            else if (key == "app_upgrade_sel") RunAppBatch("upgrade");
            else if (key == "winget_install")
            {
                if (_cfg.DemoMode || _isBusy || !_isAdmin) return;
                RunAsyncCheck(T("Installing WinGet (Microsoft.WinGet.Client + Repair-WinGetPackageManager)...", "WinGet kuruluyor (Microsoft.WinGet.Client + Repair-WinGetPackageManager)...", "正在安装 WinGet（Microsoft.WinGet.Client + Repair-WinGetPackageManager）..."), true, delegate
                {
                    WingetEngine.BootstrapWinget(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    string ver;
                    bool ok = WingetEngine.IsWingetAvailable(out ver);
                    SafeInvoke(delegate { _content.WingetState = ok ? 1 : 0; _content.WingetVersion = ver ?? ""; });
                    return ok;
                }, T("WinGet is ready.", "WinGet hazır.", "WinGet 已就绪。"),
                   T("WinGet could not be installed — install 'App Installer' from Microsoft Store.", "WinGet kurulamadı — Microsoft Store'dan 'Uygulama Yükleyici'yi kurun.", "WinGet 安装失败 — 请从微软商店安装「应用安装程序」。"));
            }
            else if (key == "choco_install")
            {
                if (_cfg.DemoMode || _isBusy || !_isAdmin) return;
                RunAsyncCheck(T("Installing Chocolatey (official community.chocolatey.org script)...", "Chocolatey kuruluyor (resmi community.chocolatey.org betiği)...", "正在安装 Chocolatey（官方 community.chocolatey.org 脚本）..."), true, delegate
                {
                    WingetEngine.InstallChocolatey(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    string v;
                    bool ok = WingetEngine.IsChocoAvailable(out v);
                    SafeInvoke(delegate { _content.ChocoOk = ok; });
                    return ok;
                }, T("Chocolatey is ready.", "Chocolatey hazır.", "Chocolatey 已就绪。"),
                   T("Chocolatey could not be installed — see Console.", "Chocolatey kurulamadı — Konsola bakın.", "Chocolatey 安装失败 — 请查看控制台。"));
            }
            else if (key == "tweak_toggle")
            {
                TweakDefinition tw = payload as TweakDefinition;
                if (tw != null && !_isBusy && _content.TweaksReady && tw.IsAvailable)
                {
                    if (tw.RequiresAdmin && !_isAdmin)
                    {
                        _statusText = T("This tweak modifies HKLM and requires Administrator mode — click 'Admin ↗' in the top bar.",
                            "Bu ayar HKLM değiştirir ve Yönetici izni ister — üstteki 'Yönetici ↗' butonuna tıklayın.",
                            "此项需要修改系统注册表 HKLM，请点击右上角「管理员 ↗」提权后再操作。");
                        _statusIsSuccess = false;
                        Invalidate();
                        return;
                    }
                    tw.DesiredState = !tw.DesiredState;
                    // Mutually exclusive Windows Power Plans
                    if (tw.DesiredState && (tw.Id == "high_perf_power" || tw.Id == "ultimate_perf_power"))
                    {
                        string otherId = tw.Id == "high_perf_power" ? "ultimate_perf_power" : "high_perf_power";
                        foreach (TweakDefinition o in _content.Tweaks)
                            if (o.Id == otherId) o.DesiredState = false;
                    }
                    _content.Invalidate();
                    Invalidate();
                }
            }
            else if (key == "tweak_preset")
            {
                if (_isBusy || !_content.TweaksReady) return;
                foreach (TweakDefinition tw in _content.Tweaks)
                {
                    if (!tw.RequiresAdmin || _isAdmin)
                    {
                        if (tw.InRecommendedPreset) tw.DesiredState = true;
                        else if (tw.Id == "ultimate_perf_power") tw.DesiredState = tw.IsCurrentlyApplied;
                    }
                }
                _statusText = T("Desktop Preset selected (includes Hibernation Off & Services Manual) — review and click 'Apply Changes'.",
                    "Masaüstü Profili seçildi (Hazırda Beklet Kapalı & Servisler Manuel dahil) — kontrol edip 'Uygula' tıklayın.",
                    "已选择「台式机推荐」配置（含关闭休眠与服务手动化）— 核对后点击「应用更改」。");
                _statusIsSuccess = false;
                _content.Invalidate();
                Invalidate();
            }
            else if (key == "tweak_preset_laptop")
            {
                if (_isBusy || !_content.TweaksReady) return;
                foreach (TweakDefinition tw in _content.Tweaks)
                {
                    if (!tw.RequiresAdmin || _isAdmin)
                    {
                        if (tw.InLaptopPreset) tw.DesiredState = true;
                        else if (tw.InRecommendedPreset) tw.DesiredState = tw.IsCurrentlyApplied; // Never leave Desktop-only Hibernation Off pending on Laptop!
                    }
                }
                _statusText = T("Laptop Preset selected (preserves Hibernation & battery sleep) — review and click 'Apply Changes'.",
                    "Dizüstü Profili seçildi (Hazırda Beklet ve pil tasarrufu korunur) — kontrol edip 'Uygula' tıklayın.",
                    "已选择「笔记本推荐」配置（保留休眠与省电模式）— 核对后点击「应用更改」。");
                _statusIsSuccess = false;
                _content.Invalidate();
                Invalidate();
            }
            else if (key == "bloat_toggle")
            {
                BloatAppItem item = payload as BloatAppItem;
                if (item != null && !_isBusy) { item.Selected = !item.Selected; _content.Invalidate(); Invalidate(); }
            }
            else if (key == "bloat_scan")
            {
                if (_cfg.DemoMode || _isBusy) return;
                RunAsyncTask(T("Scanning installed preinstalled Microsoft apps...", "Önyüklü Microsoft uygulamaları taranıyor...", "正在扫描本机预装的微软应用..."), false, delegate
                {
                    int n = DebloatEngine.ScanInstalledBloat(_content.BloatApps);
                    bool od = DebloatEngine.IsOneDriveInstalled();
                    AppendLog("[Debloat] Found " + n + " installed catalog Appx packages (OneDrive=" + od + ").");
                    SafeInvoke(delegate { _content.OneDriveInstalled = od; });
                }, T("Installed bloatware scan complete.", "Bloatware taraması tamamlandı.", "预装应用扫描完成。"));
            }
            else if (key == "bloat_select_safe")
            {
                int cnt = 0;
                foreach (BloatAppItem b in _content.BloatApps)
                {
                    if (b.DefaultSafeBloat && b.IsInstalled) { b.Selected = true; cnt++; }
                }
                _statusText = cnt > 0
                    ? string.Format(T("Selected {0} installed safe bloatware apps — click 'Remove Selected' to uninstall.", "Kurulu {0} güvenli bloatware seçildi — kaldırmak için 'Seçilenleri Kaldır' tıklayın.", "已勾选本机存在的 {0} 项常见预装应用 — 点击「卸载所选」即可清理。"), cnt)
                    : T("No default bloatware apps detected as installed on this PC.", "Bu bilgisayarda kurulu varsayılan bloatware tespit edilmedi.", "当前系统未检测到常见的多余预装应用。");
                _statusIsSuccess = false;
                _content.Invalidate(); Invalidate();
            }
            else if (key == "bloat_clear")
            {
                foreach (BloatAppItem b in _content.BloatApps) b.Selected = false;
                _content.Invalidate(); Invalidate();
            }
            else if (key == "bloat_remove")
            {
                if (_cfg.DemoMode || _isBusy) return;
                List<BloatAppItem> sel = new List<BloatAppItem>();
                foreach (BloatAppItem b in _content.BloatApps) if (b.Selected) sel.Add(b);
                if (sel.Count == 0) return;

                if (!ConfirmExpertAction(
                    T("Remove Selected Built-In Apps?", "Seçilen Önyüklü Uygulamalar Kaldırılsın mı?", "确认卸载所选预装应用？"),
                    string.Format(T("Remove {0} selected Microsoft Appx packages? You can reinstall any of them anytime from Microsoft Store.",
                                    "Seçilen {0} Microsoft Appx uygulaması kaldırılacak. İstediğiniz zaman Microsoft Store'dan geri kurabilirsiniz.",
                                    "将卸载所选的 {0} 款微软内置应用，随时可从微软商店重新安装。"), sel.Count)))
                    return;

                RunAsyncCheck(T("Removing selected bloatware apps...", "Seçilen bloatware uygulamaları kaldırılıyor...", "正在卸载所选内置应用..."), true, delegate
                {
                    int rem, fail;
                    DebloatEngine.RemoveSelectedBloat(sel, AppendLog, delegate { return _cancelFlag || IsDisposed; }, out rem, out fail);
                    AppendLog("[Debloat] Finished: removed=" + rem + ", failed=" + fail);
                    return fail == 0;
                }, T("Selected bloatware removal completed.", "Seçilen bloatware kaldırma işlemi tamamlandı.", "所选内置应用卸载完成。"));
            }
            else if (key == "onedrive_remove")
            {
                if (_cfg.DemoMode || _isBusy) return;
                List<string> kfm = DebloatEngine.GetKnownFoldersInOneDrive();
                if (kfm.Count > 0)
                {
                    MessageBox.Show(this,
                        T("These folders are currently redirected into OneDrive (OneDrive folder backup):", "Şu klasörler şu anda OneDrive'a yönlendirilmiş (OneDrive klasör yedeği):", "以下文件夹当前已重定向到 OneDrive（OneDrive 文件夹备份）：") +
                        "\n\n• " + string.Join("\n• ", kfm.ToArray()) + "\n\n" +
                        T("Removing OneDrive now would leave them pointing to a folder that no longer syncs. Open OneDrive settings → Sync and backup → Manage back up, stop the backup, then try again.",
                          "OneDrive'ı şimdi kaldırmak bu klasörleri artık eşitlenmeyen bir konumda bırakır. OneDrive ayarları → Eşitleme ve yedekleme → Yedeklemeyi yönet bölümünden yedeklemeyi durdurup tekrar deneyin.",
                          "现在卸载 OneDrive 会让这些文件夹指向不再同步的位置。请在 OneDrive 设置 → 同步和备份 → 管理备份 中停止备份后再试。"),
                        T("OneDrive Folder Backup Is On", "OneDrive Klasör Yedeği Açık", "OneDrive 文件夹备份已开启"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!ConfirmExpertAction(
                    T("Remove Microsoft OneDrive?", "Microsoft OneDrive Kaldırılsın mı?", "确认卸载 Microsoft OneDrive？"),
                    T("Uninstalls OneDrive with the official OneDriveSetup.exe and removes its startup entry and Explorer sidebar pin.\n\nFiles in your OneDrive folder stay on disk and in the cloud. You can reinstall OneDrive anytime.\n\nContinue?",
                      "OneDrive resmi OneDriveSetup.exe ile kaldırılır; başlangıç kaydı ve Gezgin kenar çubuğu sabitlemesi temizlenir.\n\nOneDrive klasörünüzdeki dosyalar diskte ve bulutta kalır. OneDrive'ı istediğiniz zaman geri kurabilirsiniz.\n\nDevam edilsin mi?",
                      "将使用官方 OneDriveSetup.exe 卸载 OneDrive，并清理其自启动项与资源管理器侧边栏固定。\n\nOneDrive 文件夹中的文件仍保留在本地与云端，随时可重装 OneDrive。\n\n是否继续？")))
                    return;

                RunAsyncCheck(T("Removing Microsoft OneDrive...", "Microsoft OneDrive kaldırılıyor...", "正在卸载 Microsoft OneDrive..."), true, delegate
                {
                    OneDriveRemoveResult r = DebloatEngine.RemoveOneDrive(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    bool still = DebloatEngine.IsOneDriveInstalled();
                    SafeInvoke(delegate { _content.OneDriveInstalled = still; });
                    return r == OneDriveRemoveResult.Removed || r == OneDriveRemoveResult.NotInstalled;
                }, T("Microsoft OneDrive removed cleanly.", "Microsoft OneDrive kaldırıldı.", "Microsoft OneDrive 已卸载。"),
                   T("OneDrive was not removed — see Console.", "OneDrive kaldırılamadı — Konsola bakın.", "OneDrive 未能卸载 — 请查看控制台。"));
            }
            else if (key == "onedrive_reinstall")
            {
                if (_cfg.DemoMode || _isBusy) return;
                RunAsyncCheck(T("Reinstalling Microsoft OneDrive...", "Microsoft OneDrive yeniden kuruluyor...", "正在重装 Microsoft OneDrive..."), true, delegate
                {
                    bool ok = DebloatEngine.ReinstallOneDrive(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    bool now = DebloatEngine.IsOneDriveInstalled();
                    SafeInvoke(delegate { _content.OneDriveInstalled = now; });
                    return ok && now;
                }, T("Microsoft OneDrive reinstalled.", "Microsoft OneDrive yeniden kuruldu.", "Microsoft OneDrive 重装完成。"),
                   T("OneDrive reinstall did not finish — see Console.", "OneDrive yeniden kurulumu tamamlanmadı — Konsola bakın.", "OneDrive 重装未完成 — 请查看控制台。"));
            }
            else if (key == "dns_apply")
            {
                DnsPreset preset = payload as DnsPreset;
                if (preset == null || _cfg.DemoMode || !_isAdmin || _isBusy) return;
                List<string> adapters = new List<string>(_content.DnsStatus.ActiveAdapters);
                bool useDoh = _prefs.Doh;
                SetBusy(true, (preset.IsFastest ? T("Testing DNS speed: ", "DNS hızı ölçülüyor: ", "正在测试 DNS 速度: ") : T("Applying DNS: ", "DNS uygulanıyor: ", "正在切换 DNS: ")) + preset.GetName(Lang) + "...", false);
                _progressRatio = 0.35f;
                QueueSafe(delegate
                {
                    bool ok = false;
                    DnsPreset applied = null;
                    try { ok = DnsEngine.ApplyDnsPreset(preset, adapters, useDoh, AppendLog, out applied); } catch (Exception ex) { AppendLog("[ERROR] " + ex.Message); }
                    LiveDnsStatus st = DnsEngine.ReadLiveDnsStatus(_content.DnsPresets);
                    SafeInvoke(delegate
                    {
                        _isBusy = false; _progressRatio = 1f;
                        _content.DnsStatus = st;
                        _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                        _statusIsSuccess = ok;
                        string name = applied == null ? preset.GetName(Lang)
                                    : preset.IsFastest ? preset.GetName(Lang) + " → " + applied.GetName(Lang) : applied.GetName(Lang);
                        _statusText = ok
                            ? T("DNS updated & flushed: ", "DNS güncellendi ve önbellek temizlendi: ", "DNS 已切换并刷新缓存：") + name + (st.DohActive ? " · DoH" : "")
                            : preset.IsFastest && applied == null
                                ? T("No DNS server answered the speed test — DNS left unchanged.", "Hız testinde hiçbir DNS sunucusu yanıt vermedi — DNS değiştirilmedi.", "测速时没有 DNS 服务器响应，DNS 未更改。")
                                : T("DNS switch reported a warning — check Console for details.", "DNS değişikliği uyarı verdi — ayrıntılar için Konsola bakın.", "DNS 切换出现警告，请打开日志查看详情。");
                        Invalidate();
                    });
                });
            }
            else if (key == "dns_doh_toggle")
            {
                if (_isBusy || !_isAdmin || !_content.DnsStatus.DohSupported) return;
                _prefs.Doh = !_prefs.Doh;
                _content.DohPreference = _prefs.Doh;
                if (!_cfg.DemoMode) _prefs.Save();
                bool on = _prefs.Doh;
                DnsPreset cur = null;
                foreach (DnsPreset dp in _content.DnsPresets)
                    if (dp.Id == _content.DnsStatus.ActivePresetId && !string.IsNullOrEmpty(dp.DohTemplate)) { cur = dp; break; }
                if (_cfg.DemoMode || cur == null || _content.DnsStatus.ActiveAdapters.Count == 0)
                {
                    if (_cfg.DemoMode) _content.DnsStatus.DohActive = on && cur != null;
                    _statusIsSuccess = true;
                    _statusText = on ? T("Encrypted DNS will be used when you pick a provider.", "Bir sağlayıcı seçtiğinizde şifreli DNS kullanılacak.", "选择服务商时将启用加密 DNS。")
                                     : T("Encrypted DNS is off for the next DNS changes.", "Sonraki DNS değişikliklerinde şifreli DNS kapalı.", "之后切换 DNS 时不再启用加密。");
                    _content.Invalidate();
                    Invalidate();
                    return;
                }
                List<string> dohAdapters = new List<string>(_content.DnsStatus.ActiveAdapters);
                SetBusy(true, on ? T("Turning on encrypted DNS...", "Şifreli DNS açılıyor...", "正在启用加密 DNS...")
                                 : T("Turning off encrypted DNS...", "Şifreli DNS kapatılıyor...", "正在关闭加密 DNS..."), false);
                _progressRatio = 0.35f;
                QueueSafe(delegate
                {
                    bool ok = false;
                    try
                    {
                        ok = on ? DnsEngine.ApplyDoh(cur, DnsEngine.AdapterIds(dohAdapters), AppendLog) : DnsEngine.RestoreDoh(null, AppendLog);
                        WinNative.RunProcessStreaming("ipconfig.exe", "/flushdns", AppendLog, null);
                    }
                    catch (Exception ex) { AppendLog("[ERROR] " + ex.Message); }
                    LiveDnsStatus st = DnsEngine.ReadLiveDnsStatus(_content.DnsPresets);
                    SafeInvoke(delegate
                    {
                        _isBusy = false; _progressRatio = 1f;
                        _content.DnsStatus = st;
                        _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                        _statusIsSuccess = ok;
                        _statusText = ok ? (on ? T("Encrypted DNS on: ", "Şifreli DNS açık: ", "加密 DNS 已启用：") + cur.GetName(Lang)
                                               : T("Encrypted DNS off — the previous settings are back.", "Şifreli DNS kapalı — önceki ayarlar geri geldi.", "加密 DNS 已关闭，之前的设置已恢复。"))
                                         : T("Encrypted DNS reported a warning — check Console for details.", "Şifreli DNS uyarı verdi — ayrıntılar için Konsola bakın.", "加密 DNS 出现警告，请打开日志查看详情。");
                        Invalidate();
                    });
                });
            }
            else if (key == "feat_enable" || key == "feat_disable")
            {
                WinFeatureItem feat = payload as WinFeatureItem;
                if (feat == null || _cfg.DemoMode || !_isAdmin || _isBusy) return;
                bool en = (key == "feat_enable");
                string actWord = en ? T("Enabling: ", "Etkinleştiriliyor: ", "正在启用: ") : T("Disabling: ", "Kapatılıyor: ", "正在关闭: ");
                RunAsyncCheck(actWord + feat.GetName(Lang) + "...", true, delegate
                {
                    Func<bool> cancel = delegate { return _cancelFlag || IsDisposed; };
                    bool ok = en ? feat.EnableAction(AppendLog, cancel) : feat.DisableAction(AppendLog, cancel);
                    TryStep("features", delegate { UpdatesAndRepairEngine.RefreshFeatureStates(_content.WinFeatures); });
                    return ok;
                }, feat.GetName(Lang) + " — " + (feat.RebootRequired
                        ? T("done. Restart Windows to finish.", "tamamlandı. Bitirmek için Windows'u yeniden başlatın.", "已完成，重启 Windows 后生效。")
                        : T("done.", "tamamlandı.", "已完成。")),
                   feat.GetName(Lang) + " — " + T("failed, see Console.", "başarısız, Konsola bakın.", "失败，请查看控制台。"));
            }
            else if (key == "tweak_revert_all")
            {
                if (_isBusy || !_content.TweaksReady) return;
                foreach (TweakDefinition tw in _content.Tweaks)
                {
                    if (!tw.RequiresAdmin || _isAdmin)
                        tw.DesiredState = tw.DefaultWindowsState;
                }
                _statusText = T("All accessible tweaks queued for Windows Default — click 'Apply Changes' to revert.",
                    "Tüm ayarlar Windows varsayılanına geri alınmak üzere işaretlendi — 'Uygula' ile onaylayın.",
                    "已将所有项标记为恢复 Windows 默认值 — 点击「应用更改」即可全部还原。");
                _statusIsSuccess = false;
                _content.Invalidate();
                Invalidate();
            }
            else if (key == "tweak_apply")
            {
                if (_cfg.DemoMode || _isBusy) return;
                ApplyTweaksAsync();
            }
            else if (key == "restart_explorer")
            {
                if (_cfg.DemoMode || _isBusy) return;
                RunAsyncTask(T("Restarting Windows Explorer...", "Windows Gezgini yenileniyor...", "正在重启 Windows 资源管理器..."), false, delegate
                {
                    WinNative.RestartExplorerSafely(AppendLog);
                }, T("Windows Explorer restarted.", "Windows Gezgini yenilendi.", "Windows 资源管理器已重启。"));
            }
            else if (key == "elevate")
            {
                if (!_cfg.DemoMode && !_isBusy && WinNative.RestartAsAdministrator("--tab " + _activeTab))
                    Close();
            }
            else if (key == "wu_default" || key == "wu_security" || key == "wu_disable" || key == "wu_toggle_drivers" || key == "wu_toggle_reboot")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                if (key == "wu_disable")
                {
                    string extra = SessionInfo.IsHomeEdition()
                        ? "\n\n" + T("Windows Home ignores some update policies; WinForge also disables the update services and tasks.",
                                      "Windows Home bazı güncelleme ilkelerini yok sayar; WinForge ayrıca güncelleme servislerini ve görevlerini kapatır.",
                                      "Windows 家庭版会忽略部分更新策略；WinForge 还会禁用更新服务与计划任务。")
                        : "";
                    if (!ConfirmExpertAction(
                        T("Disable Windows Update?", "Windows Update Kapatılsın mı?", "确认禁用 Windows 更新？"),
                        T("Your PC will get NO security patches until you choose 'Windows Default' again. Use this only for offline, test or kiosk PCs.",
                          "'Windows Varsayılanı'nı tekrar seçene kadar bilgisayarınız HİÇ güvenlik yaması almaz. Yalnızca çevrimdışı, test veya kiosk bilgisayarlarında kullanın.",
                          "在重新选择「Windows 默认」之前，电脑将收不到任何安全补丁。仅适用于离线、测试或展台电脑。") + extra + "\n\n" +
                        T("Continue?", "Devam edilsin mi?", "是否继续？")))
                        return;
                }
                bool wantDrivers = !_content.UpdateState.ExcludeDrivers;
                bool wantNoReboot = !_content.UpdateState.PreventAutoReboot;
                string done;
                if (key == "wu_default") done = T("Windows Update restored to Microsoft defaults.", "Windows Update Microsoft varsayılanlarına döndürüldü.", "Windows 更新已恢复微软默认设置。");
                else if (key == "wu_security") done = T("Recommended update policy applied (features +365 d · quality +4 d).", "Önerilen güncelleme ilkesi uygulandı (özellik +365 g · kalite +4 g).", "已应用推荐更新策略（功能 +365 天 · 质量 +4 天）。");
                else if (key == "wu_disable") done = T("Windows Update disabled — choose 'Windows Default' to turn it back on.", "Windows Update kapatıldı — açmak için 'Windows Varsayılanı'nı seçin.", "Windows 更新已禁用 — 选择「Windows 默认」即可重新开启。");
                else if (key == "wu_toggle_drivers") done = T("Driver update policy updated.", "Sürücü güncelleme ilkesi güncellendi.", "驱动更新策略已更新。");
                else done = T("Auto-restart policy updated.", "Otomatik yeniden başlatma ilkesi güncellendi.", "自动重启策略已更新。");
                RunAsyncCheck(T("Updating Windows Update policy...", "Windows Update ilkesi güncelleniyor...", "正在更新 Windows 更新策略..."), true, delegate
                {
                    bool ok;
                    if (key == "wu_default") ok = UpdatesAndRepairEngine.ApplyDefaultUpdates(AppendLog);
                    else if (key == "wu_security") ok = UpdatesAndRepairEngine.ApplySecurityFocusedUpdates(AppendLog);
                    else if (key == "wu_disable") ok = UpdatesAndRepairEngine.DisableUpdates(AppendLog);
                    else if (key == "wu_toggle_drivers") ok = UpdatesAndRepairEngine.SetExcludeDrivers(wantDrivers, AppendLog);
                    else ok = UpdatesAndRepairEngine.SetPreventAutoReboot(wantNoReboot, AppendLog);
                    UpdatePolicyState st = UpdatesAndRepairEngine.ReadUpdatePolicy();
                    SafeInvoke(delegate { _content.UpdateState = st; });
                    return ok;
                }, done, T("Windows Update change failed and was rolled back — see Console.", "Windows Update değişikliği başarısız oldu ve geri alındı — Konsola bakın.", "Windows 更新设置失败并已回滚 — 请查看控制台。"));
            }
            else if (key == "repair_run")
            {
                RepairActionItem rep = payload as RepairActionItem;
                if (rep == null || _cfg.DemoMode || _isBusy) return;
                if (rep.RequiresAdmin && !_isAdmin) return;
                RunAsyncCheck(T("Running: ", "Çalıştırılıyor: ", "正在运行: ") + rep.GetName(Lang), true, delegate
                {
                    return rep.Execute(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                }, rep.GetName(Lang) + " — " + T("Completed.", "Tamamlandı.", "已完成。"),
                   rep.GetName(Lang) + " — " + T("finished with errors, see Console.", "hatalarla bitti, Konsola bakın.", "执行出错，请查看控制台。"));
            }
            else if (key == "shortcut_open")
            {
                ControlPanelShortcut sc = payload as ControlPanelShortcut;
                if (sc != null && !_cfg.DemoMode)
                    UpdatesAndRepairEngine.LaunchShortcut(sc);
            }
            else if (key == "adv_def_security")
            {
                if (!_cfg.DemoMode) AdvancedEngine.OpenWindowsSecurity();
            }
            else if (key == "adv_open_backups")
            {
                if (!_cfg.DemoMode) AdvancedEngine.OpenBackupDirectory();
            }
            else if (key == "adv_def_disable")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                if (!ConfirmExpertAction(
                    T("Disable Windows Defender Policy?", "Windows Defender Devre Dışı Bırakılsın mı?", "确认禁用 Windows Defender 策略？"),
                    T("This disables Windows Defender Real-Time Protection via official Group Policy.\n\nOnly proceed if you use another antivirus or a dedicated test environment. You can restore it anytime with 1 click.\n\nContinue?",
                      "Bu işlem Windows Defender Gerçek Zamanlı Korumayı resmi Grup İlkesi ile devre dışı bırakır.\n\nYalnızca başka bir antivirüs kullanıyorsanız veya test ortamındaysanız devam edin. İstediğiniz zaman tek tıkla geri açabilirsiniz.\n\nDevam edilsin mi?",
                      "此操作将通过官方组策略禁用 Windows Defender 实时保护。\n\n仅建议在已安装其他杀毒软件或测试环境下使用，随时可一键恢复。\n\n是否继续？")))
                    return;

                SetBusy(true, T("Applying Windows Defender policy...", "Windows Defender politikası uygulanıyor...", "正在应用 Windows Defender 策略..."), true);
                QueueSafe(delegate
                {
                    bool blocked;
                    bool ok = AdvancedEngine.DisableDefenderPolicy(AppendLog, out blocked);
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate
                    {
                        _isBusy = false; _progressRatio = 1f;
                        _content.AdvStatus = st;
                        _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                        if (blocked)
                        {
                            _statusIsSuccess = false;
                            _statusText = T("Blocked by Tamper Protection — turn OFF Tamper Protection in Windows Security first.",
                                "Kurcalama Koruması aktif — önce Windows Güvenliği'nden Kurcalama Korumasını kapatın.",
                                "已被防篡改保护阻止 — 请先在 Windows 安全中心关闭「篡改保护」后再试。");
                            if (MessageBox.Show(this,
                                T("Windows Security Tamper Protection is currently ON, so Windows blocks apps from changing Defender.\n\nOpen Windows Security settings now so you can toggle Tamper Protection manually?",
                                  "Windows Güvenliği Kurcalama Koruması şu an AÇIK olduğu için Windows bu değişikliği engelledi.\n\nKurcalama Korumasını manuel kapatmak için Windows Güvenliği açılsın mı?",
                                  "当前 Windows 安全中心「篡改保护」已开启，系统已阻止第三方修改 Defender。\n\n是否立即打开 Windows 安全中心以便手动关闭篡改保护？"),
                                T("Tamper Protection Active", "Kurcalama Koruması Açık", "篡改保护已开启"),
                                MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                            {
                                AdvancedEngine.OpenWindowsSecurity();
                            }
                        }
                        else
                        {
                            _statusIsSuccess = ok;
                            _statusText = ok
                                ? T("Windows Defender policy disabled (click 'Restore Defender' anytime to re-enable).", "Windows Defender politikası devre dışı bırakıldı (istediğiniz zaman geri açabilirsiniz).", "已禁用 Defender 实时保护策略（随时可点击「恢复 Defender 保护」还原）。")
                                : T("Could not update Defender policy (check Console).", "Defender politikası güncellenemedi (Konsola bakın).", "Defender 策略应用失败（请查看日志）。");
                        }
                        Invalidate();
                    });
                });
            }
            else if (key == "adv_def_restore")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                RunAsyncCheck(T("Restoring Windows Defender protection...", "Windows Defender koruması geri yükleniyor...", "正在恢复 Windows Defender 实时保护..."), true, delegate
                {
                    bool ok = AdvancedEngine.RestoreDefenderPolicy(AppendLog);
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("Windows Defender defaults restored.", "Windows Defender varsayılan koruması geri yüklendi.", "Windows Defender 默认保护已恢复。"));
            }
            else if (key == "adv_edge_remove")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                if (!ConfirmExpertAction(
                    T("Remove Microsoft Edge Browser?", "Microsoft Edge Kaldırılsın mı?", "确认卸载 Microsoft Edge？"),
                    T("Removes Microsoft Edge browser using the official installer.\n\nEdge WebView2 Runtime is NOT touched, and you can reinstall Edge anytime with 1 click via WinGet.\n\nContinue?",
                      "Microsoft Edge tarayıcısı resmi kaldırıcı ile kaldırılacak.\n\nEdge WebView2 Runtime kesinlikle korunur ve Edge'i istediğiniz zaman WinGet ile tek tıkla geri kurabilirsiniz.\n\nDevam edilsin mi?",
                      "将使用官方卸载程序移除 Microsoft Edge 浏览器。\n\n不会影响 Edge WebView2 运行时，且随时可通过 WinGet 一键重装。\n\n是否继续？")))
                    return;

                RunAsyncCheck(T("Removing Microsoft Edge browser...", "Microsoft Edge kaldırılıyor...", "正在卸载 Microsoft Edge 浏览器..."), true, delegate
                {
                    bool ok = AdvancedEngine.RemoveEdge(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("Microsoft Edge removal finished (see Console).", "Microsoft Edge kaldırma işlemi tamamlandı (Konsola bakın).", "Microsoft Edge 卸载流程已完成（详见日志）。"));
            }
            else if (key == "adv_edge_reinstall")
            {
                if (_cfg.DemoMode || _isBusy) return;
                RunAsyncCheck(T("Reinstalling Microsoft Edge via WinGet...", "Microsoft Edge WinGet ile yeniden kuruluyor...", "正在通过 WinGet 重新安装 Microsoft Edge..."), true, delegate
                {
                    bool ok = AdvancedEngine.ReinstallEdge(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("Microsoft Edge installation finished.", "Microsoft Edge kurulumu tamamlandı.", "Microsoft Edge 重新安装完成。"));
            }
            else if (key == "adv_store_remove")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                if (!ConfirmExpertAction(
                    T("Remove Microsoft Store?", "Microsoft Store Kaldırılsın mı?", "确认卸载 Microsoft Store？"),
                    T("Removes Microsoft.WindowsStore for the current user via official Appx cmdlet.\n\nWinGet (App Installer) remains intact, and you can reinstall Microsoft Store anytime with 1 click (wsreset -i).\n\nContinue?",
                      "Microsoft Store resmi Appx komutu ile kaldırılacak.\n\nWinGet etkilenmez ve Microsoft Store'u istediğiniz zaman tek tıkla (wsreset -i) geri kurabilirsiniz.\n\nDevam edilsin mi?",
                      "将通过官方 Appx 命令卸载微软商店。\n\nWinGet 保持正常可用，随时可点击「重装微软商店 (wsreset -i)」一键恢复。\n\n是否继续？")))
                    return;

                RunAsyncCheck(T("Removing Microsoft Store...", "Microsoft Store kaldırılıyor...", "正在卸载 Microsoft Store..."), true, delegate
                {
                    bool ok = AdvancedEngine.RemoveStore(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("Microsoft Store removed cleanly.", "Microsoft Store kaldırıldı.", "Microsoft Store 已卸载。"));
            }
            else if (key == "adv_store_reinstall")
            {
                if (_cfg.DemoMode || _isBusy) return;
                RunAsyncCheck(T("Reinstalling Microsoft Store (wsreset -i)...", "Microsoft Store yeniden kuruluyor (wsreset -i)...", "正在通过 wsreset -i 重装微软商店..."), true, delegate
                {
                    bool ok = AdvancedEngine.ReinstallStore(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("Microsoft Store reinstall triggered (finishes in 10-30s).", "Microsoft Store geri yükleme başlatıldı (10-30 sn içinde tamamlanır).", "已触发微软商店重装（10-30 秒内在后台完成）。"));
            }
            else if (key == "adv_bl_disable")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                if (!ConfirmExpertAction(
                    T("Turn off BitLocker?", "BitLocker kapatılsın mı?", "确认关闭 BitLocker？"),
                    T("WinForge will block automatic Device Encryption and start decrypting the system drive (manage-bde -off).\n\nDecryption continues in the background and can take a long time; keep the PC plugged in. Make sure your recovery key is saved before you continue.\n\nContinue?",
                      "WinForge otomatik Cihaz Şifrelemesini engelleyecek ve sistem sürücüsünün şifresini çözmeye başlayacak (manage-bde -off).\n\nŞifre çözme arka planda sürer ve uzun sürebilir; bilgisayarı prize takılı tutun. Devam etmeden önce kurtarma anahtarınızın kayıtlı olduğundan emin olun.\n\nDevam edilsin mi?",
                      "WinForge 将阻止自动设备加密，并开始解密系统盘（manage-bde -off）。\n\n解密在后台进行，可能需要较长时间，请保持电源连接。继续前请确认已保存恢复密钥。\n\n是否继续？")))
                    return;
                RunAsyncCheck(T("Turning off BitLocker...", "BitLocker kapatılıyor...", "正在关闭 BitLocker..."), true, delegate
                {
                    bool ok = AdvancedEngine.DisableBitLocker(AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("BitLocker is turning off — decryption continues in the background.", "BitLocker kapatılıyor — şifre çözme arka planda sürüyor.", "BitLocker 正在关闭 — 解密将在后台继续。"),
                   T("BitLocker could not be turned off — see Console.", "BitLocker kapatılamadı — Konsola bakın.", "无法关闭 BitLocker — 请查看控制台。"));
            }
            else if (key == "adv_bl_allow")
            {
                if (_cfg.DemoMode || !_isAdmin || _isBusy) return;
                RunAsyncCheck(T("Allowing BitLocker / Device Encryption again...", "BitLocker / Cihaz Şifrelemesine yeniden izin veriliyor...", "正在重新允许 BitLocker / 设备加密..."), true, delegate
                {
                    bool ok = AdvancedEngine.AllowBitLocker(AppendLog);
                    AdvancedStatus st = AdvancedEngine.ReadFullStatus();
                    SafeInvoke(delegate { _content.AdvStatus = st; });
                    return ok;
                }, T("Device Encryption is allowed again — turn it on from the window that opened.", "Cihaz Şifrelemesine yeniden izin verildi — açılan pencereden etkinleştirin.", "已重新允许设备加密 — 请在打开的窗口中启用。"),
                   T("Could not change the BitLocker policy — see Console.", "BitLocker ilkesi değiştirilemedi — Konsola bakın.", "无法更改 BitLocker 策略 — 请查看控制台。"));
            }
            else if (key == "adv_reg_scan")
            {
                if (_cfg.DemoMode || _isBusy) return;
                RunAsyncTask(T("Scanning safe HKCU Registry keys (read-only)...", "Güvenli HKCU Kayıt Defteri anahtarları taranıyor...", "正在只读扫描安全 HKCU 注册表项..."), false, delegate
                {
                    RegistryScanResult scan = AdvancedEngine.ScanSafeRegistry();
                    AppendLog(string.Format("[Registry] Scan complete: {0} entries (MuiCache={1}, AppCompat={2}, AppSwitched={3}, MRU={4}).",
                        scan.TotalCount, scan.MuiCacheCount, scan.AppCompatCount, scan.AppSwitchedCount, scan.MruCount));
                    SafeInvoke(delegate { _content.RegScan = scan; });
                }, T("Safe Registry scan complete — review counts before cleaning.", "Kayıt Defteri taraması tamamlandı — temizlemeden önce sayıları inceleyin.", "安全注册表扫描完成 — 请核对数量后点击「备份并清理」。"));
            }
            else if (key == "adv_reg_clean")
            {
                if (_cfg.DemoMode || _isBusy || _content.RegScan == null || _content.RegScan.TotalCount == 0) return;
                int cnt = _content.RegScan.TotalCount;
                if (!ConfirmExpertAction(
                    T("Backup & Clean Registry?", "Kayıt Defteri Yedeklenip Temizlensin mi?", "确认备份并清理注册表？"),
                    string.Format(
                        T("WinForge will FIRST export a standard restorable .reg backup file to %APPDATA%\\WinForge\\backups\\, and THEN clean {0} verified stale HKCU entries.\n\nDouble-click the backup .reg file anytime to undo 100%.\n\nProceed?",
                          "WinForge ÖNCE %APPDATA%\\WinForge\\backups\\ klasörüne standart bir .reg yedek dosyası kaydedecek, ARDINDAN {0} doğrulanmış HKCU kalıntısını temizleyecek.\n\nYedek .reg dosyasına çift tıklayarak her şeyi %100 geri alabilirsiniz.\n\nDevam edilsin mi?",
                          "WinForge 将先导出标准可还原的 .reg 备份文件至 %APPDATA%\\WinForge\\backups\\，验证备份成功后再清理 {0} 项失效残留。\n\n随时双击备份 .reg 文件即可 100% 还原。\n\n是否继续？"),
                        cnt)))
                    return;

                RegistryScanResult targetScan = _content.RegScan;
                RunAsyncTask(T("Exporting .reg backup and cleaning safe HKCU entries...", ".reg yedeği alınıyor ve güvenli HKCU kayıtları temizleniyor...", "正在导出 .reg 备份并清理安全注册表残留..."), true, delegate
                {
                    string backupPath = System.IO.Path.Combine(
                        AdvancedEngine.GetBackupDirectory(),
                        "reg-cleanup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".reg");
                    int removed = AdvancedEngine.CleanScannedRegistry(Microsoft.Win32.Registry.CurrentUser, "HKEY_CURRENT_USER", targetScan, backupPath, AppendLog);
                    RegistryScanResult after = AdvancedEngine.ScanSafeRegistry();
                    after.LastBackupPath = targetScan.LastBackupPath;
                    SafeInvoke(delegate { _content.RegScan = after; });
                    AppendLog("[Registry] Remaining entries after clean: " + after.TotalCount + " (cleaned " + removed + ").");
                }, T("Registry backup saved & safe cleanup complete.", ".reg yedeği alındı ve güvenli temizlik tamamlandı.", "已完成 .reg 备份并安全清理注册表残留。"));
            }
        }

        // ==================== MICROWIN ====================
        private void OnMicroWinAction(string key, object payload)
        {
            MicroWinState mw = _content.MicroWin;
            if (key == "mw_download")
            {
                if (!_cfg.DemoMode) WinNative.OpenUrl("https://www.microsoft.com/software-download/windows11");
                return;
            }
            if (_isBusy || mw.Reading) return;
            if (key == "mw_pick_iso") MicroWinPickIso();
            else if (key == "mw_edition")
            {
                WimImageInfo im = payload as WimImageInfo;
                if (im == null || !im.Supported) return;
                mw.Options.ImageIndex = im.Index;
                if (!mw.OutputChosen) MicroWinDefaultOutput();
            }
            else if (key == "mw_opt")
            {
                string id = payload as string;
                if (id == null) return;
                if (id == "account" && !mw.Options.LocalAccount) MicroWinEditAccount();
                else if (id == "drivers" && string.IsNullOrEmpty(mw.Options.DriverFolder)) MicroWinPickDrivers();
                else mw.Toggle(id);
            }
            else if (key == "mw_account") MicroWinEditAccount();
            else if (key == "mw_drivers") MicroWinPickDrivers();
            else if (key == "mw_workdir") MicroWinPickWorkDir();
            else if (key == "mw_out") MicroWinPickOutput();
            else if (key == "mw_build") MicroWinBuild();
            else if (key == "mw_open")
            {
                if (!_cfg.DemoMode && System.IO.File.Exists(mw.LastOutput)) WinNative.ShowInExplorer(mw.LastOutput);
                return;
            }
            _content.Invalidate();
            Invalidate();
        }

        private void MicroWinRefreshFreeSpace()
        {
            MicroWinState mw = _content.MicroWin;
            try { mw.WorkFreeBytes = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(mw.Options.WorkDir))).AvailableFreeSpace; }
            catch { mw.WorkFreeBytes = -1; }
            _content.Invalidate();
        }

        private void MicroWinDefaultOutput()
        {
            MicroWinState mw = _content.MicroWin;
            WimImageInfo sel = mw.Selected;
            if (sel == null || string.IsNullOrEmpty(mw.Options.IsoPath)) { mw.Options.OutputIso = null; return; }
            string dir = System.IO.Path.GetDirectoryName(mw.Options.IsoPath);
            mw.Options.OutputIso = System.IO.Path.Combine(dir, MicroWinEngine.DefaultOutputName(sel));
        }

        private void MicroWinStatus(string text, bool ok)
        {
            _statusText = text;
            _statusIsSuccess = ok;
            _content.Invalidate();
            Invalidate();
        }

        private void MicroWinPickIso()
        {
            if (_cfg.DemoMode) return;
            string iso;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = T("Choose a Windows 11 ISO", "Windows 11 ISO'su seçin", "选择 Windows 11 ISO");
                dlg.Filter = T("Disc images (*.iso)|*.iso", "Disk görüntüleri (*.iso)|*.iso", "光盘映像 (*.iso)|*.iso");
                string dl = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (System.IO.Directory.Exists(dl)) dlg.InitialDirectory = dl;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                iso = dlg.FileName;
            }
            MicroWinState mw = _content.MicroWin;
            mw.Options.IsoPath = iso;
            mw.IsoName = System.IO.Path.GetFileName(iso);
            try { mw.IsoBytes = new System.IO.FileInfo(iso).Length; } catch { mw.IsoBytes = 0; }
            mw.Images = new List<WimImageInfo>();
            mw.Options.ImageIndex = 0;
            mw.Error = "";
            mw.LastOutput = "";
            mw.Reading = true;
            if (!mw.OutputChosen) mw.Options.OutputIso = null;
            MicroWinRefreshFreeSpace();
            AppendLog("[MicroWin] Reading " + iso);
            RunAsyncCheck(T("Reading the editions in the ISO...", "ISO'daki sürümler okunuyor...", "正在读取 ISO 中的版本..."), false, delegate
            {
                string error = null;
                List<WimImageInfo> images = null;
                try { images = MicroWinReadIso(iso, out error); }
                finally
                {
                    List<WimImageInfo> found = images;
                    string err = error;
                    SafeInvoke(delegate
                    {
                        mw.Reading = false;
                        if (!string.Equals(mw.Options.IsoPath, iso, StringComparison.OrdinalIgnoreCase)) return;
                        mw.Images = found ?? new List<WimImageInfo>();
                        mw.Error = err ?? (found == null ? T("The ISO could not be read.", "ISO okunamadı.", "无法读取此 ISO。") : "");
                        WimImageInfo pick = null;
                        foreach (WimImageInfo w in mw.Images)
                            if (w.Supported && string.Equals(w.EditionId, "Professional", StringComparison.OrdinalIgnoreCase)) { pick = w; break; }
                        if (pick == null) foreach (WimImageInfo w in mw.Images) if (w.Supported) { pick = w; break; }
                        mw.Options.ImageIndex = (pick != null && mw.Error.Length == 0) ? pick.Index : 0;
                        if (!mw.OutputChosen) MicroWinDefaultOutput();
                        _content.Invalidate();
                    });
                }
                return error == null && images != null;
            }, T("ISO ready — choose the edition and options, then click 'Create MicroWin ISO'.",
                 "ISO hazır — sürümü ve seçenekleri belirleyip 'MicroWin ISO Oluştur'a tıklayın.",
                 "ISO 已就绪 — 选择版本和选项后点击「生成 MicroWin ISO」。"),
               T("This ISO cannot be used — the reason is shown in the MicroWin tab.",
                 "Bu ISO kullanılamıyor — nedeni MicroWin sekmesinde yazıyor.",
                 "无法使用此 ISO — 原因见 MicroWin 页。"));
        }

        /// <summary>Opens the ISO read-only, lists its editions and closes it again. Errors come back localized.</summary>
        private List<WimImageInfo> MicroWinReadIso(string iso, out string error)
        {
            error = null;
            bool ours;
            string root;
            try { root = DiskImage.Attach(iso, out ours, AppendLog); }
            catch (Exception ex)
            {
                AppendLog("[MicroWin] " + ex.Message);
                error = T("Windows could not open this file as a disc image.", "Windows bu dosyayı disk görüntüsü olarak açamadı.", "Windows 无法将此文件作为光盘映像打开。");
                return null;
            }
            try
            {
                string img = null;
                foreach (string n in new string[] { "install.wim", "install.esd" })
                {
                    string p = System.IO.Path.Combine(root, "sources\\" + n);
                    if (System.IO.File.Exists(p)) { img = p; break; }
                }
                if (img == null)
                {
                    error = System.IO.File.Exists(System.IO.Path.Combine(root, @"sources\install.swm"))
                        ? T("Split images (install.swm) are not supported — use the ISO from Microsoft's website.", "Bölünmüş görüntüler (install.swm) desteklenmiyor — Microsoft sitesindeki ISO'yu kullanın.", "不支持分卷映像 (install.swm) — 请使用微软官网的 ISO。")
                        : T("This is not a Windows installation ISO (sources\\install.wim is missing).", "Bu bir Windows kurulum ISO'su değil (sources\\install.wim yok).", "这不是 Windows 安装 ISO（缺少 sources\\install.wim）。");
                    return null;
                }
                if (!System.IO.File.Exists(System.IO.Path.Combine(root, @"sources\boot.wim")) || !System.IO.File.Exists(System.IO.Path.Combine(root, @"efi\microsoft\boot\efisys.bin")))
                {
                    error = T("This ISO is not bootable Windows installation media (boot files are missing).", "Bu ISO önyüklenebilir bir Windows kurulum medyası değil (önyükleme dosyaları yok).", "此 ISO 不是可启动的 Windows 安装介质（缺少启动文件）。");
                    return null;
                }
                List<WimImageInfo> list = WimInfo.Read(img);
                AppendLog("[MicroWin] " + System.IO.Path.GetFileName(img) + ": " + list.Count + " edition(s)");
                bool any = false;
                foreach (WimImageInfo w in list)
                {
                    AppendLog("  " + w.Index + ". " + w.Title + " · " + w.VersionText + " · " + w.ArchName + " · " + w.DefaultLanguage + (w.Supported ? "" : "  (not supported)"));
                    if (w.Supported) any = true;
                }
                if (!any)
                {
                    WimImageInfo first = list.Count > 0 ? list[0] : null;
                    if (first != null && first.IsWindows11 && first.IsClient && !first.IsX64)
                        error = string.Format(T("This is a {0} ISO — MicroWin builds 64-bit (x64) Windows 11 ISOs.", "Bu bir {0} ISO'su — MicroWin 64 bit (x64) Windows 11 ISO'ları oluşturur.", "这是 {0} ISO — MicroWin 仅支持 64 位 (x64) Windows 11 ISO。"), first.ArchName);
                    else
                        error = T("This ISO has no Windows 11 edition — MicroWin works with Windows 11 (x64) ISOs.", "Bu ISO'da Windows 11 sürümü yok — MicroWin Windows 11 (x64) ISO'larıyla çalışır.", "此 ISO 中没有 Windows 11 版本 — MicroWin 仅支持 Windows 11 (x64) ISO。");
                }
                return list;
            }
            catch (Exception ex)
            {
                AppendLog("[MicroWin] " + ex.Message);
                error = T("The Windows image inside this ISO could not be read.", "Bu ISO'daki Windows görüntüsü okunamadı.", "无法读取此 ISO 中的 Windows 映像。");
                return null;
            }
            finally
            {
                if (ours) DiskImage.Detach(iso, AppendLog);
            }
        }

        private void MicroWinEditAccount()
        {
            if (_cfg.DemoMode) return;
            MicroWinOptions o = _content.MicroWin.Options;
            using (MicroWinAccountDialog dlg = new MicroWinAccountDialog(Lang, _scale, o.LocalAccount ? o.UserName : "", o.LocalAccount ? o.Password : ""))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                o.LocalAccount = true;
                o.UserName = dlg.AccountName;
                o.Password = dlg.AccountPassword;
            }
        }

        private void MicroWinPickDrivers()
        {
            if (_cfg.DemoMode) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = T("Choose a folder with drivers (.inf files, subfolders included)", "Sürücülerin olduğu klasörü seçin (.inf dosyaları, alt klasörler dahil)", "选择包含驱动程序的文件夹（.inf 文件，含子文件夹）");
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                int infs = 0;
                try { infs = System.IO.Directory.GetFiles(dlg.SelectedPath, "*.inf", System.IO.SearchOption.AllDirectories).Length; } catch { }
                if (infs == 0)
                {
                    MicroWinStatus(T("That folder has no driver (.inf) files.", "Bu klasörde sürücü (.inf) dosyası yok.", "该文件夹中没有驱动 (.inf) 文件。"), false);
                    return;
                }
                _content.MicroWin.Options.DriverFolder = dlg.SelectedPath;
                MicroWinStatus(string.Format(T("{0} driver package(s) will be added.", "{0} sürücü paketi eklenecek.", "将添加 {0} 个驱动包。"), infs), true);
            }
        }

        private void MicroWinPickWorkDir()
        {
            if (_cfg.DemoMode) return;
            MicroWinState mw = _content.MicroWin;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = string.Format(T("Choose a drive or folder for the temporary work folder (local NTFS drive, about {0} free space).",
                    "Geçici çalışma klasörü için sürücü veya klasör seçin (yerel NTFS sürücü, yaklaşık {0} boş alan).",
                    "选择用于临时工作文件夹的磁盘或文件夹（本地 NTFS 磁盘，约需 {0} 可用空间）。"),
                    (MicroWinEngine.RequiredWorkBytes(mw.IsoBytes > 0 ? mw.IsoBytes : 6L * MicroWinEngine.GB) / MicroWinEngine.GB) + " GB");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string work = MicroWinEngine.WorkDirIn(dlg.SelectedPath);
                string why = MicroWinEngine.CheckWorkDir(work, Lang);
                if (why != null) { MicroWinStatus(why, false); return; }
                mw.Options.WorkDir = work;
                MicroWinRefreshFreeSpace();
            }
        }

        private void MicroWinPickOutput()
        {
            if (_cfg.DemoMode) return;
            MicroWinState mw = _content.MicroWin;
            if (mw.Selected == null) return;
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = T("Save the MicroWin ISO as", "MicroWin ISO'sunu kaydet", "MicroWin ISO 保存为");
                dlg.Filter = T("Disc images (*.iso)|*.iso", "Disk görüntüleri (*.iso)|*.iso", "光盘映像 (*.iso)|*.iso");
                string cur = mw.Options.OutputIso;
                if (string.IsNullOrEmpty(cur)) { MicroWinDefaultOutput(); cur = mw.Options.OutputIso; }
                try
                {
                    dlg.InitialDirectory = System.IO.Path.GetDirectoryName(cur);
                    dlg.FileName = System.IO.Path.GetFileName(cur);
                }
                catch { }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                mw.Options.OutputIso = dlg.FileName;
                mw.OutputChosen = true;
            }
        }

        private void MicroWinBuild()
        {
            if (_cfg.DemoMode || !_isAdmin) return;
            MicroWinState mw = _content.MicroWin;
            WimImageInfo sel = mw.Selected;
            if (sel == null) return;
            MicroWinOptions o = mw.Options.Clone();
            o.Lang = Lang;
            o.WinForgeExe = Application.ExecutablePath;
            try { mw.IsoBytes = new System.IO.FileInfo(o.IsoPath).Length; } catch { }
            string why = MicroWinEngine.Validate(o, sel, mw.IsoBytes);
            if (why != null)
            {
                MicroWinStatus(why, false);
                MessageBox.Show(this, why, "MicroWin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            long need = MicroWinEngine.RequiredWorkBytes(mw.IsoBytes);
            string msg = string.Format(T(
                "Create a MicroWin ISO now?\n\nSource: {0} · {1}\nNew ISO: {2}\n\nThis takes about 20–60 minutes and temporarily uses up to {3} in {4}. This PC itself is not changed.",
                "MicroWin ISO'su şimdi oluşturulsun mu?\n\nKaynak: {0} · {1}\nYeni ISO: {2}\n\nYaklaşık 20–60 dakika sürer ve {4} içinde geçici olarak en fazla {3} alan kullanır. Bu bilgisayarın kendisi değişmez.",
                "现在生成 MicroWin ISO 吗？\n\n源：{0} · {1}\n新 ISO：{2}\n\n约需 20–60 分钟，并在 {4} 中临时占用最多 {3}。不会更改本机。"),
                mw.IsoName, sel.Title, o.OutputIso, (need / MicroWinEngine.GB) + " GB", o.WorkDir);
            if (System.IO.File.Exists(o.OutputIso))
                msg += "\n\n" + T("The existing file with this name will be replaced.", "Bu adda var olan dosyanın yerine yenisi yazılacak.", "将替换同名的现有文件。");
            if (MessageBox.Show(this, msg, "MicroWin", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) != DialogResult.Yes) return;

            mw.LastOutput = "";
            _microWinRunning = true;
            int lastPermille = -1;
            string lastTitle = null;
            RunAsyncCheck(T("Creating the MicroWin ISO...", "MicroWin ISO'su oluşturuluyor...", "正在生成 MicroWin ISO..."), true, delegate
            {
                MicroWinResult result = MicroWinResult.Failed;
                string output = null;
                try
                {
                    result = MicroWinEngine.Build(o, AppendLog, delegate(double p, string title)
                    {
                        int pm = (int)(p * 1000);
                        if (pm == lastPermille && title == lastTitle) return;
                        lastPermille = pm; lastTitle = title;
                        SafeInvoke(delegate
                        {
                            if (!_isBusy || _cancelFlag) return;
                            _progressRatio = (float)p;
                            _statusText = title + "  " + (p * 100).ToString("0", Loc.Culture(Lang)) + "%";
                            Invalidate();
                        });
                    }, delegate { return _cancelFlag; }, out output);
                }
                finally { _microWinRunning = false; }
                if (result == MicroWinResult.Success)
                {
                    long len = 0;
                    try { len = new System.IO.FileInfo(output).Length; } catch { }
                    SafeInvoke(delegate { mw.LastOutput = output; mw.LastOutputBytes = len; MicroWinRefreshFreeSpace(); });
                }
                else SafeInvoke(delegate { MicroWinRefreshFreeSpace(); });
                if (_closeWhenIdle) SafeInvoke(delegate { Close(); });
                return result == MicroWinResult.Success;
            }, T("MicroWin ISO created and checked: ", "MicroWin ISO'su oluşturuldu ve denetlendi: ", "MicroWin ISO 已生成并通过校验：") + o.OutputIso,
               T("MicroWin could not create the ISO — the reason is in the Console. Nothing on this PC was changed.",
                 "MicroWin ISO'yu oluşturamadı — nedeni Konsolda. Bu bilgisayarda hiçbir şey değişmedi.",
                 "MicroWin 未能生成 ISO — 原因见控制台。本机未做任何更改。"));
        }

        private bool ConfirmExpertAction(string title, string message)
        {
            return MessageBox.Show(this, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void ApplyTweaksAsync()
        {
            if (!_content.TweaksReady) return;
            List<string> risky = new List<string>();
            bool adminWork = false;
            foreach (TweakDefinition t in _content.Tweaks)
            {
                if (!t.IsChangePending) continue;
                if (t.RequiresAdmin && _isAdmin) adminWork = true;
                if (t.Caution && t.DesiredState) risky.Add(t.GetName(Lang));
            }
            if (risky.Count > 0 && !ConfirmExpertAction(
                T("Apply advanced tweaks?", "Gelişmiş ayarlar uygulansın mı?", "确认应用高级优化？"),
                T("These tweaks can break some apps, games or network features:", "Bu ayarlar bazı uygulamaları, oyunları veya ağ özelliklerini bozabilir:", "以下优化可能影响部分应用、游戏或网络功能：") +
                "\n\n• " + string.Join("\n• ", risky.ToArray()) + "\n\n" +
                T("Each one can be reverted later with 1 click. Continue?", "Her biri daha sonra tek tıkla geri alınabilir. Devam edilsin mi?", "每项均可随时一键还原。是否继续？")))
                return;

            bool makeRp = adminWork && !_restorePointMade;
            SetBusy(true, makeRp
                ? T("Creating a System Restore Point before changing system settings...", "Sistem ayarları değişmeden önce Geri Yükleme Noktası oluşturuluyor...", "更改系统设置前正在创建系统还原点...")
                : T("Applying tweaks...", "Ayarlar uygulanıyor...", "正在应用优化..."), true);
            QueueSafe(delegate
            {
                if (makeRp)
                {
                    bool rp = UpdatesAndRepairEngine.CreateRestorePoint("WinForge - before tweaks", AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    if (rp) _restorePointMade = true;
                    else AppendLog("[WARN] No restore point was created. Every tweak still stores its exact original value for a 1-click revert.");
                    SafeInvoke(delegate { _statusText = T("Applying tweaks...", "Ayarlar uygulanıyor...", "正在应用优化..."); _progressRatio = 0.5f; Invalidate(); });
                }
                if (_cancelFlag)
                {
                    SafeInvoke(delegate
                    {
                        _isBusy = false; _progressRatio = 1f;
                        _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                        _statusText = T("Task cancelled by user — no tweak was changed.", "İşlem kullanıcı tarafından durduruldu — hiçbir ayar değişmedi.", "任务已由用户取消 — 未更改任何优化。");
                        _statusIsSuccess = false;
                        Invalidate();
                    });
                    return;
                }
                TweakApplyResult res = TweaksEngine.ApplyPendingChanges(_content.Tweaks, _isAdmin, AppendLog);
                SafeInvoke(delegate
                {
                    _isBusy = false;
                    _progressRatio = 1f;
                    _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                    _statusIsSuccess = (res.FailedCount == 0);
                    string msg = string.Format(
                        T("Done: {0} applied · {1} reverted", "Tamamlandı: {0} uygulandı · {1} geri alındı", "完成：已应用 {0} 项 · 已还原 {1} 项"),
                        res.AppliedCount, res.RevertedCount);
                    if (res.FailedCount > 0)
                        msg += string.Format(T(" · {0} FAILED and rolled back: {1}", " · {0} BAŞARISIZ ve geri alındı: {1}", " · {0} 项失败并已回滚：{1}"), res.FailedCount, string.Join(", ", res.Failed.ToArray()));
                    if (res.SkippedAdminCount > 0)
                        msg += string.Format(T(" · {0} need Admin", " · {0} yönetici gerektiriyor", " · {0} 项需管理员"), res.SkippedAdminCount);
                    if (res.RebootRequired)
                        msg += T(" · Restart Windows to finish", " · Bitirmek için Windows'u yeniden başlatın", " · 重启 Windows 后完全生效");
                    else if (res.RecommendExplorerRestart)
                        msg += T(" · Tip: click 'Restart Explorer'", " · İpucu: 'Gezgini Yenile'ye tıklayın", " · 提示：点击「重启资源管理器」");
                    _statusText = msg;
                    Invalidate();
                });
            });
        }

        private void InstallSelectedAppsAsync() { RunAppBatch("install"); }

        /// <summary>verb = install | uninstall | upgrade, for the selected apps with the active package manager.</summary>
        private void RunAppBatch(string verb)
        {
            if (_isBusy || _cfg.DemoMode) return;
            PkgManager mgr = _content.Manager;
            string mgrName = mgr == PkgManager.Winget ? "WinGet" : "Chocolatey";
            List<WingetAppItem> sel = new List<WingetAppItem>();
            foreach (WingetAppItem a in _content.Apps) if (a.Selected && a.SupportedBy(mgr)) sel.Add(a);
            if (sel.Count == 0) return;
            if (mgr == PkgManager.Chocolatey && !_isAdmin)
            {
                _statusText = T("Chocolatey needs Administrator rights — click 'Admin ↗' in the top bar.", "Chocolatey yönetici izni ister — üstteki 'Yönetici ↗' butonuna tıklayın.", "Chocolatey 需要管理员权限 — 请点击右上角「管理员 ↗」。");
                _statusIsSuccess = false; Invalidate();
                return;
            }
            if (verb == "uninstall")
            {
                List<string> names = new List<string>();
                foreach (WingetAppItem a in sel) names.Add(a.Name);
                if (!ConfirmExpertAction(
                    T("Uninstall selected apps?", "Seçilen uygulamalar kaldırılsın mı?", "确认卸载所选软件？"),
                    string.Format(T("Uninstall {0} app(s) with {1}?", "{0} uygulama {1} ile kaldırılsın mı?", "使用 {1} 卸载 {0} 款软件？"), sel.Count, mgrName) +
                    "\n\n• " + string.Join("\n• ", names.ToArray())))
                    return;
            }
            string verbTxt = verb == "install" ? T("Installing", "Kuruluyor", "正在安装")
                           : (verb == "uninstall" ? T("Uninstalling", "Kaldırılıyor", "正在卸载") : T("Upgrading", "Güncelleniyor", "正在更新"));
            SetBusy(true, verbTxt + " (" + mgrName + ")...", true);

            QueueSafe(delegate
            {
                int okCnt, failCnt;
                WingetEngine.RunBatch(mgr, verb, sel, AppendLog,
                    delegate(int done, int total, string name)
                    {
                        SafeInvoke(delegate
                        {
                            _progressRatio = (float)done / Math.Max(1, total);
                            if (!string.IsNullOrEmpty(name))
                                _statusText = string.Format("{0} [{1}/{2}]: {3}...", verbTxt, done + 1, total, name);
                            Invalidate();
                        });
                    },
                    delegate { return _cancelFlag || IsDisposed; },
                    out okCnt, out failCnt);
                bool cancelled = _cancelFlag;

                SafeInvoke(delegate
                {
                    _isBusy = false; _progressRatio = 1f;
                    _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                    _statusIsSuccess = (failCnt == 0 && !cancelled);
                    _statusText = string.Format(
                        T("{0} finished: {1} OK · {2} failed (see Console).", "{0} tamamlandı: {1} başarılı · {2} başarısız (Konsola bakın).", "{0} 完成：{1} 个成功 · {2} 个失败（详见控制台）。"),
                        mgrName, okCnt, failCnt);
                    if (cancelled) _statusText += " " + T("(stopped by user)", "(kullanıcı durdurdu)", "（已由用户停止）");
                    Invalidate();
                });
            });
        }

        private void RunAsyncTask(string startMsg, bool openConsole, Action work, string doneMsg)
        {
            RunAsyncCheck(startMsg, openConsole, delegate { work(); return true; }, doneMsg, null);
        }

        private void RunAsyncCheck(string startMsg, bool openConsole, Func<bool> work, string doneMsg)
        {
            RunAsyncCheck(startMsg, openConsole, work, doneMsg, null);
        }

        /// <summary>Runs work on the thread pool; the status bar reports done / failed / error / cancelled truthfully.</summary>
        private void RunAsyncCheck(string startMsg, bool openConsole, Func<bool> work, string doneMsg, string failMsg)
        {
            SetBusy(true, startMsg, openConsole);
            _progressRatio = 0.25f;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                bool hadError = false, ok = false;
                try { ok = work(); }
                catch (Exception ex) { hadError = true; Log.Error("task: " + startMsg, ex); AppendLog("[ERROR] " + ex.Message); }
                bool wasCancelled = _cancelFlag;
                SafeInvoke(delegate
                {
                    _isBusy = false; _progressRatio = 1f;
                    _content.Configure(_scale, Lang, _activeTab, _isAdmin, false);
                    if (wasCancelled)
                    {
                        _statusText = T("Task cancelled by user.", "İşlem kullanıcı tarafından durduruldu.", "任务已由用户取消。");
                        _statusIsSuccess = false;
                    }
                    else if (hadError)
                    {
                        _statusText = T("Task finished with errors — check Console for details.", "İşlem hata ile tamamlandı — ayrıntılar için Konsola bakın.", "任务执行出现错误，请查看控制台日志。");
                        _statusIsSuccess = false;
                    }
                    else if (!ok)
                    {
                        _statusText = failMsg ?? T("Task finished with warnings — check Console for details.", "İşlem uyarılarla tamamlandı — ayrıntılar için Konsola bakın.", "任务完成但有警告，请查看控制台日志。");
                        _statusIsSuccess = false;
                    }
                    else
                    {
                        _statusText = doneMsg;
                        _statusIsSuccess = true;
                    }
                    Invalidate();
                });
            });
        }

        private List<WingetAppItem> GetSelectedApps()
        {
            List<WingetAppItem> r = new List<WingetAppItem>();
            foreach (WingetAppItem a in _content.Apps) if (a.Selected) r.Add(a);
            return r;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string found = "";
            for (int i = _chromeZones.Count - 1; i >= 0; i--)
            {
                if (_chromeZones[i].Rect.Contains(e.Location)) { found = _chromeZones[i].ActionKey; break; }
            }
            if (found != _hoverKey)
            {
                _hoverKey = found;
                Cursor = !string.IsNullOrEmpty(found) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!string.IsNullOrEmpty(_hoverKey)) { _hoverKey = ""; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            for (int i = _chromeZones.Count - 1; i >= 0; i--)
            {
                if (_chromeZones[i].Rect.Contains(e.Location))
                {
                    HandleChromeClick(_chromeZones[i].ActionKey);
                    break;
                }
            }
        }

        private void HandleChromeClick(string key)
        {
            if (key == "lang_tr") SetLanguage("tr");
            else if (key == "lang_en") SetLanguage("en");
            else if (key == "lang_zh") SetLanguage("zh");
            else if (key == "tab_0") SwitchTab(0);
            else if (key == "tab_1") SwitchTab(1);
            else if (key == "tab_2") SwitchTab(2);
            else if (key == "tab_3") SwitchTab(3);
            else if (key == "tab_4") SwitchTab(4);
            else if (key == "tab_5") SwitchTab(5);
            else if (key == "tab_6") SwitchTab(6);
            else if (key == "cfg_export") ExportConfigProfile();
            else if (key == "cfg_import") { if (_content.TweaksReady) ImportConfigProfile(); }
            else if (key == "elevate") { if (!_isAdmin && !_cfg.DemoMode && !_isBusy && WinNative.RestartAsAdministrator("--tab " + _activeTab)) Close(); }
            else if (key == "toggle_console") { _consoleOpen = !_consoleOpen; LayoutAll(); Invalidate(); }
            else if (key == "cancel_task") { _cancelFlag = true; AppendLog("Cancelling current task..."); }
            else if (key == "quick_restore")
            {
                SwitchTab(4);
                if (!_cfg.DemoMode && !_isAdmin)
                {
                    _statusText = T("Creating a System Restore Point requires Administrator rights — click 'Admin ↗' in the top bar.",
                        "Sistem Geri Yükleme Noktası oluşturmak Yönetici izni gerektirir — üstteki 'Yönetici ↗' butonuna tıklayın.",
                        "创建系统还原点需要管理员权限 — 请点击右上角「管理员 ↗」提权后再操作。");
                    _statusIsSuccess = false;
                    Invalidate();
                }
                else if (!_cfg.DemoMode && _isAdmin && !_isBusy)
                {
                    foreach (RepairActionItem r in _content.Repairs)
                        if (r.Id == "restore_point") { OnContentAction("repair_run", r); break; }
                }
            }
            else if (key == "app_install") InstallSelectedAppsAsync();
            else if (key == "app_upgrade_all")
            {
                if (_cfg.DemoMode || _isBusy) return;
                PkgManager mgr = _content.Manager;
                if (mgr == PkgManager.Chocolatey && !_isAdmin) { RunAppBatch("upgrade"); return; }
                RunAsyncCheck(mgr == PkgManager.Winget
                        ? T("Upgrading all installed apps via WinGet...", "Tüm kurulu uygulamalar WinGet ile güncelleniyor...", "正在通过 WinGet 更新所有已安装软件...")
                        : T("Upgrading all Chocolatey packages...", "Tüm Chocolatey paketleri güncelleniyor...", "正在更新所有 Chocolatey 软件包..."), true, delegate
                {
                    int rc = WingetEngine.UpgradeAllApps(mgr, AppendLog, delegate { return _cancelFlag || IsDisposed; });
                    return mgr == PkgManager.Winget ? WingetEngine.IsWingetSuccess(rc) : WingetEngine.IsChocoSuccess(rc);
                }, T("Upgrade finished.", "Güncelleme tamamlandı.", "全部更新完成。"),
                   T("Upgrade finished with warnings — some apps could not be upgraded (see Console).", "Güncelleme uyarılarla bitti — bazı uygulamalar güncellenemedi (Konsola bakın).", "更新完成但有警告 — 部分软件未能更新（详见控制台）。"));
            }
            else if (key == "app_detect")
            {
                if (_cfg.DemoMode || _isBusy) return;
                PkgManager mgr = _content.Manager;
                RunAsyncTask(T("Detecting installed apps...", "Kurulu uygulamalar taranıyor...", "正在扫描本机已安装的软件..."), false, delegate
                {
                    int found = WingetEngine.DetectInstalledApps(_content.Apps, mgr, delegate { return _cancelFlag || IsDisposed; });
                    AppendLog("Detected " + found + " installed catalog apps.");
                }, T("Installed app detection complete.", "Kurulu uygulama taraması tamamlandı.", "已安装软件检测完成。"));
            }
            else if (key == "app_clear")
            {
                foreach (WingetAppItem a in _content.Apps) a.Selected = false;
                _content.Invalidate(); Invalidate();
            }
        }

        private void ExportConfigProfile()
        {
            if (_cfg.DemoMode || _isBusy) return;
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = T("Export WinForge Profile (JSON)", "WinForge Profilini Dışa Aktar (JSON)", "导出 WinForge 配置文件 (JSON)");
                dlg.Filter = "WinForge Config (*.json)|*.json";
                dlg.FileName = "winforge-profile.json";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        WinForgeConfigIo.ExportProfileToFile(dlg.FileName, _content.Apps, _content.Tweaks);
                        _statusText = T("Profile exported: ", "Profil dışa aktarıldı: ", "配置已导出至：") + dlg.FileName;
                        _statusIsSuccess = true;
                        AppendLog("[Config] Exported JSON profile -> " + dlg.FileName);
                        Invalidate();
                    }
                    catch (Exception ex)
                    {
                        AppendLog("[Config] Export error: " + ex.Message);
                        _statusText = T("Could not export profile — check file permissions or Console.",
                            "Profil dışa aktarılamadı — klasör izinlerini veya Konsolu kontrol edin.",
                            "导出配置失败 — 请检查目标目录权限或查看日志。");
                        _statusIsSuccess = false;
                        Invalidate();
                    }
                }
            }
        }

        private void ImportConfigProfile()
        {
            if (_cfg.DemoMode || _isBusy) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = T("Import WinForge Profile (JSON)", "WinForge Profilini İçe Aktar (JSON)", "导入 WinForge 配置文件 (JSON)");
                dlg.Filter = "WinForge Config (*.json)|*.json|All Files (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        int aCnt, tCnt;
                        if (WinForgeConfigIo.ImportProfileFromFile(dlg.FileName, _content.Apps, _content.Tweaks, _isAdmin, out aCnt, out tCnt))
                        {
                            _statusText = string.Format(
                                T("Profile imported: {0} apps selected · {1} tweaks queued (click Apply to execute).",
                                  "Profil içe aktarıldı: {0} uygulama seçildi · {1} ayar işaretlendi (Uygula ile onaylayın).",
                                  "已导入配置：勾选 {0} 款软件 · 标记 {1} 项优化（核对后点击应用生效）。"),
                                aCnt, tCnt);
                            _statusIsSuccess = true;
                            AppendLog("[Config] Imported JSON profile (" + aCnt + " apps, " + tCnt + " tweaks).");
                            _content.Invalidate(); Invalidate();
                        }
                        else
                        {
                            _statusText = T("Selected JSON file contained no matching WinForge apps or tweaks.",
                                "Seçilen JSON dosyasında geçerli WinForge uygulaması veya ayarı bulunamadı.",
                                "所选 JSON 文件未包含有效的 WinForge 软件或优化项。");
                            _statusIsSuccess = false;
                            Invalidate();
                        }
                    }
                    catch (Exception ex)
                    {
                        AppendLog("[Config] Import error: " + ex.Message);
                        _statusText = T("Could not read JSON profile — check Console for details.",
                            "JSON profili okunamadı — ayrıntılar için Konsola bakın.",
                            "读取配置文件失败 — 请打开日志查看详情。");
                        _statusIsSuccess = false;
                        Invalidate();
                    }
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Control && !e.Alt && e.KeyCode == Keys.L && !_txtSearch.Focused)
            {
                if (Lang == "tr") SetLanguage("en");
                else if (Lang == "zh") SetLanguage("tr");
                else SetLanguage("zh");
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(ColBg);
            _chromeZones.Clear();

            DrawTopHeader(g);
            DrawTabStrip(g);
            if (_activeTab == 0) DrawAppsToolbar(g);
            DrawFooterBar(g);
        }

        private void DrawTopHeader(Graphics g)
        {
            float pad = Sf(20f);
            float w = ClientSize.Width;

            // Forge hexagon / bolt emblem
            DrawForgeIcon(g, new RectangleF(pad, Sf(14f), Sf(20f), Sf(22f)));

            DrawStr(g, "WINFORGE", _fBrand, ColTextPrimary, new RectangleF(pad + Sf(27f), Sf(13f), Sf(106f), Sf(24f)), StringAlignment.Near);

            // OS Version badge
            RectangleF osRc = new RectangleF(pad + Sf(134f), Sf(15f), Sf(172f), Sf(22f));
            DrawBox(g, osRc, Sf(6f), ColCard, ColBorder);
            DrawStr(g, _osBadge, _fSmallPill, ColTextSecondary, osRc, StringAlignment.Center);

            // Right: Language 3-way pill + Admin pill
            RectangleF langPill = new RectangleF(w - pad - Sf(96f), Sf(14f), Sf(96f), Sf(23f));
            float wTr = Sf(29f), wEn = Sf(29f), wZh = langPill.Width - wTr - wEn;
            RectangleF rTr = new RectangleF(langPill.X, langPill.Y, wTr, langPill.Height);
            RectangleF rEn = new RectangleF(rTr.Right, langPill.Y, wEn, langPill.Height);
            RectangleF rZh = new RectangleF(rEn.Right, langPill.Y, wZh, langPill.Height);

            bool lHov = _hoverKey == "lang_tr" || _hoverKey == "lang_en" || _hoverKey == "lang_zh";
            DrawBox(g, langPill, Sf(6f), lHov ? ColBtnHover : ColCard, lHov ? Color.FromArgb(72, 85, 104) : ColBorder);
            DrawStr(g, "TR", _fSmallPill, Lang == "tr" ? ColSafe : (_hoverKey == "lang_tr" ? ColTextPrimary : ColTextMuted), rTr, StringAlignment.Center);
            DrawStr(g, "EN", _fSmallPill, Lang == "en" ? ColSafe : (_hoverKey == "lang_en" ? ColTextPrimary : ColTextMuted), rEn, StringAlignment.Center);
            DrawStr(g, "中文", _fLangZh, Lang == "zh" ? ColSafe : (_hoverKey == "lang_zh" ? ColTextPrimary : ColTextMuted), rZh, StringAlignment.Center);
            using (Pen sep = new Pen(ColDivider, 1f))
            {
                g.DrawLine(sep, rTr.Right, langPill.Y + Sf(4f), rTr.Right, langPill.Bottom - Sf(4f));
                g.DrawLine(sep, rEn.Right, langPill.Y + Sf(4f), rEn.Right, langPill.Bottom - Sf(4f));
            }
            _chromeZones.Add(new ClickZone(rTr, "lang_tr", null));
            _chromeZones.Add(new ClickZone(rEn, "lang_en", null));
            _chromeZones.Add(new ClickZone(rZh, "lang_zh", null));

            RectangleF admRc = new RectangleF(langPill.X - Sf(86f), Sf(14f), Sf(78f), Sf(23f));
            bool aHov = !_isAdmin && _hoverKey == "elevate";
            DrawBox(g, admRc, Sf(6f),
                _isAdmin ? Color.FromArgb(18, 46, 36) : (aHov ? ColBtnHover : ColCard),
                _isAdmin ? Color.FromArgb(38, 128, 96) : (aHov ? ColSafe : ColBorder));
            DrawStr(g, _isAdmin ? T("Admin", "Yönetici", "管理员") : T("Admin ↗", "Yönetici ↗", "管理员 ↗"),
                _fSmallPill, _isAdmin ? ColSafe : (aHov ? ColTextPrimary : ColTextSecondary), admRc, StringAlignment.Center);
            if (!_isAdmin) _chromeZones.Add(new ClickZone(admRc, "elevate", null));

            // Compact JSON Profile Export / Import pills
            RectangleF expRc = new RectangleF(admRc.X - Sf(76f), Sf(14f), Sf(68f), Sf(23f));
            bool eHov = !_isBusy && _hoverKey == "cfg_export";
            DrawBox(g, expRc, Sf(6f), eHov ? ColBtnHover : ColCard, eHov ? ColCyan : ColBorder);
            DrawStr(g, T("Export", "Dışa Aktar", "导出"), _fSmallPill, eHov ? ColTextPrimary : ColTextSecondary, expRc, StringAlignment.Center);
            if (!_isBusy) _chromeZones.Add(new ClickZone(expRc, "cfg_export", null));

            RectangleF impRc = new RectangleF(expRc.X - Sf(74f), Sf(14f), Sf(66f), Sf(23f));
            bool iHov = !_isBusy && _hoverKey == "cfg_import";
            DrawBox(g, impRc, Sf(6f), iHov ? ColBtnHover : ColCard, iHov ? ColCyan : ColBorder);
            DrawStr(g, T("Import", "İçe Aktar", "导入"), _fSmallPill, iHov ? ColTextPrimary : ColTextSecondary, impRc, StringAlignment.Center);
            if (!_isBusy) _chromeZones.Add(new ClickZone(impRc, "cfg_import", null));

            // Quick System Restore Point (opens Features & Fix and runs it)
            RectangleF rpRc = new RectangleF(impRc.X - Sf(130f), Sf(14f), Sf(122f), Sf(23f));
            if (rpRc.X > osRc.Right + Sf(10f))
            {
                bool rHov = _hoverKey == "quick_restore";
                DrawBox(g, rpRc, Sf(6f), rHov ? ColBtnHover : ColCard, rHov ? ColCyan : ColBorder);
                DrawStr(g, T("+ Restore Point", "+ Geri Yükleme", "+ 创建还原点"), _fSmallPill, rHov ? ColTextPrimary : ColCyan, rpRc, StringAlignment.Center);
                _chromeZones.Add(new ClickZone(rpRc, "quick_restore", null));
            }
        }

        private void DrawTabStrip(Graphics g)
        {
            float pad = Sf(20f);
            float y = Sf(50f);
            float h = Sf(36f);
            float w = ClientSize.Width;

            RectangleF track = new RectangleF(pad, y, w - pad * 2f, h);
            DrawBox(g, track, Sf(9f), Color.FromArgb(16, 21, 28), ColDivider);

            string[] labels = new string[]
            {
                T("Apps", "Uygulama", "软件安装") + " (" + _content.Apps.Count + ")",
                T("Tweaks", "Ayarlar", "系统优化") + " (" + _content.Tweaks.Count + ")",
                T("Debloat", "Bloatware", "内置精简"),
                T("Updates & DNS", "Güncelle/DNS", "更新与网络"),
                T("Features & Fix", "Özellik/Onarım", "功能与修复"),
                T("Advanced", "Gelişmiş", "高级选项"),
                "MicroWin"
            };

            int n = labels.Length;
            float innerPad = Sf(3f);
            float tabW = (track.Width - innerPad * (n + 1)) / n;
            for (int i = 0; i < n; i++)
            {
                RectangleF tr = new RectangleF(track.X + innerPad + i * (tabW + innerPad), track.Y + innerPad, tabW, track.Height - innerPad * 2f);
                string key = "tab_" + i;
                bool active = (_activeTab == i);
                bool hov = (_hoverKey == key);
                bool isAdv = (i == 5);
                bool isMw = (i == 6);
                if (active)
                {
                    if (isAdv)
                        DrawBox(g, tr, Sf(7f), Color.FromArgb(48, 38, 18), Color.FromArgb(156, 108, 24));
                    else if (isMw)
                        DrawBox(g, tr, Sf(7f), Color.FromArgb(18, 40, 56), Color.FromArgb(42, 118, 162));
                    else
                        DrawBox(g, tr, Sf(7f), Color.FromArgb(24, 46, 42), Color.FromArgb(42, 148, 112));
                }
                else if (hov)
                {
                    DrawBox(g, tr, Sf(7f), Color.FromArgb(26, 33, 43), ColDivider);
                }

                Color txtCol = active
                    ? (isAdv ? ColAmber : (isMw ? ColCyan : ColSafe))
                    : (hov ? ColTextPrimary : (isAdv ? Color.FromArgb(196, 164, 96) : (isMw ? Color.FromArgb(120, 186, 222) : ColTextSecondary)));
                DrawStr(g, labels[i], _fTab, txtCol, tr, StringAlignment.Center);
                _chromeZones.Add(new ClickZone(tr, key, null));
            }
        }

        private void DrawAppsToolbar(Graphics g)
        {
            float pad = Sf(20f);
            float y = Sf(102f);
            float h = Sf(29f);
            float x = pad + Sf(246f);
            float w = ClientSize.Width;

            bool mgrOk = _content.Manager == PkgManager.Winget ? _content.WingetOk : _content.ChocoOk;
            RectangleF rDet = new RectangleF(x, y, Sf(126f), h);
            DrawChromeBtn(g, rDet, "app_detect", T("Detect Installed", "Kuruluları Bul", "检测已安装"), false, !_isBusy && mgrOk);
            x = rDet.Right + Sf(8f);

            RectangleF rUpg = new RectangleF(x, y, Sf(116f), h);
            DrawChromeBtn(g, rUpg, "app_upgrade_all", T("Upgrade All", "Tümünü Güncelle", "一键全部更新"), false, !_isBusy && mgrOk);
            x = rUpg.Right + Sf(8f);

            List<WingetAppItem> sel = GetSelectedApps();
            RectangleF rClr = new RectangleF(x, y, Sf(76f), h);
            DrawChromeBtn(g, rClr, "app_clear", T("Clear", "Temizle", "清空"), false, !_isBusy && sel.Count > 0);

            RectangleF rInst = new RectangleF(w - pad - Sf(176f), y, Sf(176f), h);
            string instTxt = sel.Count > 0
                ? string.Format(T("Install Selected ({0})", "Seçilenleri Kur ({0})", "安装所选 ({0})"), sel.Count)
                : T("Select Apps to Install", "Uygulama Seçin", "请勾选应用");
            DrawChromeBtn(g, rInst, "app_install", instTxt, sel.Count > 0, !_isBusy && mgrOk && sel.Count > 0);
        }

        private void DrawFooterBar(Graphics g)
        {
            float pad = Sf(20f);
            float w = ClientSize.Width;
            float h = ClientSize.Height;
            float barTop = h - Sf(54f);
            float dividerTop = _consoleOpen ? (h - Sf(186f)) : barTop;

            using (Pen p = new Pen(ColDivider, 1f))
                g.DrawLine(p, 0, dividerTop, w, dividerTop);

            // Right: Console toggle + optional Cancel button
            RectangleF rLog = new RectangleF(w - pad - Sf(106f), barTop + Sf(12f), Sf(106f), Sf(30f));
            DrawChromeBtn(g, rLog, "toggle_console",
                _consoleOpen ? T("Console ▾", "Konsol ▾", "日志 ▾") : T("Console ▴", "Konsol ▴", "日志 ▴"),
                false, true);

            float statusMaxX = rLog.X - Sf(12f);
            if (_isBusy)
            {
                RectangleF rStop = new RectangleF(rLog.X - Sf(82f), barTop + Sf(12f), Sf(74f), Sf(30f));
                DrawChromeBtn(g, rStop, "cancel_task", T("Stop", "Durdur", "停止"), false, true);
                statusMaxX = rStop.X - Sf(12f);

                DrawStr(g, _statusText, _fStatus, ColTextBody, new RectangleF(pad, barTop + Sf(8f), statusMaxX - pad, Sf(18f)), StringAlignment.Near);
                RectangleF track = new RectangleF(pad, barTop + Sf(32f), Math.Min(Sf(320f), statusMaxX - pad), Sf(6f));
                using (GraphicsPath tp = Rounded(track, Sf(3f)))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(30, 38, 48))) g.FillPath(tb, tp);
                float fw = Math.Max(Sf(16f), track.Width * Math.Min(1f, Math.Max(0.12f, _progressRatio)));
                using (GraphicsPath fp = Rounded(new RectangleF(track.X, track.Y, fw, track.Height), Sf(3f)))
                using (SolidBrush fb = new SolidBrush(ColSafe)) g.FillPath(fb, fp);
            }
            else
            {
                DrawStr(g, _statusText, _fStatus, _statusIsSuccess ? ColSafe : ColTextSecondary,
                    new RectangleF(pad, barTop + Sf(10f), Math.Max(Sf(100f), statusMaxX - pad), Sf(34f)), StringAlignment.Near);
            }
        }

        private void DrawChromeBtn(Graphics g, RectangleF r, string key, string text, bool primary, bool enabled)
        {
            bool hov = enabled && _hoverKey == key;
            Color bg, bd, fg;
            if (!enabled) { bg = ColCard; bd = ColDivider; fg = ColTextMuted; }
            else if (primary) { bg = hov ? ColPrimaryHover : ColPrimaryBg; bd = ColSafe; fg = Color.White; }
            else { bg = hov ? ColBtnHover : ColBtnNormal; bd = hov ? Color.FromArgb(74, 88, 108) : ColBtnBd; fg = ColTextBody; }

            DrawBox(g, r, Sf(7f), bg, bd);
            DrawStr(g, text, _fBtn, fg, r, StringAlignment.Center);
            if (enabled) _chromeZones.Add(new ClickZone(r, key, null));
        }

        private static void DrawForgeIcon(Graphics g, RectangleF r)
        {
            PointF[] hex = new PointF[]
            {
                new PointF(r.X + r.Width * 0.50f, r.Y),
                new PointF(r.Right, r.Y + r.Height * 0.25f),
                new PointF(r.Right, r.Y + r.Height * 0.75f),
                new PointF(r.X + r.Width * 0.50f, r.Bottom),
                new PointF(r.X, r.Y + r.Height * 0.75f),
                new PointF(r.X, r.Y + r.Height * 0.25f)
            };
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(40, ColCyan)))
            using (Pen stroke = new Pen(ColCyan, 1.5f)) { stroke.LineJoin = LineJoin.Round; g.FillPolygon(fill, hex); g.DrawPolygon(stroke, hex); }

            PointF[] bolt = new PointF[]
            {
                new PointF(r.X + r.Width * 0.56f, r.Y + r.Height * 0.20f),
                new PointF(r.X + r.Width * 0.26f, r.Y + r.Height * 0.54f),
                new PointF(r.X + r.Width * 0.50f, r.Y + r.Height * 0.54f),
                new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.82f),
                new PointF(r.X + r.Width * 0.74f, r.Y + r.Height * 0.46f),
                new PointF(r.X + r.Width * 0.50f, r.Y + r.Height * 0.46f)
            };
            using (SolidBrush b = new SolidBrush(ColSafe)) g.FillPolygon(b, bolt);
        }

        private static void DrawStr(Graphics g, string text, Font font, Color color, RectangleF r, StringAlignment align)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = align; sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, font, b, r, sf);
            }
        }

        private static void DrawBox(Graphics g, RectangleF r, float rad, Color fill, Color border)
        {
            using (GraphicsPath p = Rounded(r, rad))
            using (SolidBrush fb = new SolidBrush(fill))
            using (Pen bp = new Pen(border, 1f)) { g.FillPath(fb, p); g.DrawPath(bp, p); }
        }

        private static GraphicsPath Rounded(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180f, 90f); p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f); p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure(); return p;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_closeWhenIdle && !_microWinRunning)
            {
                base.OnFormClosing(e);
                return;
            }
            if (_microWinRunning && e.CloseReason == CloseReason.UserClosing)
            {
                // A mounted Windows image and loaded registry hives must be cleaned up before the process ends.
                e.Cancel = true;
                if (_closeWhenIdle) return;
                if (MessageBox.Show(this,
                    T("MicroWin is still creating the ISO.\n\nStop it and close WinForge? WinForge first removes its temporary files, which can take a few minutes.",
                      "MicroWin hâlâ ISO oluşturuyor.\n\nDurdurup WinForge kapatılsın mı? WinForge önce geçici dosyalarını siler; bu birkaç dakika sürebilir.",
                      "MicroWin 仍在生成 ISO。\n\n要停止并关闭 WinForge 吗？WinForge 会先删除临时文件，可能需要几分钟。"),
                    "WinForge", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                {
                    _closeWhenIdle = true;
                    _cancelFlag = true;
                    AppendLog("[MicroWin] Stopping before WinForge closes...");
                    _statusText = T("Stopping MicroWin and removing temporary files — WinForge closes when done.",
                        "MicroWin durduruluyor ve geçici dosyalar siliniyor — bitince WinForge kapanacak.",
                        "正在停止 MicroWin 并删除临时文件 — 完成后 WinForge 将关闭。");
                    _statusIsSuccess = false;
                    Invalidate();
                }
                return;
            }
            if (_isBusy && e.CloseReason == CloseReason.UserClosing)
            {
                if (MessageBox.Show(this,
                    T("A task is still running. Closing now stops it midway (finished steps are kept and can be reverted).\n\nClose WinForge anyway?",
                      "Bir işlem hâlâ çalışıyor. Şimdi kapatmak işlemi yarıda keser (biten adımlar korunur ve geri alınabilir).\n\nWinForge yine de kapatılsın mı?",
                      "仍有任务在运行。现在关闭会中途停止任务（已完成的步骤会保留且可还原）。\n\n仍要关闭 WinForge 吗？"),
                    "WinForge", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            _cancelFlag = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                if (_appIcon != null) _appIcon.Dispose();
                DisposeFonts();
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            LaunchConfig cfg = LaunchConfig.Parse(args);
            if (!string.IsNullOrEmpty(cfg.LogFile)) Log.SetFile(cfg.LogFile);
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Log.Error("unhandled", e.ExceptionObject as Exception);
            };
            if (cfg.IsHeadless) return Cli.Run(cfg);

            Log.PruneOldLogs(14);
            Log.Write("WinForge " + AppInfo.Version + " started (admin=" + WinNative.IsAdministrator() + ", " + WinNative.GetWindowsVersionBadge() + ")");
            WinNative.EnableDpiAwareness();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                Log.Error("UI thread", e.Exception);
                try
                {
                    MessageBox.Show("An unexpected error occurred. WinForge keeps running; details were written to:\n" + Log.CurrentFile + "\n\n" + e.Exception.Message,
                        "WinForge", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(cfg));
            return 0;
        }
    }

    /// <summary>Unattended mode: WinForge.exe --preset desktop | --apply-profile file.json | --revert-all.</summary>
    internal static class Cli
    {
        public const int ExitOk = 0, ExitFailed = 1, ExitBadArgs = 2, ExitNeedsAdmin = 3, ExitRebootRequired = 3010;

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int nStdHandle);
        [DllImport("kernel32.dll")]
        private static extern int GetFileType(IntPtr hFile);

        /// <summary>True when stdout is a file or pipe (e.g. "WinForge.exe --help > out.txt" or a script capturing output).
        /// Console.IsOutputRedirected cannot be used: it also reports true for a GUI process that has no standard handles at all.</summary>
        private static bool StdoutIsFileOrPipe()
        {
            try
            {
                IntPtr h = GetStdHandle(-11);
                if (h == IntPtr.Zero || h == new IntPtr(-1)) return false;
                int t = GetFileType(h) & 0x7FFF;
                return t == 1 || t == 3;
            }
            catch { return false; }
        }

        private static TextWriter _out;
        private static bool _noConsole;
        private static readonly System.Text.StringBuilder _buffer = new System.Text.StringBuilder();

        private static void Print(string line)
        {
            Log.Write("[CLI] " + line);
            _buffer.AppendLine(line);
            try { if (_out != null) _out.WriteLine(line); } catch { }
        }

        public static int Run(LaunchConfig cfg)
        {
            bool redirected = StdoutIsFileOrPipe();
            bool attached = false;
            if (!redirected) { try { attached = AttachConsole(-1); } catch { } }
            _noConsole = !attached && !redirected;
            if (!_noConsole)
            {
                try
                {
                    System.Text.Encoding enc = redirected ? (System.Text.Encoding)new System.Text.UTF8Encoding(false) : Console.OutputEncoding;
                    StreamWriter w = new StreamWriter(Console.OpenStandardOutput(), enc);
                    w.AutoFlush = true;
                    _out = w;
                }
                catch { }
            }

            int rc;
            try { rc = RunCore(cfg); }
            catch (Exception ex) { Log.Error("CLI", ex); Print("ERROR: " + ex.Message); rc = ExitFailed; }
            Print("Exit code: " + rc + "   (log: " + Log.CurrentFile + ")");
            if (_noConsole && (cfg.ShowHelp || rc == ExitBadArgs))
            {
                try { MessageBox.Show(_buffer.ToString(), "WinForge " + AppInfo.Version, MessageBoxButtons.OK, rc == ExitOk ? MessageBoxIcon.Information : MessageBoxIcon.Warning); } catch { }
            }
            return rc;
        }

        private static void PrintHelp()
        {
            Print("Usage: WinForge.exe [options]");
            Print("  (no options)               start the graphical interface");
            Print("  --tab <0-5>                open the window on a tab");
            Print("  --lang <en|tr|zh>          interface language");
            Print("  --preset <desktop|laptop>  apply a tweak preset without opening a window");
            Print("  --apply-profile <file>     apply a profile exported from WinForge (tweaks + apps)");
            Print("  --revert-all               return every tweak to the Windows default");
            Print("  --no-restore-point         skip the automatic System Restore Point");
            Print("  --log <file>               write the log to this file");
            Print("  --help                     show this help");
            Print("Exit codes: 0 OK, 1 some steps failed, 2 bad arguments, 3 administrator rights needed, 3010 restart required.");
            Print("Wait for completion with:  start /wait WinForge.exe ...  (cmd)  or  Start-Process -Wait -PassThru  (PowerShell).");
        }

        private static int RunCore(LaunchConfig cfg)
        {
            Print("");
            Print("WinForge " + AppInfo.Version + " - command-line mode");
            if (cfg.Error != null) { Print("ERROR: " + cfg.Error); PrintHelp(); return ExitBadArgs; }
            if (cfg.ShowHelp) { PrintHelp(); return ExitOk; }
            int modes = (string.IsNullOrEmpty(cfg.ApplyProfile) ? 0 : 1) + (string.IsNullOrEmpty(cfg.Preset) ? 0 : 1) + (cfg.RevertAll ? 1 : 0);
            if (modes != 1) { Print("ERROR: use exactly one of --apply-profile, --preset, --revert-all."); return ExitBadArgs; }

            bool admin = WinNative.IsAdministrator();
            List<TweakDefinition> tweaks = TweaksEngine.BuildCatalog();
            List<WingetAppItem> apps = WingetEngine.BuildVerifiedCatalog();
            TweaksEngine.RefreshLiveStates(tweaks);

            if (cfg.RevertAll)
            {
                foreach (TweakDefinition t in tweaks) t.DesiredState = t.DefaultWindowsState;
                Print("Mode: revert every tweak to the Windows default.");
            }
            else if (!string.IsNullOrEmpty(cfg.Preset))
            {
                bool desktop = cfg.Preset == "desktop";
                foreach (TweakDefinition t in tweaks)
                    if (desktop ? t.InRecommendedPreset : t.InLaptopPreset) t.DesiredState = true;
                Print("Mode: " + (desktop ? "desktop" : "laptop") + " preset.");
            }
            else
            {
                if (!File.Exists(cfg.ApplyProfile)) { Print("ERROR: profile file not found: " + cfg.ApplyProfile); return ExitBadArgs; }
                int aCnt, tCnt;
                try
                {
                    if (!WinForgeConfigIo.ImportProfileFromFile(cfg.ApplyProfile, apps, tweaks, true, out aCnt, out tCnt))
                    {
                        Print("ERROR: the profile contains no WinForge apps or tweaks.");
                        return ExitBadArgs;
                    }
                }
                catch (Exception ex) { Print("ERROR: cannot read the profile: " + ex.Message); return ExitBadArgs; }
                Print("Mode: profile " + Path.GetFileName(cfg.ApplyProfile) + " (" + aCnt + " apps, " + tCnt + " tweaks).");
            }

            List<TweakDefinition> pending = new List<TweakDefinition>();
            int adminNeeded = 0;
            foreach (TweakDefinition t in tweaks)
            {
                if (t.DesiredState == t.IsCurrentlyApplied) continue;
                if (!t.IsAvailable)
                {
                    Print("[SKIP - not available on this PC] " + t.NameEn + " (" + t.NaEn + ")");
                    t.DesiredState = t.IsCurrentlyApplied;
                    continue;
                }
                pending.Add(t);
                if (t.RequiresAdmin) adminNeeded++;
            }
            List<WingetAppItem> selApps = new List<WingetAppItem>();
            foreach (WingetAppItem a in apps) if (a.Selected) selApps.Add(a);

            if (adminNeeded > 0 && !admin)
            {
                Print("ERROR: " + adminNeeded + " of the requested tweak changes need administrator rights. Run WinForge from an elevated prompt.");
                return ExitNeedsAdmin;
            }
            Print(pending.Count + " tweak change(s), " + selApps.Count + " app(s) to install.");
            if (pending.Count == 0 && selApps.Count == 0) { Print("Nothing to do: everything is already in the requested state."); return ExitOk; }

            if (adminNeeded > 0 && !cfg.NoRestorePoint)
                UpdatesAndRepairEngine.CreateRestorePoint("WinForge CLI - before tweaks", Print, null);

            TweakApplyResult res = TweaksEngine.ApplyPendingChanges(tweaks, admin, Print);
            int failed = res.FailedCount;
            Print(string.Format("Tweaks: {0} applied, {1} reverted, {2} failed.", res.AppliedCount, res.RevertedCount, res.FailedCount));

            if (selApps.Count > 0)
            {
                string ver;
                PkgManager mgr;
                bool haveMgr = true;
                if (WingetEngine.IsWingetAvailable(out ver)) mgr = PkgManager.Winget;
                else if (admin && WingetEngine.IsChocoAvailableQuick()) mgr = PkgManager.Chocolatey;
                else { mgr = PkgManager.Winget; haveMgr = false; }
                if (!haveMgr)
                {
                    Print("ERROR: neither WinGet nor Chocolatey is available; " + selApps.Count + " app(s) skipped.");
                    failed += selApps.Count;
                }
                else
                {
                    int okCnt, failCnt;
                    WingetEngine.RunBatch(mgr, "install", selApps, Print, null, null, out okCnt, out failCnt);
                    Print(string.Format("Apps ({0}): {1} installed, {2} failed.", mgr == PkgManager.Winget ? "WinGet" : "Chocolatey", okCnt, failCnt));
                    failed += failCnt;
                }
            }

            if (failed > 0) return ExitFailed;
            if (res.RebootRequired) { Print("Restart Windows to finish."); return ExitRebootRequired; }
            if (res.RecommendExplorerRestart) WinNative.RestartExplorerSafely(Print);
            return ExitOk;
        }
    }

}
