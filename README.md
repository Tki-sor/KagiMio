# KagiMio · 钥宫澪

开源（`GPL-3.0-or-later`）、轻量、简体中文默认（支持 English 切换）的桌面密码管理器与自动填充客户端，采用 Rust 共享核心（`core/`）与 Avalonia 跨平台桌面界面（`desktop/`），数据目录与密钥命名空间完全独立隔离。

## Windows 桌面客户端

从源码构建 Windows x64 版需要 .NET 8 SDK、支持 Rust 2024 edition 的稳定版 Rust（MSVC 工具链）、Visual Studio C++ 构建工具及 Windows SDK。首次构建需要下载 Cargo 和 NuGet 依赖。在仓库根目录运行 `.\PublishDesktop.cmd` 即可构建原生核心并打包桌面端。

### 界面和渲染设置

首次使用默认选择「纯净工具」和 CPU 渲染。已有的皮肤和渲染偏好会保留。在「设置 → 常规与外观」中开启「使用 GPU 渲染」即可启用硬件加速，关闭时使用 CPU。切换即时生效，当前窗口和编辑内容会保留。GPU 不可用时会回退到 CPU 并提示。

Windows 的「帧率上限」默认为 60 FPS，也可选 90 或 120 FPS。窗口所在屏幕的当前刷新率高于 120 Hz 时，可以选择「跟随屏幕」，例如 165 Hz。刷新率会四舍五入为整数。选择跟随后，移动到其他屏幕时上限会自动调整。垂直同步默认关闭，开启后还会受屏幕刷新率限制。实际帧率取决于窗口尺寸、系统缩放、特效和设备负载。

三套皮肤共用页面、弹窗与详情的过渡动画。Windows CPU 模式下，客户端按窗口尺寸和系统缩放复用帧缓冲、壁纸、渐变和阴影。大范围重绘会按 CPU 核心数和画面大小分成最多六个区域并行绘制，所有区域完成后再提交画面。输入光标、悬停和星芒等局部变化只更新需要重绘的区域。

「炫酷星穹」保留场景淡入、星环、刻度和粒子动画。切换场景时，客户端会在后台按实际显示尺寸准备壁纸。每个场景控件最多复用四张近期壁纸，闲置壁纸缓存上限为 32 MiB。该缓存只存放内置插画。

渲染适配集中在 `desktop/src/KagiMio.Rendering`，使用了 Avalonia 11.2.5 的私有接口。构建时会显示 AVA3001 提醒。升级 Avalonia 时需一并验证监视器缩放、窗口缩放、画面缓存和 CPU/GPU 往返切换。

### 构建、运行与发布打包

| 命令 | 用途 |
| --- | --- |
| `.\PublishDesktop.cmd` | 编译 Release 版 Rust 原生核心（`kagimio_core.dll`），发布自包含 ReadyToRun Windows x64 成品至 `dist\KagiMio-win-x64\`，并复制最新 `kagimio_core.dll`、`LICENSE`、`core\NOTICE.md` 及中英双语 `README.txt` |
| `.\RunDesktop.cmd` | 启动本地桌面客户端（支持默认登录/解锁窗、`--background` 系统托盘后台启动、`--demo` 隔离离线演示库、`--main`、`--preview-popup-dark`） |
| `.\TestCore.cmd` | 在隔离临时目录运行 Rust 工作区离线测试并构建 `kagimio-ffi` |
| `.\TestDesktop.cmd` | 构建测试所需的 Rust 原生库，然后编译并运行 Avalonia 桌面端 xUnit 测试套件 |

若直接运行 `dotnet test`，请先在项目根目录执行 `cargo build --locked --manifest-path core/Cargo.toml -p kagimio-ffi`。桌面端优先加载已构建的 Release 原生库，其次加载 Debug 原生库。

- **发布包产物**：`dist\KagiMio-win-x64\` 为免安装自包含 Windows x64 包，保留整个目录并双击 `KagiMio.Desktop.exe` 即可运行。
- **数据隔离与许可**：默认数据目录为 `%LOCALAPPDATA%\KagiMio\desktop-data`，可通过环境变量 `KAGIMIO_DATA_DIR` 指定隔离目录；绝不与 NativeWarden 或其他密码管理器共享配置、缓存、凭据或系统密钥。遵循 `GPL-3.0-or-later`，详见 [LICENSE](LICENSE) 与 [core/NOTICE.md](core/NOTICE.md)。

### 已完成核心功能

- **Bitwarden / Vaultwarden 协议与完整密码库管理**：支持官方与自托管服务器登录、两步验证（TOTP、邮件验证码等）、加密同步、脱敏列表检索、按需单条详情解密，以及登录凭据、安全笔记、银行卡的完整增删改查（新建、编辑、收藏、回收站移入/恢复、永久删除）、TOTP 倒计时与密码生成器。Rust 核心通过 `kagimio_core.dll`（28 个 C ABI 导出函数）提供内存清零（`km_string_free`）与 panic 边界隔离，默认关闭后台推送、网站图标拉取与静默更新检查。
- **Windows 硬件安全与会话守卫**：基于 Windows NGC 硬件密钥封装与账号隔离 DPAPI 句柄的 Windows Hello 生物解锁；受保护剪贴板（写入历史与云同步排除标记、基于剪贴板序列号防误清外部复制、定时自动清空）；空闲超时锁定、系统锁屏/休眠联动锁定、可自定义全局快捷键及独立命名空间开机自启。
- **系统托盘与自定义规则引擎**：原生系统托盘驻留与隐藏最小化；内置自定义桌面应用绑定、进程名与窗口标题正则匹配引擎及实时规则测试器；全界面中英双语 100% 对称并支持浅/深色主题。
- **Windows 桌面实时自动填充与 L4 降级护栏**：基于 Windows UI Automation 的实时登录字段识别、非激活单行 `A · 原生紧凑` 候选浮窗（支持多屏及负坐标边缘避让、键盘导航）与受控逐字段写入；对 QQ `9.9.37.54395` 启用 5 重只读硬证据核验并强制降级至 L4 受保护复制辅助（同时阻断对未核验写入能力的 QQ / 微信 / Steam 进程执行直接写入）。

### 全仓库回归验证与冒烟结果

| 验证项 | 命令 | 结果 |
| --- | --- | --- |
| Rust 核心与 FFI | `.\TestCore.cmd` | **349 通过，0 失败**（`kagimio-core` 262 + `kagimio-crypto` 80 + `kagimio-ffi` 5 + `kagimio-testkit` 2；27 项联机测试需 `KAGIMIO_TEST_SERVER` 默认跳过） |
| Avalonia 桌面端 | `dotnet test desktop/KagiMio.Desktop.sln -c Release` | **144/144 通过，0 失败**（1 条 AVA3001 提醒，0 错误） |
| 只读策略与配对断言 | `.\InspectApps.cmd --test` | **684/684 通过，0 失败**（156 项往返策略 + 263 项探测与配对策略 + 265 项合成断言） |
| QQ 本地仿真验收 | `.\TestQQLab.cmd` | **46/46 通过，0 失败**（`pairedWrites=2 releases=2`） |
| 发布包三模式冒烟 | `dist\KagiMio-win-x64\KagiMio.Desktop.exe` | 隔离 `KAGIMIO_DATA_DIR` 下默认登录窗、`--main`、`--preview-popup-dark` 均干净启动，0 字节 stderr，正常退出 |

### 后续路线（P2 / P3 待完成）

- **P2 · 第三方应用写入核验与浏览器扩展**：在明确授权下完成真实 QQ `9.9.37.54395`、Steam 与微信的写入能力核验（当前仍保持 `WriteCapabilityVerified = false` 并降级为 L4 受保护复制辅助）；补齐 Edge / Chrome / Firefox 浏览器扩展（来源绑定、导航跟踪与保存更新提示）。
- **P3 · Linux 桌面支持**：分别验证 X11 与 Wayland 下 KDE、GNOME、niri 的浮窗定位、字段识别与设备解锁能力。

---

## 只读检查与底层实验工具

以下工具用于只读探测真实桌面应用、本地模拟框架兼容性与复测 P0–P0.10 识别/降级契约。**运行实验与模拟程序时请勿输入真实凭据**（模拟值公开写在测试代码中）。

### 只读检查真实应用

[InspectApps.cmd](InspectApps.cmd) 只检查已经打开的 QQ、微信、Steam。它独立于模拟填充程序，不携带账号，不写入或提交。日常账号保持原来的登录状态即可。

在项目根目录运行 `.\InspectApps.cmd` 做一次检查。运行 `.\InspectApps.cmd --watch` 可在短时间内重复采样，方便自行切到已打开的窗口。无需输入文字。可加 `--en` 切换到英文输出。详见[检查工具说明](readonly/README.md)。

结果按应用汇总。普通编辑框可能来自搜索或聊天，无法据此确认登录页。没有检测到标准密码框也可能因为窗口隐藏、当前页面未提供密码输入或使用了自绘控件。检查不会主动打开这些应用或切换其登录方式。

| 本机登录页观察 | 结果 |
| --- | --- |
| Steam 11.34.72.15 | 9 轮中 8 轮同时发现一个普通编辑框和一个密码框，最后 3 轮确认密码框聚焦。未验证普通框用途或真实写入 |
| QQ 9.9.37.54395 | [P0.9 多通道只读终审](readonly/VERIFICATION.md#p09-真实-qq-多通道只读终审)证实密码框为重挂到根窗口的 Win32 `Edit(ES_PASSWORD)`，获闪烁光标与 MSAA 独立印证（Chromium UIA 仅见宿主 `Group`）。账号配对与真实写入尚未验证，自动填充继续禁用 |
| 微信 | 本次暂不可用，未验证 |

登录页检查使用 `.\InspectApps.cmd --login-check`。仅观察 QQ 的旧版定时检查为 `.\InspectApps.cmd --qq-only --login-check`。[逐轮匿名记录](readonly/VERIFICATION.md)区分了窗口可见、焦点命中和密码标记。

### QQ 本地模拟实验与双浮窗演示

运行 [TestQQLab.cmd](TestQQLab.cmd) 可在不打开 QQ 的情况下自动复测。46 项本地场景均通过，覆盖根窗口与编辑框同时聚焦、组内与组外密码框、隐藏或冲突字段、控件重建、重复选择、同一窗口的焦点往返，以及 P0.9/P0.10 深度 UIA、重挂原生 `Edit(ES_PASSWORD)`、账号框同窗配对与 L4 受保护降级。详见[本地验证说明](qqlab/README.md)。

- **本地 QQ 同构互动填充演示**：运行 `.\RunQQDemo.cmd`（支持 `--en`、`--dark`），体验与 QQ `9.9.37.54395` 同构的本地登录窗（普通账号框 + 重挂无 `WS_CHILD` Win32 密码框 + 主界面搜索/普通分组反例），点击输入框弹出 `A · 原生紧凑` 单行候选浮窗，支持虚构账号 L2 复核填充与 L4 受保护剪贴板降级切换。
- **真实 QQ 只读浮窗锚定预览**：运行 `.\PreviewQQPicker.cmd`（支持 `--en`、`--dark`），在已打开的 QQ `9.9.37.54395` 登录页点击密码框或账号框，预览不抢焦点的原生紧凑候选浮窗精准锚定效果。该程序完全不链接写入或剪贴板代码，严禁向真实 QQ 写入任何内容。

### QQ 专项检查

当前版本无需重复点击。开发时优先用 [本地模拟实验](TestQQLab.cmd)。`.\InspectApps.cmd --qq-pair` 用于对照同一窗口内焦点来回切换时公开的控件信息。它只比较编辑框、分组和有密码标记的编辑框，不能证明分组的用途。详见[同窗对照的判读方法](docs/architecture.md#qq-同窗焦点往返的判读方法)。

在已有 QQ 密码登录页可用时，双击 [InspectQQ.cmd](InspectQQ.cmd)，再切回 QQ，点击一次空白密码框即可。无需输入内容、登录或退出账号。如果只有日常聊天窗口，跳过这项检查。

也可运行 `.\InspectApps.cmd --qq-diagnose`，英文版追加 `--en`。工具最多等待 30 秒让已核验的 QQ 窗口进入前台，命中后最多再观察 15 秒。连续两轮确认同一个密码控件有焦点即可提前结束。等待超时表示没有有效的前台样本。观察到密码焦点也只说明 QQ 公开了该项属性，工具没有填充功能。详见[各类结果的处理方式](docs/architecture.md#QQ-适配策略)。

## 本地 Electron 三层对照

运行 [TestElectronLayers.cmd](TestElectronLayers.cmd)，让实验窗口保持在前台，无需输入。实验会切换自有空白表单，对照页面的 DOM、Chromium 无障碍树与独立的 Windows UI Automation 观察结果。窗口和控件同时报告焦点时，分别记录两个节点。只有自建表单里的标准正例会使用虚构数据做自查。

实验不连接 QQ，也不开放外部调试端口。QQ 只使用上面的只读入口。详见[三层对照结果](layers/README.md)和[判读方法](docs/architecture.md#electron-三层对照的判读方法)。

## 无协作表单实验

双击 [RunCompat.cmd](RunCompat.cmd) 启动 Win32 样本。点击用户名框或密码框，选择一条候选。观察用户名、密码掩码和长度，再点击搜索框确认它不会列出账号。窗口没有登录或提交功能，关闭示例窗口结束实验。

可以从项目根目录按框架启动其他样本。一次运行一个，关闭后再运行下一个。已准备好本机的运行环境，其他机器首次准备依赖的步骤见下表。

| 样本 | PowerShell 命令 | 运行环境 |
| --- | --- | --- |
| Win32 | `.\RunCompat.cmd win32` | Windows 系统 EDIT 控件 |
| WinUI 3 | `.\RunCompat.cmd winui` | [Windows App Runtime 与 .NET](compat/winui/README.md) |
| Electron | `.\RunCompat.cmd electron` | [独立 Electron 运行时与本地页面](compat/electron/README.md) |
| Qt Widgets | `.\RunCompat.cmd qt` | [CPython 与 PySide6](compat/qt/README.md) |

加 `--en` 可启动英文版。运行 [TestCompat.cmd](TestCompat.cmd) 时传入 `all` 可依次验收四个默认样本，测试期间会切换示例窗内的焦点。

### 复测 Electron

在项目目录运行 `.\TestCompat.cmd guided`，在两分钟内点击「开始验证」。启动器会先用默认参数独立启动三次 Electron，再依次测试四个框架。检查期间请保留模拟窗口在前台。选择被撤销、没有取得前台或控件不可用时，工具不会向其他窗口尝试填写。

体验模式运行 `.\RunCompat.cmd electron`。若示例在后台，请自行选中该窗口并点击登录字段。交互版可以等待用户把窗口切到前台。自动化测试有时间上限，超时会记为未通过。

本机由用户主动启动的两批测试中，默认 Electron 示例累计 5/5 通过。两轮四框架验收均为 3/4，Win32 常规填充通过，表单重建专项未通过。后台启动无法保证获得前台，详细时序和边界见 [Electron 回归记录](compat/ELECTRON.md)。

各示例不需要 KagiMio 的控件标识、点击计数、预设账号或填充接口。客户端只对本次启动的示例生效。不同框架公开的无障碍信息和写入能力有差异，运行结果按[兼容性验证记录](compat/VERIFICATION.md)逐项判断。密码长度提示仅用于观察，不能判断每个字符是否正确。

**磁盘占用**　四个样本的本地运行时、构建依赖和离线安装包都在 `bin/compat/`，本机合计约 1 GiB。Win32 样本可单独构建和运行，无需其余三个框架。上述目录属于验证环境，不随正式客户端分发。

## 原始 WPF 协作实验

在 Windows 上双击 [Run.cmd](Run.cmd) 启动简体中文版。已构建时，也可直接打开 [bin/KagiMio.exe](bin/KagiMio.exe)，请保留同目录的测试程序和依赖文件。源码构建使用 Windows 的 .NET Framework 编译器、WPF 和 UI Automation 组件，无需管理员权限、网络依赖或额外的 .NET SDK。

1. 点击模拟登录窗口的账号框或密码框，输入框附近会出现三条候选。
2. 选择澪、空或凛。观察用户名、掩码密码和窗口内的匹配反馈。不会自动提交。
3. 试试另选账号、清空和点击普通输入框。普通框不应出现候选。切到别的应用后，旧选择应当失效。
4. 关闭模拟登录窗口结束实验。

从项目目录的 PowerShell 也可启动英文版或运行验收。

```powershell
.\Run.cmd --en
.\Test.cmd
```

验收会短暂弹出测试窗口。切换前台、拖动或改动焦点可能触发安全中止。详细条件和已通过项目见[验证记录](prototype/VERIFICATION.md)。

## WPF 协作实验的范围

实验使用 Windows UI Automation 跨进程查找控件和请求写入。允许的目标固定为本次启动的测试程序，已知的控件标识和测试窗维护的交互计数也是校验条件。它可以检验真实的控件和浮窗交互，覆盖范围限于这个配合测试的窗口。第三方应用要另测可访问性、身份、焦点和可写性。

正式路线采用 Rust 共享核心、Avalonia 跨平台主界面和平台独立的候选窗。原型用 C# 和 WPF 快速验证 Windows 行为。默认方向为 **A · 原生紧凑**。

![原型中的单行候选浮窗](docs/picker.png)

| 文档 | 内容 |
| --- | --- |
| [开发计划](PLAN.md) | P0 验收、下一轮实验和 MVP 顺序 |
| [技术选型](docs/architecture.md) | 架构、平台边界、密钥安全与兼容矩阵 |
| [NativeWarden 审查](docs/nativewarden-review.md) | 本地修改版的许可、登录修复、资源和复用风险 |
| [四种界面框架实测](compat/VERIFICATION.md) | 独立表单行为、拒填与复测步骤 |
| [Electron 稳定性复测](compat/ELECTRON.md) | 启动、前台交接和文档就绪的分项结果 |
| [真实应用只读结果](readonly/VERIFICATION.md) | QQ、微信、Steam 可见字段和检测范围 |
| [外观对照](docs/appearance.html) | 两种候选窗、简中和英文、深浅色及角色开关。此页面仅供视觉选择 |
