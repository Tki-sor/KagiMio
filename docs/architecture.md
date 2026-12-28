# KagiMio 技术选型与安全边界

## 结论

Windows 上可以把标准登录框识别、候选展示和填写拆开验证。影响覆盖率最大的因素是目标应用是否公开可信的控件语义、是否允许写入、填充时能否再次确认目标。一个有边框的文本区域、一个窗口名字或一个进程名都不足以授权。首批成果应是一张有版本号和失败原因的兼容表。

实现进度见[开发计划](../PLAN.md)、[原型验证记录](../prototype/VERIFICATION.md)和[无协作样本验证记录](../compat/VERIFICATION.md)。本文描述正式版设计。图中的 Rust、Avalonia、设备解锁和网络路径均属后续阶段。

## 组件和数据流

```mermaid
flowchart LR
  W[Windows UIA / Win32] --> T[平台目标描述]
  L[Linux AT-SPI 与桌面适配] --> T
  T --> P[应用身份与字段策略]
  P --> E[自动填充状态机]
  E -->|脱敏候选| F[平台候选窗]
  F -->|单次选择| E
  E -->|复核并按字段授权| X[平台写入器]
  X -->|每次写入前确认| T
  V[Rust 密码库与锁定策略] <--> E
  H[主密码与设备密钥] --> V
  B[Bitwarden 协议适配] <--> V
  C[加密缓存与同步游标] <--> V
  V <-->|句柄与最少展示字段| A[Avalonia 主界面]
  I[中英文资源及可关闭的主题角色] --> A
  I --> F
  R[浏览器扩展] <-->|限定扩展 ID 的本机通信| N[原生消息宿主]
  N <-->|独立网页来源策略| V
```

| 领域 | 推荐及理由 | 代价和验证 |
| --- | --- | --- |
| 密码库与同步 | Rust 独占解密、会话和策略，先核对 [NativeWarden 本地包](nativewarden-review.md) 的核心与接口，协议行为用固定样例验证 | 需要维护跨语言接口、取消和内存所有权。锁定主动清除密钥、搜索索引、派生数据和未消费请求 |
| 主界面 | 用户选择 [Avalonia](https://docs.avaloniaui.net/docs/supported-platforms) 和 C#。Windows、Linux 复用视图、键盘操作、主题、无障碍和翻译 | [WinUI 3](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/) 更便于复用已有 Windows 界面，但需要单独维护 Linux 界面。Avalonia 的平台支持不保证有权限定位别的窗口 |
| 系统集成 | Windows 做 UIA 工作线程和无激活的 HWND，Linux 独立实现。首轮 WPF 验证行为，正式浮窗先测试 Avalonia 的原生窗口句柄与无激活能力 | 若窗口激活、渲染时延或无障碍不达标，将候选宿主换为系统窗口，保留状态机和数据接口 |
| 进程边界 | 桌面进程先用版本化 C ABI 调用 Rust。消息宿主只转发有界请求到已解锁实例 | 核对静态库与动态库的差异。明确调用约定、对象释放、异常隔离、回调线程和取消。托管堆可能产生明文副本，尽量在可信平台适配器中完成写入 |
| 语言与风格 | 键名和参数统一，简体中文默认、English 可选。原生壳、扩展和主界面共用术语表 | 持续检查缺键、英文膨胀、读屏、键盘、缩放及减少动态效果。深浅色与隐藏角色独立设置 |

**默认外观已选 A · 原生紧凑。** [两款候选窗对照](appearance.html)可离线切换语言、主题和角色标识。单行优先给账号留空间，长文本允许视觉截断，读屏和用户主动查看仍可区分。若遮罩和截断造成两个候选无法分辨，正式版需先提供别名或可区分提示。选中后反馈结果，绝不展示密码。钥宫澪（Kagimiya Mio）的银白长发、冰蓝发梢、猫耳、钥匙发饰与白蓝制服留给后续登录页、解锁页和空状态。候选窗不依赖角色动画或额外确认。

### 填充契约

1. **观察**。Windows 订阅焦点和前台变化，按事件去重，只看前台允许的应用。UIA 查询放在[独立 MTA 线程](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-threading)。超时的结果一律丢弃，耗时提供程序必要时隔离到可回收的工作进程。禁止全桌面遍历、采集键入内容和后台截屏。
2. **绑定**。目标快照包含本次进程实例、顶层窗口、当前控件、表单内用户名和密码控件、角色、矩形、焦点代次与时效。正式版优先使用包身份或可验证的发行者与程序身份。未签名程序需用户确认可信来源并固定身份，程序变更重新评估。应用绑定只约束候选范围。
3. **展示**。密码库锁定时不展示账号。解锁后按明确绑定、最近成功使用排序，最近记录按账号与应用隔离，允许清除。浮窗拿到一次性候选 ID、别名和按设置掩码的用户名，无密码、TOTP 种子或令牌。可随时收起。
4. **选择**。点击仅授权当前目标的指定字段。键盘搜索、主密码或 Hello 验证需要可激活窗口，先撤销旧授权。返回后再确认目标与选择。搜索其他账号时显示目的应用，跨绑定需明确确认，不自动写入长期规则。
5. **复核并写入**。逐次检查前台、进程实例、页面或表单、焦点、目标控件实例、可见性、可写性、密码标志和会话代次。只通过已验证的控件接口逐字段写入，不读取密码做反查。用户名可能触发表单重建，此时只报告部分完成，停止第二次写入，禁止尝试往新焦点补发或盲目回滚。禁止自动回车和提交。
6. **失效**。前台切换、焦点变化、控件消失、超时、会话锁定、权限撤销、显示环境变化等事件触发取消或重新定位。过期响应和重复点击失效。跨进程检查与写入存在时间间隙，无法提供原子性保证。恶意目标程序或已失陷的用户会话仍可能得到已填内容。

### 兼容性矩阵

下表是工程预期。填充证据来自[协作样本](../prototype/VERIFICATION.md)和[无协作样本](../compat/VERIFICATION.md)，[真实窗口观察](../readonly/VERIFICATION.md)单独记录。L1 是标准自动识别，L2 是版本化应用规则，L3 是最后才考虑的 AI 辅助制订规则，L4 是手动面板。无法确认目标时，L4 仅提供查看和重新选择目标。

| 环境 | 预期路径 | 需要验证的边界 |
| --- | --- | --- |
| Win32 EDIT / WPF | 首选 L1 | [Edit 规范](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-support-for-the-edit-control-type) 的 Edit、IsPassword、ValuePattern、IsReadOnly 分别检查。密码值不可读，支持写入要单独验证。WPF 控件可能没有独立 HWND |
| WinUI 3 | L1 或 L2 | [PasswordBoxAutomationPeer](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.automation.peers.passwordboxautomationpeer) 需实际暴露所需模式。多窗口、模板替换和重绘时重新验证 |
| Electron / WebView | 条件满足时 L1 或 L2 | [Electron 无障碍树](https://www.electronjs.org/docs/latest/tutorial/accessibility) 受应用、渲染器和可访问性设置影响。应用壳身份无法证明内嵌远程页面的来源，来源不明则停用。常规浏览器走扩展 |
| Qt Widgets / Quick | L1、L2 或 L4 | 检查 [QAccessible](https://doc.qt.io/qt-6/qaccessible.html) 和控件实现，确认密码语义和可写性。不同版本、插件、定制控件逐一测 |
| QQ 9.9.37.54395 | L2 只读识别已验证，禁止写入 | P0.9 多通道探针证实密码框为重挂到根窗口的 Win32 `Edit(ES_PASSWORD)`（`WS_CHILD=0`、`WS_POPUP=0`、`GAParent==Root`），获闪烁 Caret 与 MSAA（`Text+Protected+Focused`）独立印证；Chromium UIA 仅见宿主 `Group`。规则 `qq-nt-p0.9-r2` 精确绑定版本且 `WriteCapabilityVerified=false`，账号配对与真实写入留待 P2 验证 |
| Steam 11.34.72.15 | 密码标记和焦点已观察，禁止写入 | 同一窗口的另一个编辑框用途未验证。安装目录、签名或版本发生变化后重新核验 |
| 微信与其他启动器 | 待测 | 扫码页、Canvas、自绘、保护界面或高权限目标无法可靠确认时拒绝自动写入。遵守 [UIA 安全边界](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-security-overview)，不要求提权、不注入 |
| X11 | AT-SPI 加窗口管理器适配 | [EditableText](https://gnome.pages.gitlab.gnome.org/at-spi2-core/libatspi/method.EditableText.set_text_contents.html) 可提供写入接口，不能据此推定身份可信。分别检查工具包、活动窗口关联、坐标与密码角色 |
| Wayland 下 KDE、GNOME、niri | 先验证 L4，按能力提升 | [Wayland 核心协议](https://wayland.freedesktop.org/docs/book/Protocol.html) 不提供任意窗口的全局位置。分别探测 AT-SPI、合成器、[快捷键门户](https://flatpak.github.io/xdg-desktop-portal/docs/doc-org.freedesktop.portal.GlobalShortcuts.html) 和 [niri 浮动布局](https://niri-wm.github.io/niri/Floating-Windows.html)。仅有快捷键授权不代表能定位和写入。XWayland 单列 |

候选列表采用[无激活窗口](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles)配合 [WM_MOUSEACTIVATE](https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-mouseactivate)。以 [UIA 物理像素矩形](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-and-screen-scaling) 为准，按屏幕工作区计算下方、上方及水平避让。测试负坐标、100% 至 200% 混合缩放、任务栏、多屏移入移出及下拉菜单冲突。

**还要处理写入器自己导致的焦点移动。** [UIA AutoSetFocus](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomation2-put_autosetfocus) 默认可能在 Invoke 或 SetValue 前激活目标控件。P0 联调发现，当原焦点在密码框，先写用户名会改变焦点，导致第二步被安全策略拦下。即使关闭该开关，首轮复测仍观察到焦点移动。需要分别从用户名和密码框启动回归，并确认测试驱动本身不会改变被测目标。

若平台确实需要切焦，先核对原焦点，只能按本次明确选择的计划在同一已验证表单内转到指定控件。再次确认前台、窗口、进程实例、目标字段与交互代次后才能继续。禁止无条件抢回焦点。任何未预期的转移立即取消。最终实施方式和测试边界以[验证记录](../prototype/VERIFICATION.md)为准。

### 去掉目标应用的协作信号

P0 中的测试窗会记录交互次数，便于证明一段时间内是否发生了切焦。P0.1 开始，目标只展示普通的表单和可见标签。模拟密码库及账号选择仅存在于客户端，验收程序可以查看示例界面上显示的密码长度，填充决策不能使用这个结果。

| 问题 | 可以使用的依据 | 不能单独作为依据 |
| --- | --- | --- |
| 这个窗口属于谁 | 本次启动时保留的进程对象、前台顶层窗口和窗口所属进程 | 标题、路径尾部或曾经用过的 PID。运行时宿主也不能代表其加载的全部应用 |
| 哪两个字段是一对 | [Edit 控件的密码属性和写入模式](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-supporteditcontroltype)、正常可访问标签、同一可验证表单内的唯一配对 | 屏幕位置、输入框次序、出现了两个文本框、上次填写成功 |
| 选择还有效吗 | 每次写入前重查前台、焦点和两个控件，结合系统事件撤销旧请求 | [RuntimeId](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomationelement-getruntimeid) 只在有限范围内唯一，可能被复用 |
| 写入是否生效 | 虚构用户名、示例界面显示的掩码长度、每一步的返回结果 | 仅方法调用成功，或仅观察到密码框非空 |

进程外 [WinEvent 通知](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwineventhook)异步送达，某些工具包也不会为每个变化提供一致的通知。焦点切走又回来的短暂间隔可能落在两次观察之间。客户端可以检测已收到的变化并取消请求，无法凭一次前后台检查证明期间毫无变化。即便两次写入均成功，也不能推导真实网站完成了登录。

### 框架差异对设计的影响

- **识别与写入分开判定**。本机 Win32 样本使用标准 EDIT 控件。原先的 UIA 写入路径引发额外的焦点通知，实验改用限定于已核验 EDIT 的 [WM_SETTEXT](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-settext)。这个消息发给普通顶层窗口可能改写标题，因此不能对任意 HWND 使用。单独核对窗口类、进程、所属表单、密码样式、可见性和只读状态，调用采用[有界超时](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendmessagetimeoutw)。失败或超时后不向其他字段重发。
- **窗口身份与控件身份分别确认**。遇到输入子窗口，应核验[根窗口](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getancestor)、[窗口所属线程和进程](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getwindowthreadprocessid)及具体字段。仅同进程不足以证明是同一登录界面。[前台窗口](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getforegroundwindow)短暂为空时也应拒绝。
- **焦点属性与焦点事件分别验证**。本次 WinUI 3 样本中，短暂切走再返回时，单独查询当前焦点或订阅焦点属性变化都曾漏掉变化。增加 [UIA FocusChanged 通知](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-eventsforclients)后，旧选择在本机测试中失效。通知只用作撤销依据，不能单靠事件授予填充权限。
- **Electron 测试只涵盖本地页面**。按默认方式启动，先等待系统可访问性树可用，无法取得稳定字段时不显示候选。强制开启辅助功能的诊断结果另列。远程页面需要独立的来源验证，不能靠宿主进程的身份授权。Qt 的结果也只适用于本次 Widgets 版本和控件，不能直接外推至 Qt Quick 或游戏启动器。

规则只允许声明应用身份、适用版本、字段角色、选择条件和失败行为。拒绝任意代码、脚本、任意键序列和远程指令。规则包需要来源可查、可回滚、带正反例。最后阶段再讨论用户主动开启的 AI 建议，默认不外发窗口树、截图或条目。

### Electron 窗口就绪与授权

Windows 上，[Process.MainWindowHandle](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.mainwindowhandle) 可能返回缓存值，窗口还没有出现时也可能为零。[前台激活](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow)受操作系统限制。因此，启动进程、识别到窗口、得到前台、控件树可用和用户明确选择是五个独立条件。

| 阶段 | 通过条件 | 未通过时的行为 |
| --- | --- | --- |
| 发现 | 从本次启动的进程确认可见根窗口及前台归属 | 等待目标出现，不靠标题或固定的第一个句柄推断 |
| 就绪 | 前台目标稳定，页面公开可核实的标准控件 | 区分窗口未就绪、失焦和控件树不可用，不切换至宽松模式 |
| 授权 | 用户明确选择，进程、窗口和字段仍与选择时一致 | 每次请求只用一次。窗口切换、焦点移动或控件失效均不能沿用旧授权 |
| 恢复 | 用户重新聚焦后重新识别，并重新作出选择 | 禁止回放已取消的操作或自动向新窗投递凭据 |

### 真实应用的只读边界

用户自行打开可用的 QQ、微信或 Steam 窗口。只读检查与模拟库填充分别构建。真实应用只允许输出经过身份核验的应用版本、窗口数、标准编辑框及密码属性的汇总。工具不主动打开或切换窗口，不向目标发送凭据，不读取窗口标题、控件名称、输入值和页面正文，也不使用截图或剪贴板。

可见编辑框可能是搜索、聊天或其他字段。只有密码标记与其他可编辑控件的组合也不足以确认账号对应关系。不能为了获取登录页而退出日用账号。未运行、没有可见窗口、没有公开标准字段和访问失败分别记录，无样本时不作兼容承诺。真实写入仍需单独评估身份、页面来源、控件匹配与焦点失效机制。

### QQ 适配策略

旧版在每轮 UIA 遍历后只比对一次顶层窗口句柄，并且只统计已筛选字段的焦点。[九轮记录](../readonly/VERIFICATION.md#QQ-单项对照)中两个指标都是零。系统切换窗口期间，[GetForegroundWindow](https://learn.microsoft.com/zh-cn/windows/win32/api/winuser/nf-winuser-getforegroundwindow) 可能返回空句柄。即使一个输入区域看起来有焦点，应用也可能只把焦点报告给文档或容器。现有记录不足以确认其中哪种情形发生过。

QQ 专项仅改变观察顺序和诊断结果。先确认已核验的进程实例、前台根窗口和可见性，再在其子树内分别判断 [HasKeyboardFocus 与 IsPassword](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-automation-element-propids)。[旧式保护位](https://learn.microsoft.com/en-us/windows/win32/winauto/object-state-constants)单列。读取前后复核窗口和焦点，一致只说明两个采样时刻相符。

| 观察结果 | 工程决定 |
| --- | --- |
| 未命中已核验的 QQ 前台，或读取中换窗 | 该轮不能用于判断字段支持。其他 QQ 窗口中的字段也不参与配对 |
| 前台已确认，焦点仅在文档、按钮或未知控件 | 记录可观察到的层级，保留未决。不能把附近的编辑框当成焦点 |
| 只有一个未见保护标记的编辑框 | 不推定它是账号框或密码框。不能依据位置、字段顺序、窗口标题或历史绑定补全缺失角色 |
| 只有旧式保护位 | 单列保护线索，保留待核验，不选择附近的普通编辑框 |
| 一个编辑框和它的容器同时声明焦点 | 只有在能核对同源祖先关系时，才报告唯一编辑节点线索。它仍可能是搜索框 |
| 多个编辑框、无关的兄弟节点或关系无法核实 | 保留歧义，不根据先后顺序或相对位置决定目标 |
| 同窗内唯一的聚焦字段有明确的密码标记 | 只确认这一密码焦点。账号角色、两字段同属一个登录表单和可安全写入仍须独立验收 |

[首次前台实测](../readonly/VERIFICATION.md#新版-qq-账号框与密码框实测)在两次运行中分别取得 14 个前台有效样本。账号区有多个节点声明焦点，密码区有非编辑节点声明焦点。这两组结果用于设计离线对照。

#### 焦点结构判读

一个窗口里有多个节点同时声明键盘焦点时，需要知道它们之间的关系。例如，一个控件包含一个编辑框时，两者可能一起声明焦点。两个独立编辑框同时声明焦点则表示冲突。获取[父节点](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomationtreewalker-getparentelement)的结果可能随界面更新改变。任何不可核验的路径都保留为未知。控件身份仅在本次观测范围内比较，不能凭[运行时标识相同](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomation-compareelements)确认账号用途。

密码区另做判断。查询布尔属性要[区分提供程序未支持和属性返回假](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomationelement-getcurrentpropertyvalueex)。一个节点即使声明支持值模式，也不能从这个属性推出它接收密码。程序不查询输入值。

[本地离线验收](../qqlab/README.md)使用自建窗口和虚构账号。共享只读判断可在两种场景下比较结果。模拟选择及验证代码只在实验程序内存在，不作为真实窗口中的写入方式。

[P0.5 复测](../readonly/VERIFICATION.md#p05-真实-qq-焦点结构实测)中，13 次账号区样本均有根窗口和标准编辑框共同声明焦点，仍有属性未知。14 次密码区样本都只有一个组控件报告焦点，组控件没有明确的密码保护标记。两组都能看到一个普通编辑框。若按可见编辑框数量决定填充目标，点密码区时就可能选中未获焦的普通框。因此 QQ 暂不自动弹出候选，也不写入。

正式版若仍无法从公开属性识别密码框，将降为用户主动唤起的面板。允许查看或重新选择目标，密码写入保持禁用。手动绑定 QQ 只能缩小账号候选范围。诊断程序不连接密码库，也不展示候选或复制密码。

#### 组控件的两条补充检查

**先找组内有无公开的密码字段。** [UIA 原始视图](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-treeoverview)反映提供程序公开的元素结构。检查从本次核实的聚焦组开始，只统计它自己的子树。一个未获焦的密码框能证明该组内存在受保护的字段，无法证明用户点到了它。如果组中没有可访问子节点，结论仅限于本次读取。组外的编辑框不参与匹配。

**再核对系统的键盘焦点。** 对已验证的前台窗口调用 [GetGUIThreadInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getguithreadinfo)，只传入其确定的非零线程号。只使用 [hwndFocus](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-guithreadinfo) 核对所属窗口和控件类别。窗口在切换期间可能返回无效句柄，须复核。仅对来源一致、可见的单行标准 EDIT 检查 [ES_PASSWORD](https://learn.microsoft.com/en-us/windows/win32/controls/edit-control-styles)。它说明该控件使用密码显示样式，无法证明页面来源或账号配对。其他窗口类别的相同样式位没有此含义。

| 现场证据 | 可以得出的结论 |
| --- | --- |
| 组内有一个可见且明确标记的密码编辑框，只有组本身声明焦点 | 有候选字段，焦点归属未确认 |
| 组内多个字段、隐藏项、非编辑控件上的保护位或检查不完整 | 记录相应类别，不择一猜测 |
| 同一窗口内的原生焦点是带密码样式的标准单行编辑框 | 取得一条独立的样式线索，仍需证明它与当前交互和表单的关系 |
| 只有组或宿主窗口，缺少可验证的保护标记 | 无法确认密码目标，保持禁用 |

两条检查都不采集文本、键盘输入、坐标、截图或控件名称，也不能触发写入。窗口标题、画面位置、输入框顺序和用户绑定都无法替代字段证据。

#### QQ 组内检查不完整时

现场曾出现[非根祖先可见性未知](../readonly/VERIFICATION.md#p06-真实-qq-密码区的失败位置)。同一窗口可以有已经核实的可见子控件，也可能存在未提供可见性属性的上层容器。此时完整检查仍按未完成处理。局部诊断以同源、同根、唯一并明确可见的聚焦组为界。只有父链身份完整且唯一缺项是非根祖先的可见性，才在组内核对有限的公开属性。它不推断上层的可见性，也不把局部观察结果视为整组已验证。

原生核验同时区分系统直接报告的前台窗口和通过 [GA_ROOT](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getancestor) 得到的顶层窗口。若两者不一致，核验失败与同根子窗口要分别记录。仅在同一已核验进程实例、相同线程、相同根以及前后稳定时保留额外类别。两者不一致时原有未确认结果保持不变。

[QQ 9.9.37.54395 最终复测](../readonly/VERIFICATION.md#p06-真实-qq-密码区最终复测)的 12 个样本一致。聚焦组的子项和孙项也是组，三者均未见保护标记，原生焦点未通过归属复核。此结构仅用于防止误填，不能成为以后识别密码框的固定特征。若后续版本公开可核验的密码编辑控件，仍须复验真实焦点与该控件的对应关系。

#### QQ 同窗焦点往返的判读方法

用户知道自己点的是账号还是密码。程序能观察的是哪个节点声明焦点。要把两者关联起来，先看用户确认过的 QQ 9.9.37.54395 登录页记录。

| 已知操作 | 本机可重复观察的现象 | 程序能报告什么 |
| --- | --- | --- |
| 点账号区 | 一个可见文档、一个普通编辑框，根与编辑框同时报告焦点 | 普通编辑框聚焦，根也有焦点声明。不确认账号用途 |
| 点密码区 | 可见普通编辑框仍在，但没有焦点。只有一个未见保护标记的组声明焦点 | 分组聚焦。禁止向那个普通编辑框转发密码 |
| 在自建窗口的普通选项组与普通框之间切换 | 也能得到编辑框与组交替聚焦的序列 | 不能根据往返次数或用户习惯将组识别成密码字段 |

**为什么多采几次解决不了问题。** [Group](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-supportgroupcontroltype) 用于划分控件层次，也可以获得键盘焦点。[文本和编辑模式的可用性](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-control-pattern-availability-propids)说明提供程序公开了哪些接口。[旧式角色](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-control-pattern-propids)说明控件的类别。这些属性都不能代替[密码编辑框的 IsPassword 标记](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-supporteditcontroltype)。缺少肯定标记时，即使用户每次都点到同一组，也不能证明这个组接收密码。

**同一性只在本次观察中成立。** [Windows 运行时标识](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomationelement-getruntimeid)可能复用，只能在已核验的短时会话中作不透明比较。不能把某一个标识长期保存为 QQ 密码框规则。应用绑定可缩小账号列表范围，不能授权向组、未聚焦的编辑框或未知目标写入。

**何时需要新的实测。** 同版本中增加点击次数无法区分已有反例。能改变决策的证据包括 QQ 开始公开有保护标记且直接获焦的可编辑控件，或提供可核验字段用途和归属的受支持接口。在此之前保留只读诊断和[模拟窗口复测](../qqlab/README.md)。旧记录分轮统计，不推断跨轮控件身份。

#### P0.9 四层解耦模型与 L4 受保护降级

为避免“应用已核验”“聚焦组存在输入线索”与“允许自动写入密码”混为一谈，策略层按四个独立阶段逐级求值：

| 层级 | 判定内容 | 失败关闭边界 |
| --- | --- | --- |
| Layer 1 · 应用上下文与版本规则 | 核验前台归属、签名身份及版本化适配规则（QQ 规则 `qq-nt-p0.9-r2` 精确绑定 `9.9.37.54395`，`AllowReparentedNativeEditProof=true`、`WriteCapabilityVerified=false`） | 未核验、后台或未知版本（`0.0.0.0`/空）直接 `Deny`；已核验但版本漂移记 `VerifiedVersionDrift`，强制降级且禁止自动填充 |
| Layer 2 · 目标形态 | 区分 `StandardEdit`、`ProtectedPasswordEdit`、`FocusedGroupWithCaretSignal`、`FocusedGroupWithoutCaret`、`Conflict` 与 `Unknown` | 焦点冲突直接 `Deny`；光标线索仅用于区分聚焦组状态，不提供密码语义 |
| Layer 3 · 密码硬证据 | 支持三类硬证据：标准 UIA `IsPassword=true` 单焦点可见 `Edit`、`Active==Root` 下单行 Win32 `EDIT(ES_PASSWORD)`，以及版本绑定的 L2 重挂原生密码编辑框 5 重硬证据（`ConfirmedReparentedNativePasswordEdit`，须同时满足原生拓扑与非截断子窗枚举、`WS_CHILD=0`/`WS_POPUP=0`/`GAParent==Root`/`FocusRel==EqualsActive`、唯一可见启用非只读重挂 `Edit(ES_PASSWORD)` 且 `FocusEnumeratedAsChildOfRoot==true` 且 `OtherPidChildHwnds==0`、绑定焦点 HWND 的闪烁非空 Caret，以及 MSAA 可见 Caret 与 `Text+Protected+Focused+!ReadOnly`） | 聚焦 `Group`（包括缺失 `IsOffscreen` 时的聚焦组）即便叠加 Caret、MSAA、Legacy、IME 或深层未聚焦密码框，缺少上述 5 重原生重挂硬证据中任一项即退回 `Unproven`，永不误升 |
| Layer 4 · 动作授权与安全降级 | 区分 L1 `AllowStandardAutofill` 与 L2 `AllowL2RuleAutofill`；其中 `ConfirmedReparentedNativePasswordEdit` 仅当规则显式标记 `WriteCapabilityVerified == true` 时才允许 `AllowL2RuleAutofill` | 当前 QQ `9.9.37.54395`（`WriteCapabilityVerified == false`）即使 Layer 3 证明成立，Layer 4 仍强制降级为 `DegradeToL4ProtectedAssist`；版本漂移或无硬证据同样降级，严禁自动填写 |

**L4 受保护剪贴板辅助边界。** 降级到 `DegradeToL4ProtectedAssist` 时，系统仅按第一层已核验产品过滤并展示脱敏候选（别名与掩码账号，不含密钥）。只有用户明确触发单次受保护复制，才通过 `Win32ProtectedClipboardSink` 在同一 `OpenClipboard` 会话内先写入 `ExcludeClipboardContentFromMonitorProcessing = DWORD(0)` 与 `CanIncludeInClipboardHistory = DWORD(0)`，再写入 `CF_UNICODETEXT`；任一步骤失败在 `CloseClipboard` 前立即执行 `EmptyClipboard`，避免残留未标记明文。复制后记录 `GetClipboardSequenceNumber()`，自动清理前必须核对序列号未变，若用户之后另行复制内容则跳过清理。L4 严禁自动 `Ctrl+V`、严禁 `SendInput` 或任何后台写入。

### Electron 三层对照的判读方法

[Electron 45.8.2](https://releases.electronjs.org/release/v45.8.2) 使用 Chromium 156.0.8078.159。实验对照自有离线表单的三个观察面，Windows 端另起进程。真实 QQ 只参加最后一列的只读观察。

| 本地 HTML 与 DOM | Chromium 无障碍树（AX） | Windows UI Automation |
| --- | --- | --- |
| 目标是什么元素，是否为原生密码框，谁实际获得焦点，字段是否隐藏 | 用 [Electron 内置接口](https://www.electronjs.org/docs/latest/api/debugger)观察同一元素在树中是否出现、角色、是否可编辑和焦点，区分忽略与没有返回 | 独立核对焦点所在类型、可见编辑框和 [IsPassword](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-automation-element-propids)，保留属性缺失与明确未设置的区别 |

标准 HTML 密码输入的 [Windows 映射](https://www.w3.org/TR/html-aam-1.0/#el-input-password)是编辑控件及密码保护属性。在这版 Chromium 中，[Blink 构造无障碍节点时](https://github.com/chromium/chromium/blob/156.0.8078.159/third_party/blink/renderer/modules/accessibility/ax_object.cc#L2207-L2208)会为密码字段设置内部保护状态，[Windows 平台适配代码](https://github.com/chromium/chromium/blob/156.0.8078.159/ui/accessibility/platform/ax_platform_node_win.cc#L5155-L5158)依据该状态公开密码标记。这是对照依据，不能代替本机观测。

[该版本的调试协议](https://github.com/chromium/chromium/blob/156.0.8078.159/third_party/blink/public/devtools_protocol/domains/Accessibility.pdl#L108-L168)没有一般性的独立密码保护属性。调试视图仅显示文本框时，不能断言 Chromium 内部已失去密码信息。判断须分开看字段是否存在、字段是否参与无障碍树、焦点是否在该字段以及系统有没有公开密码标记。

若一个容器和普通非密码区域产生相同的外部特征，基于这些特征的规则就无法可靠区分它们。即使本地场景复现了 QQ 的公开焦点结构，也不能据此外推 QQ 的网页结构、使用的控件技术或密码语义发生变化的具体环节。

#### 已验证的差异

在[本地 11 项对照](../layers/README.md#逐场景记录)里，标准密码输入框和普通文本框在 AX 里同为可编辑文本框。Windows 对前者报告了密码保护，对后者没有。用两层容器包裹标准密码框没有改变这一结果。将焦点移到容器时，即便密码框仍在窗口内可见，保护标记也不会跟随焦点转移。

| 可见的非根焦点和窗口信息 | 本地原因 | 外部客户端能否区分 |
| --- | --- | --- |
| Edit，保护标记为真 | 标准密码框直接聚焦，或嵌套密码框直接聚焦 | 能确认保护属性，仍须独立核实登录意图及目标 |
| Group，窗口还有一个受保护的编辑框 | 密码框可见但未聚焦，可能在组内或组外 | 可证实字段存在，不能把这次组焦点归给它 |
| Group，窗口只见一个普通编辑框，两层内仅有组 | 普通选项区、自定义分组或页面中的另一密码字段被明确隐藏 | 用本次元数据无法区分这三个原因 |

[P0.6 的 QQ 记录](../readonly/VERIFICATION.md#p06-真实-qq-密码区最终复测)和[本地实验后的独立复测](../readonly/VERIFICATION.md#p07-真实-qq-与本地-electron-对照)与第三行的部分观测相符。QQ 只报告了一个组焦点，本地还报告了根节点焦点。两者没有逐节点匹配，也没有共用底层实现的证据。

## 生态与复用

- [NativeWarden 架构](https://github.com/hronro/nativewarden/blob/master/docs/architecture.md) 将 Rust 核心与 C ABI 拆开。[上游授权](https://github.com/hronro/nativewarden#license) 为 GPL-3.0-or-later。若引入相应代码，建议 KagiMio 同步使用兼容的开源许可，保留版权、许可、修改说明及对应源代码。正式确定许可前核对本地包、资源和传递依赖。禁止沿用原应用的数据目录、凭据标识或浏览器宿主注册名。
- [Bitwarden API](https://bitwarden.com/help/bitwarden-apis/) 中组织管理接口不覆盖个人库同步，Vault Management API 依赖本地 CLI 服务。优先验证已有客户端协议适配层，避免额外常驻 CLI 服务。内部 [Password Manager SDK](https://github.com/bitwarden/sdk-internal) 接口可能随时变化，锁定版本、验证固定样本并隔离变更。检查[客户端许可](https://github.com/bitwarden/clients/blob/main/LICENSE.txt)和 [SDK 许可](https://github.com/bitwarden/sdk-internal/blob/main/LICENSE)，逐目录排除限制性代码。
- [Vaultwarden](https://github.com/dani-garcia/vaultwarden) 独立实现兼容 API。建立官方云、官方自托管、Vaultwarden 三组测试，每组覆盖区域与自定义地址、证书失败、双因素和设备验证、令牌过期、全量与增量同步、撤权、冲突及离线重连。遇到不支持的登录挑战停止并说明，禁止绕过。客户端免费，服务端权限和订阅约束依旧有效。
- 先只读、后写入。多账号按服务端与用户 ID 分区，缓存只存必要密文和元数据。退出清理本地授权。组织撤权时清理相关索引及授权。离线期间可能无法及时获知撤权，需单独定义离线时限与组织策略。

## 密钥与认证

**强度目标按用途确定。** [NIST 仍列出 SHA-256](https://csrc.nist.gov/projects/cryptographic-algorithm-validation-program/secure-hashing)。没有可靠依据把“AI 已攻破 SHA-256”当作设计前提。单次快速哈希不适合作为主密码派生方案，改成单次 SHA-512 也没有解决成本问题。[OWASP 的口令存储建议](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) 和 [Bitwarden 的派生说明](https://bitwarden.com/help/kdf-algorithms/) 支持按用途区分算法。

- 兼容库使用经过审查的实现和服务端指定参数，覆盖 Argon2id 与 PBKDF2-HMAC-SHA256。验证参数单位、范围与内存预算，缺失或不可接受时明确失败，禁止静默改写参数。新建且协议允许时优先 Argon2id。更改已有账户 KDF 需用户主动操作并评估其他设备兼容性。随机密码生成使用系统安全随机源。
- 禁止将主密码、密钥、TOTP 种子、令牌、输入内容或完整账号写入日志、崩溃上报和诊断包。无遥测。必要诊断仅在用户主动开启时本地记录错误类别、版本与耗时。超时、锁屏、切换用户及休眠均撤销授权。
- [Windows Hello](https://learn.microsoft.com/en-us/windows/apps/develop/security/windows-hello) 可使用 PIN、指纹或人脸，设备可能采用软件保护。[UserConsentVerifier](https://learn.microsoft.com/en-us/uwp/api/windows.security.credentials.ui.userconsentverifier) 返回用户验证结果，[DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) 的用户范围也不能单独保证每次取密钥都有人在场。上线前要求实测系统保护的密钥操作、取消、设备重置、无硬件时的降级和恢复。未达标准时只开放主密码。
- 系统解锁可选自动发起一次新的设备验证。默认仍锁库，不复用旧会话，不在验证完成后直接执行锁屏前的填充。Passkey 的注册、来源验证、用户在场和签名走专用平台接口，与普通文本填充隔离。

## 浏览器

优先 Edge 和 Chrome 的 Manifest V3，再适配 Firefox。内容脚本识别登录、注册与更新表单，扩展后台按[不可信消息](https://developer.chrome.com/docs/extensions/develop/concepts/messaging)处理。用浏览器给出的标签页、文档、框架、源和明确用户操作绑定请求，拒绝不明来源、跨源子框架与导航后的旧请求。新建或更新凭据需独立确认。

[Chrome](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging) 和 [Edge](https://learn.microsoft.com/en-us/microsoft-edge/extensions/developer-guide/native-messaging) 限制宿主允许的扩展来源，[Firefox](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/Native_messaging) 使用扩展 ID。宿主与桌面进程间另做对端验证、长度限制和单次授权。共享锁定状态，按需返回获准字段或当前动态码，禁止传整库、主密钥、会话令牌和 TOTP 种子。

## 放行标准

| 验证 | 后续版本通过条件 |
| --- | --- |
| 安全 | 对同名伪窗、失焦、重绘、只读、未知字段、过期选择、权限撤销、锁屏和已退出进程逐项做负例。任一错误目标收到字段即停止发布 |
| 实机 | 按应用版本记录 OS、工具包、屏幕缩放、字段角色、候选位置、是否抢焦点、分字段结果、失败原因及支持等级，不记录账号或输入内容 |
| 性能 | 在固定硬件上分别测冷启动、后台空闲 CPU 与私有工作集、焦点到首帧和选择到写入的 p50 / p95。首轮建议热态候选 p95 在 150 ms 内，空闲无持续扫描。该值为评测目标，尚无正式版实测 |
| 体验 | 默认简中，英文无截断，鼠标一次选择可填，键盘可主动调出面板。隐藏所有角色后布局回收，操作数不变。无广告、遥测或付费解锁 |
