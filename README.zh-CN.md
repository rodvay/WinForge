<p align="center">
  <img src="assets/banner-zh.png" alt="WinForge v3.1 — 安全透明、1:1 精确可还原的 Windows 装机优化、维护与精简 ISO 制作工具箱" width="100%" />
</p>

<h1 align="center">WinForge v3.1 — Windows 装机优化与维护工具箱</h1>

<p align="center">
  <strong>仅约 585 KB、单文件免安装的原生 Windows 10/11 工具箱（完整对标并超越 Chris Titus WinUtil）：122 款软件 WinGet / Chocolatey 双通道装机、67 项可 1:1 精确还原的系统优化、62 项预装精简与 OneDrive 管理、3 种更新模式、含 8 家服务商与「最快」测速及加密 DNS (DoH) 的一键 DNS、10 项 Windows 功能、13 项官方修复、可选「高级选项」、可脚本化的命令行，以及可制作精简、可启动 Windows 11 ISO 的 <b>MicroWin</b>。</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/系统支持-Windows%2010%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/体积-约%20585%20KB%20单文件%20EXE-34D399?style=for-the-badge" alt="约 585 KB 单文件 EXE" />
  <img src="https://img.shields.io/badge/界面语言-简体中文%20%7C%20EN%20%7C%20TR-38BDF8?style=for-the-badge" alt="简体中文 英语 土耳其语" />
  <img src="https://img.shields.io/badge/开源协议-MIT-F59E0B?style=for-the-badge" alt="MIT 开源协议" />
  <a href="https://linux.do"><img src="https://img.shields.io/badge/开源社区-LINUX%20DO-1C1C1E?style=for-the-badge&logo=linux&logoColor=38BDF8" alt="LINUX DO 社区" /></a>
</p>

<p align="center">
  <a href="README.md"><b>English</b></a> &nbsp;·&nbsp; <b>简体中文</b> &nbsp;·&nbsp; <a href="README.md#türkçe"><b>Türkçe</b></a> &nbsp;·&nbsp; <a href="https://github.com/rodvay/WinForge/releases/latest"><b>下载最新版本 (v3.1.0)</b></a>
</p>

---

## 核心优势

- **原生单文件 EXE（约 585 KB）**：零 PowerShell 执行策略报错、零在线脚本、无需安装任何运行库（使用系统自带的 .NET Framework 4.x），双击即用。
- **1:1 精确还原**：每次修改前都会记录精确的原始状态 —— 注册表值**及其类型**（或「原本不存在」，包括缺失的注册表项）、服务启动类型（含「自动（延迟启动）」）、计划任务状态、实时系统参数（动画、鼠标、粘滞键）、当前电源方案与文件权限，统一保存在 `Software\WinForge\Originals`，还原时原样写回。在 Windows 11 24H2 及更高版本中，Windows 会从自身设置存储同步部分隐私值（诊断数据、广告 ID、量身定制的体验、墨迹书写与键入），WinForge 会连同该存储一起记录和还原，确保还原后 Windows 不会把优化值写回。多步骤优化具备事务性：任一步失败，已完成的步骤会自动回滚。
- **默认安全**：每次会话首次执行管理员级修改前自动创建系统还原点；「谨慎」类优化永不进入预设且需二次确认；若桌面/文档仍由 OneDrive 备份，则拒绝卸载 OneDrive；尊重 Defender 篡改保护，绝不绕过；所有操作记录到 `%APPDATA%\WinForge\logs`（保留 14 天）。
- **三语自动适配**：中文 Windows 自动以简体中文启动，土耳其语系统以土耳其语启动，其余默认英文，右上角 **`TR | EN | 中文`** 随时切换；支持各显示器独立 DPI 缩放，任何缩放比例下都清晰锐利。

---

## 界面预览

<table>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshot-tweaks-zh.png" alt="简体中文系统优化界面" width="100%" /><br />
      <sub><b>系统优化 (67 项)</b> — 5 大分类、台式/笔记本推荐、全部恢复默认、实时状态</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshot-debloat-zh.png" alt="简体中文内置精简界面" width="100%" /><br />
      <sub><b>内置精简</b> — 62 项预装实时扫描 + OneDrive 卸载/重装（含备份安全检查）</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshot-updates-en.png" alt="更新策略与一键 DNS" width="100%" /><br />
      <sub><b>更新与网络</b> — 默认 / 推荐 / 禁用三种更新模式 + 支持 DoH 与测速的一键 DNS</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshot-advanced-zh.png" alt="高级选项界面" width="100%" /><br />
      <sub><b>高级选项（可选）</b> — Defender / Edge / 商店 / BitLocker / 注册表清理</sub>
    </td>
  </tr>
  <tr>
    <td align="center" colspan="2">
      <img src="assets/screenshot-microwin-zh.png" alt="MicroWin 精简 ISO 制作" width="50%" /><br />
      <sub><b>MicroWin（3.1 新增）</b> — 选择官方 Windows 11 ISO 与版本，生成精简、可启动的新 ISO；本机系统不做任何更改</sub>
    </td>
  </tr>
</table>

---

## 七大功能模块

### 1. 软件安装（122 款 · WinGet 或 Chocolatey）
- 7 大分类：浏览器 (11)、开发工具 (25)、系统工具 (29)、影音创作 (18)、办公效率 (12)、通讯/安全/VPN (14)、游戏与运行库 (13)。全部 WinGet ID 均经实测校验，其中 119 款同时提供已校验的 Chocolatey 包。
- **WinGet | Chocolatey** 一键切换，对所选软件 **安装 / 卸载 / 更新**，**全部升级**、**检测已安装**、实时搜索，带流式日志与 **中断**。
- 缺少 WinGet？一键安装微软官方「应用安装程序」；Chocolatey 通过其官方脚本安装（功能与修复页或软件页提示条）。

### 2. 系统优化（67 项实时检测 · 1:1 精确还原）
每张卡片都显示从系统实时读取的当前状态、具体修改内容（注册表路径、服务、任务或命令）以及 **需管理员**、**需重启**、**谨慎** 等标签。**台式机推荐**（24 项）与 **笔记本推荐**（同样的 23 项，但不关闭休眠）只包含安全项；电源方案由你自行选择。
- **基础优化（13）**：遥测与反馈（策略、DiagTrack、8 个遥测任务）、活动历史、消费者体验（自动安装推广应用）、定位、传递优化 P2P、WPBT、设备配套应用、闲置服务改为手动（15 个服务，仅限「自动」的服务，精确保存原启动类型）、关闭休眠（台式机）、任务栏「结束任务」、资源管理器文件夹类型自动识别、小组件与资讯、开始菜单商店搜索结果。
- **隐私、AI 与浏览器策略（9）**：广告 ID、个性化体验、Copilot / Recall / Windows AI、任务栏 Copilot 按钮、Cortana、开始菜单 Bing 网页搜索、通知与日历弹出、Microsoft Edge 精简策略、Brave 精简策略。
- **界面与资源管理器（22）**：深色模式、文件扩展名、隐藏文件、经典右键菜单、默认打开「此电脑」、隐藏「主页」与「图库」、任务栏左对齐、隐藏搜索框、隐藏任务视图、时钟秒数、电池百分比、开始推荐与锁屏广告、设置「主页」、粘滞键快捷键、开机 NumLock、始终显示滚动条、窗口贴靠、保留经典 Outlook、登录界面模糊、锁屏、详细登录状态、详细蓝屏信息。
- **性能与电源（9）**：最佳性能视觉效果（保留 ClearType）、游戏模式、鼠标加速、硬件加速 GPU 计划、高性能电源方案、卓越性能电源方案（还原时自动删除）、长路径、UWP 后台应用、存储感知。
- **高级 · 谨慎，永不进入预设（14）**：优先 IPv4、Teredo、IPv6、Windows 搜索索引、保留的存储、MPO、UTC 硬件时钟（双系统）、svchost 拆分、S3 睡眠替代现代待机、现代待机断网、RDP 未签名文件警告、Razer 与罗技自动安装程序、Adobe 遥测/授权域名（社区列表，仅 `adobe` 域名，写入带标记的独立 hosts 区块）。
- **配置迁移**：JSON 配置 **导出 / 导入**（软件 + 优化），兼容 v2 配置文件。

### 3. 内置精简（62 项预装 + OneDrive）
- 实时扫描系统预装及 OEM 推广应用（Clipchamp、MSN 资讯/天气、新版 Outlook、个人版 Teams、纸牌合集、Candy Crush、Spotify / TikTok / Disney+ 推广、3D 应用、Copilot 应用、Dev Home 等），卸载覆盖所有用户及预配包，新用户也不会再出现。
- **选择安全精简** 只勾选 50 项推广/旧版应用；Xbox、小组件、手机连接、媒体播放器、录音机、时钟、便笺与快速助手会列出但永不默认勾选；微软商店、WinGet、计算器、照片、终端与 Windows 安全中心从不列出。
- **OneDrive**：官方卸载 + 侧边栏与开机启动清理 —— 若「已知文件夹备份」仍在把桌面/文档同步到 OneDrive，则拒绝卸载；可一键重装。

### 4. 更新与网络
- **Windows 默认**（移除全部更新策略并重新开启更新服务）、**推荐**（功能更新延迟 365 天、质量更新延迟 4 天、不更新驱动、不强制重启）与 **禁用更新**（服务、计划任务与策略，附明确警告），自定义组合会显示为「自定义」。
- 独立开关：**禁止驱动更新**、**禁止登录期间强制重启**。
- **一键 DNS**：自动识别当前活动网卡（虚拟机中同样可用）及其 DNS。提供自动 (DHCP) 与 8 家 IPv4 + IPv6 服务商：Cloudflare、Cloudflare 安全、Cloudflare 家庭、Google、Quad9、AdGuard、AdGuard 家庭、OpenDNS；「最快」会测速 Cloudflare 与 Google 并选用更快者。切换后自动刷新 DNS 缓存。
- **加密 DNS（DNS over HTTPS）**：在 Windows 11 上为所选服务商注册 DoH 模板，并将网卡设为「开启（自动模板）」，与 WinUtil 及系统设置的做法一致；可用开关为屏蔽 DoH 的网络关闭。更改前会精确记录 Windows 的 DoH 列表与网卡条目，切回「自动 (DHCP)」或关闭 DoH 时按原样恢复，不会丢失系统内置的 DoH 列表。

### 5. 功能与修复
- **13 项修复**：创建还原点、完整损坏扫描（CHKDSK 扫描 → SFC → DISM → SFC）、SFC、DISM RestoreHealth、重置网络协议栈、重置 Windows 更新组件、清理临时文件、静默磁盘清理（仅系统缓存与日志，绝不触碰“下载”文件夹、回收站、文件历史版本和 Windows.old；无响应时自动关闭并报告）+ 组件存储清理、NTP 时间同步、安装/修复 WinGet、安装 Chocolatey、**自动登录**（下载微软 Sysinternals Autologon，校验微软签名后才运行）、重启资源管理器。
- **10 项 Windows 功能（实时状态）**：.NET Framework 3.5 与 4.8 高级服务、Hyper-V、WSL、Windows 沙盒、旧版媒体组件（WMP、DirectPlay）、NFS 客户端、OpenSSH 服务端、每日注册表备份、传统 F8 启动菜单、移除 Recall。
- **25 个经典面板**：控制面板、程序和功能、可选功能、网络连接、声音、电源选项、系统属性、区域、日期和时间、鼠标、打印机、用户帐户、安全和维护、防火墙、设备管理器、磁盘管理、服务、计算机管理、事件查看器、任务计划程序、资源监视器、注册表编辑器、启动应用、Windows 更新、系统还原。

### 6. 高级选项（可选专家工具 · 二次确认 · 均可还原）
- **Windows Defender 实时保护策略**：检测篡改保护并拒绝而非绕过；**恢复 Defender** 精确移除所设置的内容。
- **Microsoft Edge**：官方卸载与 WinGet 一键重装 —— **Edge WebView2 运行时** 永不触碰。
- **Microsoft Store**：官方 Appx 卸载与 `wsreset -i` 重装 —— WinGet 不受影响。
- **BitLocker**：关闭驱动器加密（`manage-bde -off`，后台解密）并阻止自动设备加密；**允许 BitLocker** 恢复原始策略。
- **安全注册表清理（HKCU）**：只读扫描失效程序残留（`MuiCache`、`AppCompatFlags`、`AppSwitched`）及 `RunMRU` / `TypedPaths`；删除任何值之前先导出可还原的 UTF-16 `.reg` 备份。

### 7. MicroWin —— 制作你自己的精简 Windows 11 ISO（3.1 新增）
选择一个官方 Windows 11 ISO（**从微软下载** 会打开微软官网页面）和一个版本，WinForge 会生成只包含该版本、并已写入你所选设置的可启动新 ISO。**本机系统不做任何更改**：所有操作都在映像内部完成。
- **映像内**（每一项都可以关闭）：
  - 为所有用户移除「内置精简」页安全列表中的推广应用（列表共 50 款；Windows 11 26H2 ISO 中有其中 13 款）；商店、计算器、照片、终端和记事本保留
  - 移除 ISO 中存在的旧版组件：IE、步骤记录器、数学输入面板、旧版媒体播放器、扩展壁纸、写字板、XPS 查看器和旧版快速助手
  - 关闭 Recall 并通过策略禁止
  - 新用户不会自动安装 OneDrive
  - 阻止推广应用与提示：不静默安装游戏，不自动安装新版 Outlook、Dev Home 或 Teams
  - 不自动启用 BitLocker 设备加密
  - 关闭保留存储
  - 把 WinForge 放到桌面和开始菜单
- **Windows 安装程序**：
  - 借助安装程序的 `LabConfig` 值（与 WinUtil 相同），无需 TPM 2.0、安全启动、受支持的 CPU 型号、4 GB 内存或 64 GB 磁盘即可安装。Windows 11 24H2 及更高版本仍要求 CPU 支持 SSE4.2 与 POPCNT。
  - 无需联网：`BypassNRO` 值会恢复「我没有 Internet 连接」选项。Windows 11 26H2 的安装程序中仍有此值，但微软一直在封堵此类方法：若以后的版本忽略它，请用下方的应答文件创建本地账户。
  - 安装后的 Windows 会写入微软的 `AllowUpgradesWithUnsupportedTPMOrCPU` 值，以后用更新的 ISO 原地升级时可接受不受支持的 CPU 或 TPM 1.2。
- **可选 `autounattend.xml`**：跳过许可与隐私页面，并可创建本地管理员账户。语言、产品密钥和 **磁盘选择始终由你决定：绝不会自动清除任何数据。**
- **驱动程序**：可添加驱动文件夹或本机已安装的驱动。存储驱动也会加入 Windows 安装程序，确保能识别磁盘。
- **更小的 ISO**：只保留所选版本，清理组件存储（`/ResetBase`）并以最高压缩率导出映像（Windows 11 26H2 ISO：8.1 GB → 7.6 GB）。新 ISO 与源 ISO 的 BIOS 和 UEFI 启动映像逐字节一致。
- **可随时停止**：
  - MicroWin 只在自己的 `WinForge-MicroWin` 文件夹中工作，绝不删除不是它创建的文件夹
  - 开始前检查剩余空间
  - 出错、按 **停止** 或关闭窗口后，会卸载映像、卸载注册表配置单元、关闭 ISO 并删除临时文件
  - 完成的 ISO 先经过校验（启动目录、版本、文件）才会提示完成
- **要求**：管理员权限、x64 Windows 11 ISO，以及剩余空间约为 ISO 两倍加 10 GB 的 NTFS 磁盘。制作一次大约需要 20–60 分钟，视电脑性能而定（6 核 + NVMe 固态硬盘约 20 分钟）。

---

## 命令行

无需打开窗口即可应用预设或配置文件 —— 适合重装系统后一键配置或编写脚本。请在**管理员**命令提示符中运行。

```bat
WinForge.exe --preset desktop                 :: 台式机推荐（或 laptop）
WinForge.exe --apply-profile C:\setup\me.json :: 导出的配置文件（优化 + 软件）
WinForge.exe --revert-all                     :: 全部优化恢复 Windows 默认
WinForge.exe --preset laptop --no-restore-point --log C:\setup\winforge.log
WinForge.exe --tab 3 --lang zh                :: 以指定页面和语言打开窗口
```

退出代码：`0` 成功 · `1` 部分步骤失败 · `2` 参数错误 · `3` 需要管理员权限 · `3010` 需要重启。WinForge 是窗口程序，请使用 `start /wait WinForge.exe ...`（cmd）或 `Start-Process -Wait -PassThru`（PowerShell）等待其完成。

---

## 下载与源码编译

1. 前往 **[Releases 发布页](https://github.com/rodvay/WinForge/releases/latest)** 下载 **`WinForge.exe`**，双击即用（仅在点击 **管理员 ↗** 时才请求管理员权限）。
2. 自行编译（仅需 Windows 10/11 自带的 .NET Framework C# 编译器，无需 Visual Studio）：

```bat
git clone https://github.com/rodvay/WinForge.git
cd WinForge
build.bat
```

### 测试

```powershell
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1              # 单元 + 界面检查，任何电脑都可安全运行
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1 -Mode sandbox # 在 Windows 沙盒中完整端到端测试
```

- **单元 + 界面（19,000+ 项检查）**：三语目录完整性、确保没有两个优化修改同一设置、精确还原引擎（所有值类型、缺失的注册表项、事务回滚、共享 IPv6 位掩码全部 108 种应用/还原顺序）、配置导入导出、命令行解析、MicroWin（Windows 映像头与 XML、应答文件、注册表计划、账户名、工作文件夹安全、可启动 ISO 写入器及其 El Torito 启动目录），以及每个页面在 3 种语言 × 4 种缩放下渲染并检查点击区域重叠。仅修改临时的 `HKCU\Software\WinForgeTest` 并在结束后删除。
- **Windows 沙盒（端到端）**：逐项应用、验证并还原每一项优化，精确比对每个注册表值、服务、任务与设置的前后状态；并测试更新模式、Defender、BitLocker、DNS（含 DoH 与测速，精确比对 DoH 列表与网卡注册表）、精简、OneDrive、WinGet 与 Chocolatey 安装/检测/卸载、Edge、Windows 功能、修复、自动登录（下载、签名、启动）、命令行与实时窗口。加上 `-Iso <Windows 11 ISO>` 时，还会完整制作一个 MicroWin ISO，然后在映像内检查结果（应用、组件、每一项注册表更改、快捷方式、Windows 安装程序），将启动目录与源 ISO 比对，并确认按 **停止** 后不留任何残留。在沙盒之外会拒绝运行。

### 注意事项
- **禁用更新**：WinForge 也会尝试关闭更新医生与更新健康服务，但多数系统版本中它们受 Windows 保护，更新服务可能在一段时间后重新开启；如遇此情况请再次执行「禁用更新」，或改用「推荐」模式。
- 标记为 **不可用** 的卡片在本机无法生效（例如未安装微软商店时的「商店搜索结果」，或系统镜像缺少功能存储时的 Windows 功能），WinForge 不会修改它们。
- 带 **需重启** 标签的优化在重启后生效；与资源管理器相关的优化会提示重启资源管理器。
- 创建还原点需要 C: 盘启用系统保护 —— WinForge 会在需要时自动开启。
- **MicroWin 与密码**：与所有 Windows 应答文件一样，`autounattend.xml` 中的本地账户密码只经过 Base64 编码，并未加密。请勿分享包含密码的 ISO，或将密码留空，首次登录后再设置。

## 社区与友情链接

- 感谢 **[LINUX DO](https://linux.do)** 社区的开源分享氛围与各位佬友的支持与反馈！

## 开源协议

基于 **MIT License** 开源 — 详情见 [LICENSE](LICENSE)。
