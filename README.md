<p align="center">
  <img src="assets/banner.png" alt="WinForge v3 — Native, exactly reversible Windows setup, debloat, tweaks, updates, DNS, features & repair utility" width="100%" />
</p>

<h1 align="center">WinForge</h1>

<p align="center">
  <strong>A tiny (~480 KB), zero-dependency native Windows 10/11 utility with Chris Titus WinUtil parity and beyond: 122 apps through WinGet or Chocolatey, 67 tweaks that revert to the exact previous value, a 62-app debloater with OneDrive removal, 3 Windows Update modes, a DNS switcher with 8 providers, Fastest and encrypted DNS (DoH), 10 Windows features, 13 repairs, an opt-in Advanced tab and a scriptable command line.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/Size-~480%20KB%20Single%20EXE-34D399?style=for-the-badge" alt="~480 KB single EXE" />
  <img src="https://img.shields.io/badge/UI%20Languages-EN%20%7C%20TR%20%7C%20%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-38BDF8?style=for-the-badge" alt="English, Turkish and Simplified Chinese" />
  <img src="https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge" alt="MIT License" />
  <a href="https://linux.do"><img src="https://img.shields.io/badge/Community-LINUX%20DO-1C1C1E?style=for-the-badge&logo=linux&logoColor=38BDF8" alt="LINUX DO Community" /></a>
</p>

<p align="center">
  <b>English</b> &nbsp;·&nbsp; <a href="README.zh-CN.md"><b>简体中文</b></a> &nbsp;·&nbsp; <a href="#türkçe"><b>Türkçe</b></a> &nbsp;·&nbsp; <a href="https://github.com/rodvay/WinForge/releases/latest"><b>Download Latest Release (v3.0.0)</b></a>
</p>

---

## Why WinForge?

- **Native single `.exe` (~480 KB):** starts instantly, no PowerShell execution-policy prompts, no online script, no runtime to install (uses the .NET Framework 4.x that ships with Windows).
- **Exact 1:1 revert:** before changing anything, WinForge records the exact previous state — registry value *and type* (or "did not exist", including missing keys), service start type including *Automatic (Delayed Start)*, scheduled-task state, live system parameters (animations, mouse, Sticky Keys), the active power plan and file permissions — under `Software\WinForge\Originals`, and puts exactly that back when you revert. On Windows 11 24H2 and later, privacy values that Windows mirrors from its own settings store (diagnostic data, advertising ID, tailored experiences, inking & typing) are recorded and restored together with that store, so Windows cannot write the tweaked value back after a revert. Multi-step tweaks are transactional: if one step fails, the steps already done are rolled back.
- **Safe by default:** a System Restore point is created once per session before the first administrator change; *Caution* tweaks are never part of a preset and ask for confirmation; OneDrive removal is blocked while Desktop/Documents are backed up into OneDrive; Defender Tamper Protection is respected, never bypassed; every action is logged to `%APPDATA%\WinForge\logs` (kept 14 days).
- **Three languages, auto-detected:** Turkish on Turkish Windows, Simplified Chinese on Chinese Windows, English elsewhere — switch live with **`TR | EN | 中文`**. Sharp on every display scale (per-monitor DPI).

---

## Screenshots

<table>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshot-apps-en.png" alt="Apps tab" width="100%" /><br />
      <sub><b>Apps (122)</b> — WinGet or Chocolatey, install / uninstall / upgrade selected, Upgrade All, live search</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshot-tweaks-en.png" alt="Tweaks tab" width="100%" /><br />
      <sub><b>Tweaks (67)</b> — 5 categories, Desktop / Laptop presets, Revert All Defaults, live state of every tweak</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshot-debloat-en.png" alt="Debloat tab" width="100%" /><br />
      <sub><b>Debloat</b> — 62 preinstalled apps scanned live, OneDrive remove / reinstall with backup safety check</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshot-updates-en.png" alt="Updates and DNS tab" width="100%" /><br />
      <sub><b>Updates & DNS</b> — Default / Recommended / Disabled update modes, driver & restart guards, DNS with DoH & Fastest</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshot-repair-en.png" alt="Features and Fix tab" width="100%" /><br />
      <sub><b>Features & Fix</b> — 13 repairs incl. AutoLogon, 10 Windows features with live state, 25 classic panels</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshot-advanced-en.png" alt="Advanced tab" width="100%" /><br />
      <sub><b>Advanced (optional)</b> — Defender policy, Edge & Store remove / reinstall, BitLocker, registry cleanup</sub>
    </td>
  </tr>
</table>

<table>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshot-debloat-zh.png" alt="Simplified Chinese UI" width="100%" /><br />
      <sub><b>简体中文界面</b> — Microsoft YaHei UI across all 6 tabs</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshot-tweaks-tr.png" alt="Turkish UI" width="100%" /><br />
      <sub><b>Türkçe arayüz</b> — Masaüstü / Dizüstü profilleri ve otomatik dil algılama</sub>
    </td>
  </tr>
</table>

---

## The 6 modules

### 1. Apps — 122 packages, WinGet or Chocolatey
- 7 groups: Browsers (11), Developer Tools (25), System Utilities (29), Media & Creative (18), Productivity (12), Chat, Security & VPN (14), Gaming & Runtimes (13). Every WinGet id is verified; 119 apps also have a verified Chocolatey package.
- **WinGet | Chocolatey** switch, **Install / Uninstall / Upgrade** the selection, **Upgrade All**, **Detect Installed**, live search, real-time console with **Stop**.
- WinGet missing? One click installs the official App Installer bundle. Chocolatey is installed with its official script (Features & Fix tab or the Apps banner).

### 2. Tweaks — 67 live-inspected, exactly reversible
Each card shows the current state read from Windows, what it changes (registry path, service, task or command) and tags such as **ADMIN**, **REBOOT** or **CAUTION**. **Desktop Preset** (24 tweaks) and **Laptop Preset** (the same 23 without turning off hibernation) only use safe tweaks; power plans stay your choice.
- **Essential (13):** telemetry & feedback (policies, DiagTrack, 8 telemetry tasks), Activity History, consumer features (auto-installed apps), location tracking, Delivery Optimization P2P, WPBT, device companion apps, idle services to Manual (15 services, only Automatic ones, exact start types saved), hibernation (desktop), End Task on taskbar, Explorer folder discovery, Widgets & News, Store results in Start search.
- **Privacy, AI & browser policies (9):** Advertising ID, tailored experiences, Copilot / Recall / Windows AI, Copilot taskbar button, Cortana, Bing web search in Start, notification & calendar flyout, Microsoft Edge debloat policies, Brave debloat policies.
- **UI & File Explorer (22):** dark theme, file extensions, hidden files, classic context menu, open to This PC, hide Home & Gallery, left taskbar, hide search box, hide Task View, clock seconds, battery percentage, Start recommendations & lock-screen ads, Settings Home page, Sticky Keys shortcut, NumLock at startup, always-visible scrollbars, window snapping, keep classic Outlook, sign-in blur, lock screen, verbose sign-in status, detailed BSoD.
- **Performance & power (9):** visual effects for performance (keeps ClearType), Game Mode, mouse acceleration, hardware-accelerated GPU scheduling, High Performance plan, Ultimate Performance plan (removed again on revert), long paths, background Store apps, Storage Sense.
- **Advanced — caution, never in a preset (14):** prefer IPv4, Teredo, IPv6, Windows Search indexing, Reserved Storage, MPO, UTC hardware clock (dual-boot), svchost splitting, S3 sleep instead of Modern Standby, no network in Modern Standby, RDP unsigned-file warnings, Razer and Logitech auto-installers, Adobe telemetry / licensing hosts (community list, only `adobe` host names, own marked block in the hosts file).
- **Profiles:** **Export / Import** JSON profiles (apps + tweaks); profiles from v2 are understood.

### 3. Debloat — 62 preinstalled apps + OneDrive
- Live scan of preinstalled Microsoft and OEM promo apps (Clipchamp, Bing News/Weather, new Outlook, Teams personal, Solitaire, Candy Crush, Spotify / TikTok / Disney+ promos, 3D apps, Copilot app, Dev Home, …). Removal covers all users and the provisioned package, so new users do not get them back.
- **Select Safe Bloat** picks 50 promo / legacy apps. Xbox, Widgets, Phone Link, Media Player, Sound Recorder, Clock, Sticky Notes and Quick Assist are listed but never pre-selected. Store, WinGet, Calculator, Photos, Terminal and Windows Security are never listed.
- **OneDrive:** official uninstall plus sidebar and startup cleanup — refused while Known Folder Backup still keeps your Desktop/Documents in OneDrive. One-click reinstall.

### 4. Updates & DNS
- **Windows Default** (removes every update policy, turns the update services back on), **Recommended** (feature updates +365 days, quality updates +4 days, no driver updates, no forced restart) and **Disable Updates** (services, scheduled tasks and policies; with a clear warning). Your own combination is shown as *Custom*.
- Separate **Exclude driver updates** and **Prevent forced restart** switches.
- **1-click DNS:** detects the active adapter (also inside virtual machines) and its DNS. Automatic (DHCP) plus 8 providers with IPv4 + IPv6: Cloudflare, Cloudflare Malware, Cloudflare Family, Google, Quad9, AdGuard, AdGuard Family, OpenDNS. **Fastest** measures Cloudflare and Google and applies the quicker one. The DNS cache is flushed afterwards.
- **Encrypted DNS (DNS over HTTPS):** on Windows 11 each provider's DoH template is registered and the adapter is set to *On (automatic template)*, the same way as WinUtil and the Settings app. A switch turns it off for networks that block DoH. Before changing anything, WinForge records Windows' DoH list and adapter entries exactly. *Automatic (DHCP)* or switching DoH off puts back exactly what was there, so Windows' built-in DoH list is never lost.

### 5. Features & Fix
- **13 repairs:**
  - create restore point
  - full corruption scan (CHKDSK scan → SFC → DISM → SFC)
  - SFC, DISM RestoreHealth
  - network stack reset, Windows Update components reset
  - temp files, silent Disk Cleanup of system caches and logs (never Downloads, Recycle Bin, file versions or Windows.old; closed and reported if it stops responding) + component store cleanup
  - NTP time sync
  - install / repair WinGet, install Chocolatey
  - **AutoLogon**: downloads Microsoft's Sysinternals Autologon and runs it only after its Microsoft signature checks out
  - restart Explorer
- **10 Windows features with live state:** .NET Framework 3.5 & 4.8 advanced services, Hyper-V, WSL, Windows Sandbox, legacy media (WMP, DirectPlay), NFS client, OpenSSH Server, daily registry backup, legacy F8 boot menu, Recall removal.
- **25 classic panels:** Control Panel, Programs & Features, Optional Features, Network Connections, Sound, Power Options, System Properties, Region, Date & Time, Mouse, Printers, User Accounts, Security & Maintenance, Firewall, Device Manager, Disk Management, Services, Computer Management, Event Viewer, Task Scheduler, Resource Monitor, Registry Editor, Startup Apps, Windows Update, System Restore.

### 6. Advanced (optional expert tools — always confirmed, always reversible)
- **Windows Defender real-time policy:** detects Tamper Protection and refuses instead of bypassing it; **Restore Defender** removes exactly what was set.
- **Microsoft Edge:** official removal, one-click WinGet reinstall — the **Edge WebView2 Runtime** is never touched.
- **Microsoft Store:** official Appx removal and `wsreset -i` reinstall — WinGet stays intact.
- **BitLocker:** turns off drive encryption (`manage-bde -off`, decrypts in the background) and blocks automatic Device Encryption; **Allow BitLocker** restores the original policy.
- **Safe registry cleanup (HKCU):** read-only scan of dead program references (`MuiCache`, `AppCompatFlags`, `AppSwitched`) and `RunMRU` / `TypedPaths`; a restorable UTF-16 `.reg` backup is written before a single value is removed.

---

## Command line

WinForge can apply a preset or profile without opening a window — handy after a fresh install or for scripting. Run it from an **elevated** prompt.

```bat
WinForge.exe --preset desktop                 :: Desktop preset (or: laptop)
WinForge.exe --apply-profile C:\setup\me.json :: tweaks + apps from an exported profile
WinForge.exe --revert-all                     :: every tweak back to the Windows default
WinForge.exe --preset laptop --no-restore-point --log C:\setup\winforge.log
WinForge.exe --tab 3 --lang tr                :: open the window on a tab and language
```

Exit codes: `0` OK · `1` some steps failed · `2` bad arguments · `3` administrator rights needed · `3010` restart required. WinForge is a windowed program, so wait for it with `start /wait WinForge.exe ...` (cmd) or `Start-Process -Wait -PassThru` (PowerShell).

---

## Download & build from source

1. Download **`WinForge.exe`** from **[Releases](https://github.com/rodvay/WinForge/releases/latest)** and run it (Windows asks for administrator rights only when you press **Admin ↗**).
2. Or build it yourself on any Windows 10/11 PC — it uses the C# compiler that ships with the .NET Framework, no SDK needed:

```bat
git clone https://github.com/rodvay/WinForge.git
cd WinForge
build.bat
```

### Tests

```powershell
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1              # unit + UI checks, safe on any PC
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1 -Mode sandbox # full end-to-end run in Windows Sandbox
```

- **Unit + UI (16,000+ checks):** catalog integrity in all 3 languages, no two tweaks owning the same setting, the exact-revert engine (every value type, missing keys, transactional rollback, all 108 apply/revert orders of the shared IPv6 bitmask), profile import/export, command-line parsing, and every tab rendered in 3 languages × 4 display scales with hit-target overlap checks. Changes only a throwaway `HKCU\Software\WinForgeTest` key, which it deletes.
- **Windows Sandbox (end-to-end):** applies, verifies and reverts every tweak with an exact before/after comparison of each registry value, service, task and setting, and exercises update modes, Defender, BitLocker, DNS with DoH and Fastest (DoH list and adapter keys compared exactly), debloat, OneDrive, WinGet and Chocolatey install / detect / uninstall, Edge, features, repairs, AutoLogon (download, signature, launch), the command line and the live window. It refuses to run outside Windows Sandbox.

### Good to know
- **Disable Updates:** WinForge also tries to switch off the Update Medic and Update Health services, but Windows protects them on most builds, so the update service can come back after a while. Apply *Disable Updates* again if that happens, or prefer *Recommended*.
- Cards marked **NOT AVAILABLE** cannot work on this PC (for example Store search results when Microsoft Store is not installed, or optional features on a Windows image without a feature store). WinForge never changes them.
- Tweaks tagged **REBOOT** take effect after a restart; Explorer-related tweaks offer an Explorer restart.
- A restore point needs System Protection on drive C: — WinForge switches it on when needed.
- **MicroWin** (WinUtil's custom Windows ISO builder) is not part of v3.0.0; it is planned for a later release.

---

<a id="türkçe"></a>

## Türkçe Özet

**WinForge v3**, Chris Titus Tech WinUtil'in işlevlerini tek dosyalık (`~480 KB`), bağımlılıksız yerli bir `.exe` içinde toplar. Her değişiklikten önce **önceki değerin birebir kopyasını** (kayıt defteri değeri ve türü, servis başlangıç türü — gecikmeli otomatik dahil —, zamanlanmış görev durumu, güç planı, dosya izinleri) saklar ve geri alırken tam olarak onu geri yükler. Windows 11 24H2+ sürümlerinde Windows'un kendi ayar deposundan yansıttığı gizlilik değerleri (tanılama verisi, reklam kimliği, özel deneyimler, yazma verileri) bu depoyla birlikte kaydedilip geri yüklenir; böylece Windows geri alınan değeri tekrar yazamaz.

1. **Uygulamalar (122):** WinGet **veya Chocolatey** ile seçileni kur / kaldır / güncelle, tümünü güncelle, kurulu tarama, anlık arama; WinGet ya da Chocolatey yoksa tek tıkla kurulum.
2. **Ayarlar (67):** 5 kategori (Temel, Gizlilik & AI, Arayüz, Performans, Gelişmiş — dikkat), Masaüstü (24) ve Dizüstü (23) profilleri, **Varsayılana Dön**, JSON profil içe / dışa aktarma.
3. **Bloatware (62):** tüm kullanıcılar ve hazır paket (provisioned) dahil kaldırma; Xbox, Widget, Telefon Bağlantısı gibi uygulamalar asla otomatik seçilmez. **OneDrive** kaldırma — Masaüstü/Belgeler OneDrive'a yedekleniyorsa engellenir — ve tek tıkla geri kurma.
4. **Güncelleme & DNS:** Windows Varsayılanı / Önerilen (+365 / +4 gün, sürücü yok, zorla yeniden başlatma yok) / Güncellemeleri Kapat, ayrı sürücü ve yeniden başlatma anahtarları. IPv4 + IPv6 destekli 8 DNS sağlayıcısı, en hızlıyı ölçüp seçen **En Hızlı** seçeneği ve Windows 11'de **şifreli DNS (DoH)** var. DHCP'ye dönüldüğünde önceki DoH ayarları birebir geri yüklenir.
5. **Özellikler & Onarım:** 13 onarım (tam bozulma taraması, SFC, DISM, ağ ve Windows Update sıfırlama, sessiz Disk Temizleme, NTP, WinGet onarımı, Chocolatey kurulumu, Microsoft imzası doğrulanan **AutoLogon**…), canlı durumlu 10 Windows özelliği, 25 klasik panel.
6. **Gelişmiş (isteğe bağlı):** Defender politikası (Kurcalama Koruması'na saygı duyar), Edge ve Store kaldır / geri kur, **BitLocker'ı kapatma** ve otomatik cihaz şifrelemesini engelleme, `.reg` yedekli güvenli kayıt defteri temizliği.

- Oturumdaki ilk yönetici değişikliğinden önce otomatik **Sistem Geri Yükleme Noktası**; her işlem `%APPDATA%\WinForge\logs` altına kaydedilir.
- **Komut satırı:** `WinForge.exe --preset desktop`, `--apply-profile profil.json`, `--revert-all`, `--no-restore-point`, `--log dosya` (yönetici komut isteminden; çıkış kodları yukarıda).
- **Otomatik 3 dil (`TR | EN | 中文`):** Türkçe Windows'ta Türkçe, Çince Windows'ta Basitleştirilmiş Çince, diğerlerinde İngilizce açılır.
- **MEVCUT DEĞİL** etiketli kartlar bu bilgisayarda çalışamaz (örneğin Microsoft Store yüklü değilken Store arama sonuçları); WinForge bunları hiç değiştirmez.
- **MicroWin** (WinUtil'in özel Windows ISO oluşturucusu) v3.0.0'da yok; sonraki bir sürüm için planlanıyor.

> 简体中文完整文档请查看 **[README.zh-CN.md](README.zh-CN.md)**。

---

## Community & Links

- Friendly community link & discussion: **[LINUX DO](https://linux.do)** — thank you to the LINUX DO open-source community for the feedback and support!

## License

Licensed under the **MIT License** — see [LICENSE](LICENSE) for details.
