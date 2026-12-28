# QQ 类输入控件离线验收

在 Windows 下，从仓库根目录运行以下命令。需要系统自带的 .NET Framework 4.x 编译器与 WPF。测试无需联网、真实账号、QQ 客户端或人工点击。

```powershell
.\TestQQLab.cmd
```

程序在桌面右下方短暂显示一个空白表单，完成后自动关闭。窗口设置为不激活并忽略鼠标激活。若出现真实激活，测试将停止使用该表单。成功退出码为 0，测试或构建失败为 1。入口不接受附加参数，指定其他目标返回 2。输出中的 `marked` 是报告焦点的节点中带 UIA 密码标记的数量，`passwordFields` 是整个表单的可见密码字段数量。

## 测量范围

- **真实 UIA 读取**。独立的 [构建脚本](Build.cmd) 把 [测试程序](Lab.cs)、[本地表单](Fixture.cs)、[组内场景](GroupCases.cs)、[往返场景](PairCases.cs) 与 `readonly` 下的 `NativeMetadata.cs`、`GroupEvidence.cs`、`LocalGroup.cs`、`FocusShape.cs`、`FocusPolicy.cs`、`Policy.cs`、`PairReader.cs` 和 `PairPolicy.cs` 编译为 `bin\qqlab\QQLab.exe`。单独的 MTA 线程调用共享读取器，在本进程真实 WPF 窗口中读取控件类型、焦点、保护标记及原生父子关系。只接受当前进程和创建时的窗口句柄。未链接真实应用的发现器、身份验证实现或命令行入口。
- **模拟焦点**。空白对照使用标准 WPF 控件。其余场景通过本地 AutomationPeer 报告预设焦点，以便同一窗口稳定复现父子同焦及同级冲突。文档场景将容器报告成 Document，带标记按钮场景让按钮额外声明密码属性。测试不改变系统键盘焦点，未验证用户在 QQ 中实际点击的行为。
- **模拟选择与写入**。只有符合本实验要求的双框表单才进入选择流程。模拟选择绑定本次控件实例，只能使用一次。消费前再次读取控件，核对聚焦字段身份与状态。表单内部直接设置自己的 WPF 用户名和密码控件，核对两个控件的修改事件及各自是否等于本次内存虚构值，在同一 UI 调度操作内清空。该自查仅在实验端运行。共享读取器不读取输入内容，控制台无凭据。没有跨进程填充、外部窗口写入、键鼠注入、剪贴板、表单提交或真实应用观察。
- **判读**。通过只能说明本机可按这些可控的元数据组合做出相应判断。任何真实 QQ 窗口的登录语义、密码保护和写入能力都需要另行验证。无论读到什么分类，都不会使真实应用观察程序具备填充能力。

## 实测记录

2026-12-24，Windows x64。首次联测 11/11 通过。增加同级容器与文档宿主后 13/13 通过，随后把文档场景改成仅一个普通编辑框并增加模拟库取用计数，仍为 13/13，退出码 0。命令及生成程序分别附加 `--pid 1` 和 `--window 1` 均在启动表单前返回 2。

**首批 13 项复测**在本地时间 21:00:53 至 21:00:55 进行。共享判定代码更新后，从项目根目录执行 `.\TestQQLab.cmd` 重新编译并运行，退出码 0。控制台输出节选如下。

```text
  HostOnly focus=Document nodes=1 edits=0 marked=0
  ordinary=1 passwordFields=0 selected=0 releases=0 writes=0
PASS unmarked document host
…
RESULT 13/13 pairedWrites=2 releases=2
```

| 场景 | 实际结果 |
| --- | --- |
| 标准普通框和密码框，均未聚焦 | 存在候选字段组合，焦点为 Absent，无授权 |
| 普通编辑框或密码框与祖先 Group 同焦，共两项 | 祖先链成立，均为 AncestorEdit。原判定仍是 Ambiguous |
| 两个编辑框同焦 | Conflict |
| 编辑框与同级按钮、编辑框与同级 Group 同焦，共两项 | 均为 Conflict，同级 Group 未被当成祖先 |
| 仅 Document 宿主报告焦点，另有一个普通编辑框 | HostOnly，普通字段 1、密码字段 0，无选择、无模拟库取用、无写入 |
| 仅按钮聚焦，或仅带密码标记的按钮聚焦，共两项 | 均为 HostOnly，分别是 NonField 和 MarkedNonEdit |
| 两个无标记编辑框，或双框中只有普通编辑框聚焦，共两项 | 均为 SingleEdit 与 UnmarkedEdit，无授权 |
| 错误账号下标及同窗控件重建 | 拒绝无效下标。原选择在重建后失效，新旧 RuntimeId 不同 |
| 标准双字段和唯一聚焦的密码框 | 两次独立选择、两次取用、两组模拟值均自查成功。每次重放均被拒绝 |

前 11 个反例分别核验共享元数据不符合本地选择条件、选择次数未增加、模拟库取用次数未增加，以及控件修改事件和写入次数均无变化。重建测试在旧表单确实建立过一次模拟选择，未释放凭据。最后一个正例独立消费两个不同账号。

## 根据两轮 QQ 观察增加的离线回归

参考[只读验证记录](../readonly/VERIFICATION.md)中的匿名分类计数。保留全部 13 项，新增两项。它们未连接真实 QQ，也不计入真实观察次数。每项均要求一个可见文档、一个可见普通编辑框、没有标准密码框。两项和账号区的独立缺失属性检查均拒绝选择，两组模拟账号都不可取用，控件修改事件和写入次数均不增加。

| 回归 | 本地窗口的实际 UIA 读取 | 独立的合成属性检查 |
| --- | --- | --- |
| 账号区 Root + Edit | 在自建 WPF 窗口中同时报告根与编辑框聚焦。WPF 给出了可见性及保护状态，读到 `AncestorEdit`，多焦点仍为 `Ambiguous` | 另建前、中、后三个稳定快照，让根的可见性、旧保护和非编辑节点能力未知，编辑框可见且无保护标记。调用同一 `FocusShape.Evaluate`，必须得到 `Unknown` |
| 密码区 Group | 文档中只有 Group 报告聚焦，编辑框未聚焦。读到 `HostOnly`、无保护标记、宿主写入能力未知。未把它解释为可写或可用于密码 | 无需补造缺失属性，WPF 读取已满足该组计数断言 |

账号区仅合成字段与聚焦节点的非内容元数据，未使用真实窗口标识。该子检查验证属性不完整时继续拒绝，并未给实际 WPF 读取结果改值。仅靠根与编辑框同焦这一结构，不能确认控件用途。

**P0.5 结果为 15/15，通过。** 本地时间 21:04:54 至 21:04:55 运行 `.\TestQQLab.cmd`，退出码 0。新增两项各输出 `documents=1 ordinary=1 passwordFields=0 selected=0 releases=0 writes=0`。整套运行以 `RESULT 15/15 pairedWrites=2 releases=2` 结束。两次取用与写入均来自原有正例。

## P0.6 组内与组外控件

保留前 15 项。新增 10 个独立 WPF 场景，每次只有一个 `Group` 报告焦点。自有表单的可见文档中始终有一个组外普通编辑框。读取器通过实际 UIA 原始视图，分别检查组内成员与组外同级控件。下面的“密码标记”只统计组内可见节点，按钮带标记也在此列。

| 场景 | 可见组内编辑框 | 组内密码标记 | 实测分类与检查 |
| --- | ---: | ---: | --- |
| 未聚焦密码框 | 1 | 1 | `ProtectedEdit`，组内聚焦数为 0 |
| 内层组里的未聚焦密码框 | 1 | 1 | `ProtectedEdit`，确认嵌套关系，聚焦仍只在外层组 |
| 同级密码框 | 0 | 0 | `Empty`，两个组外同级编辑框，其中一个是密码框 |
| 两个密码框 | 2 | 2 | `Multiple` |
| 普通框与密码框 | 2 | 1 | `Multiple` |
| 隐藏的密码框 | 0 | 0 | `NoCandidate`，实测 4 个原始节点全部隐藏 |
| 普通编辑框 | 1 | 0 | `Unmarked` |
| 空组 | 0 | 0 | `Empty`，仅一个组外普通编辑框 |
| 声明密码属性的按钮 | 0 | 1 | `NonEdit`，无可用密码编辑框 |
| 超过 64 节点上限 | 未完成 | 未完成 | 自建 65 个真实按钮，`Incomplete`，不使用部分计数作结论 |

每项都先检查组的焦点与可见性、编辑框角色和保护属性，再断言两组模拟选择均被拒绝。组里的文本控件也有独立修改事件计数。选择次数、模拟库取用次数、控件修改事件与配对写入次数均不增加。即使能看见唯一受保护字段，也不把组的焦点转给该字段。

2026-12-24 首轮联调的 24 项通过 18 项。6 项对节点数量的初始预期与实际 WPF 模板不符。该机一个标准可见编辑框还公开了一个可见非编辑节点和两个隐藏节点。测试改为分别核验准确的编辑框数量、密码标记数、组外归属及可见、未聚焦、隐藏和非编辑节点之间的计数关系，并加入第 25 项超限测试。21:11:22 至 21:11:28 通过 25 项。共享读取器收紧祖先和根窗口校验后又执行两次，均通过。

21:11:54 至 21:12:00 在项目根目录运行 `.\TestQQLab.cmd`，返回 0，最后一行为 `RESULT 25/25 pairedWrites=2 releases=2`。两次取用及配对写入仍全部来自标准双框正例。本命令没有采集真实 QQ 窗口，也未验证原生 Win32 键盘焦点。

### 组内读取失败原因复测

2026-12-24 本地时间 21:17:01 至 21:17:07，更新共享读取器后重跑 `.\TestQQLab.cmd`。**25/25 通过，退出码 0**，仍为两次模拟库取用和两次配对写入。保持原场景数，补充了以下断言。

- 65 个自有按钮超过 64 个节点上限。三次快照均在后代遍历阶段停止，结果为 `Incomplete`，`issue=NodeLimit failed=3 mixed=False`，阶段为 `Descendants`。未把部分遍历计作空组。
- 其余九个组场景均返回 `issue=None failed=0 mixed=False`。两种实际空组为 `Empty`，仅有隐藏成员时为 `NoCandidate`。

这里验证的是自建组超限和读取成功之间的差别，不能据此推断真实 QQ 的组内检查失败原因。

### 非根祖先可见性未知时的有限读取

本地构建单独定义 `LOCAL_GROUP_TEST`。实验在已核验的自有 WPF 组与原生祖先之间插入一层可见性未知的**合成祖先元数据**，以触发诊断分支。实际窗口、组、子控件和 UIA 读取均来自本地表单。真实观察程序不编译此测试入口。

复用 10 个组场景，在每次读取中都要求完整组判定保持 `Incomplete`，原因为 `UnknownVisibility`。局部统计最多覆盖两层和 16 个节点，不向子节点转移焦点。实测 7 组返回稳定局部统计，两种空组没有首个子节点，跳过局部读取。65 个按钮的超限组局部结果无效且统计清零。隐藏控件被跳过，带标记的按钮仍归为按钮。新增断言均在原有场景内执行。

另外在三个场景中临时隐藏**自建表单的组外普通框**，观察唯一可见编辑框与局部节点的身份匹配，完成后恢复原样。直接子密码框、孙级密码框及直接子普通框分别返回 `EditDepth=1、2、1`。保留组外普通框时，因存在多个可见编辑框，三者均返回 0。每次局部检查前后，模拟选择、取用、写入及修改事件计数均不增加。

2026-12-24 本地时间 21:23:27 至 21:23:35，局部统计首次联测通过。补充唯一编辑框的三个子检查后，21:24:24 至 21:24:33 再次从根目录执行 `.\TestQQLab.cmd`。**25/25 通过，退出码 0**，`pairedWrites=2 releases=2`。新增检查未操作任何真实应用。

## P0.8 同一文档内的重复焦点状态

**稳定往返不能证明第二个位置是密码框。** 同一控件重复报告焦点时，普通选项组、无标记模拟密码区、包含隐藏密码框的组，都给出 `Edit → Group → Edit → Group`。只有可见标准密码框给出了 `Edit → Password → Edit → Password`。

每个场景保留真实 WPF 控件。由自定义 AutomationPeer 切换本地焦点报告位，普通编辑框与根同时报告焦点，第二个位置单独报告焦点。每个位置连续调用 [PairReader.Read](../readonly/PairReader.cs) 两次，每次从自有窗口读取三份 UIA 快照，再交给 [PairPolicy](../readonly/PairPolicy.cs) 比较。控件身份只在内存中核对。这里使用当前进程存活与本地窗口检查，未测试对外部进程的前台、签名或身份验证，也未调用任何系统切焦方法。

| 本地第二个位置 | UIA 实测 | 断言 |
| --- | --- | --- |
| 空白普通选项组 | Group，可聚焦，无 UIA 或旧式保护标记 | 可重复，未被归入 Password |
| 空白模拟密码区 | Group，与普通选项组的唯一区别是本地显示标签 | 读取器未读取标签，两组公开属性逐项相同 |
| 含隐藏 PasswordBox 的模拟组 | 可见焦点及能力与普通选项组相同。额外的组内检查检测到 1 个隐藏字段，共 4 个隐藏原始节点 | 没有可见密码框，组内判定为 NoCandidate，拒绝选择 |
| 与普通编辑框同时可见的标准 PasswordBox | Password，可聚焦，UIA 与旧式保护标记均为真 | 普通框和密码框身份始终保持，独立记录为 Password |

两类空组及隐藏子控件组的 Value、Text 和 TextEdit 模式能力均为未知。标准密码框的 Value 和 Text 模式可用，TextEdit 未知。只查模式支持情况，未读取值或文本。跨场景等价断言比较角色、启用、焦点、可见性、保护、模式可用性及只读状态等属性，保留未知值，不比较不同场景的运行时标识。

另外四项通过同一读取器测试断链。编辑框与组同时报告焦点得到 `Conflict`，没有节点报告焦点得到 `Unknown`。两者均清空之前进度。同一窗口重建文档、编辑框和组后，旧进度也不能拼接。保持原文档和编辑框，只将第二次访问换成另一个同属性组时，新组只计一步。第九项检查整个观察期间的选择、模拟库取用、写入和修改事件计数都没有增加。原有两次模拟写入仅来自独立的标准双框自查。

2026-12-24 本地时间 22:08:23 至 22:08:36，首轮运行通过 32 项。补充同文档换组及组内隐藏密码框后，22:09:53 至 22:10:10 通过 34 项。共享策略明确要求普通编辑框的保护标记为假后，22:10:28 至 22:10:44 从根目录重新执行 `.\TestQQLab.cmd`，**34/34 通过，退出码 0**。最终输出为 `RESULT 34/34 pairedWrites=2 releases=2`。此轮仅验证自建表单。

## P0.9 多通道证据与 L4 受保护降级

保留全部 34 项既有场景，新增 [ProbeCases.cs](ProbeCases.cs) 与 [ProtectedAssist.cs](ProtectedAssist.cs)（共 11 项，第 35–45 项），链接 `readonly\ProbePolicy.cs` 与 `readonly\ProbeReader.cs`（通过 `QQLAB_PROBE` 排除跨进程 `OpenProcess`/签名验证入口，保持不链接真实应用发现器与观察器）。全部测试仍不触碰系统剪贴板、不抢前台、不连接真实应用。

| 场景（第 35–45 项） | 实测结果与断言 |
| --- | --- |
| 4 级嵌套组内含未聚焦密码框 / 4 级嵌套空组 | 真实 UIA 深层遍历突破 2 层上限：含密码框 `depth=7 nodes=8 leafOnly=True groups=4 edits=1 pw=1 fw=WPF`；空组 `depth=4 nodes=4 leafOnly=True groups=4 edits=0 pw=0 fw=WPF`。两项均保持 `Layer3=Unproven`、`Layer4=DegradeToL4ProtectedAssist`、0 自动写入 |
| `IsControlElement=false` 密码框（`RawView` vs `ControlView`） | 实测 `ControlView` 漏检该非控件元素（`ctrlEdit=1 ctrlPw=0`），`RawView` 检出（`rawEdit=2 rawPw=1 rawNonCtrlEdit=1`，深层遍历 `walkNonCtrl=2 walkPw=1`）。外层 `Group` 聚焦时仍保持 `Layer3=Unproven`，0 自动写入 |
| 普通搜索框 / 普通选项组 / 聚焦组叠加全量弱信号 | 分别归类为 `StandardEdit`、`FocusedGroupWithoutCaret` 与 `FocusedGroupWithCaretSignal`。即使同时叠加 Caret、MSAA 受保护、Legacy 受保护、IME 关闭与深层未聚焦密码框，仍不升级为 `AllowStandardAutofill` |
| QQ 版本化规则匹配、版本漂移与未知版本 | 在真实 UIA 密码框硬证据下：`9.9.37.54395` 为 `VerifiedMatched/AllowStandardAutofill`；`9.9.38.10000` 为 `VerifiedVersionDrift/DegradeToL4ProtectedAssist`（拒绝自动填写）；`0.0.0.0` 为 `Unverified/Deny` |
| `L4AssistSession` 候选隔离、受保护复制与 `Deny` 阻断 | 使用内存 `FakeClipboardSink` 与只读 `RegisterClipboardFormatW`（实测返回非零格式 ID，无系统剪贴板写入）：候选严格按 `Product.QQ` 过滤（排除 Steam/WeChat 且不含虚构密钥），拒绝跨应用复制，单次复制写入两项 `DWORD(0)` 排除标记并在序列号未变时清空；外部复制改变序列号后 `ClearIfUnchanged()` 保留用户新内容（`skippedClears=1`）；冲突/后台/未核验的 `Deny` 场景返回 0 候选并拒绝复制，`AutoFillWrites=0`。另编译未在测试中调用的 `Win32ProtectedClipboardSink` |
| 本地无激活 `WS_POPUP + SetParent` 重挂窗口 | `ProbeReader.ReadNativeTopology` 实测 `ActiveRootMatches=True`、`ActiveEqualsRoot=False`、`IsWin32Child=False`、`GuiThreadInfoOk=True`、`VisiblePasswordEditChildHwnds=1`；前台与活动窗口未变，策略因 `Active != Root` 拒绝认定原生密码硬证据 |
| 本地重挂 Win32 `Edit(ES_PASSWORD)`（`WS_CHILD=0`、`WS_POPUP=0`、`SetParent`） | 实测复现与 QQ `9.9.37.54395` 一致的原生拓扑（`ActiveHasWsChild=False`、`ActiveHasWsPopup=False`、`ActiveHasOwner=True`、`GaParentMatchesRoot=True`、`VisiblePasswordEditChildHwnds=1`），确认 `EnumChildWindows(root)` 准确置位 `FocusEnumeratedAsChildOfRoot=True` 且非子窗 `Edit` 保持 `False`；缺少实时前台 MSAA 或焦点时均保持 `Layer3=Unproven`、`Layer4=DegradeToL4ProtectedAssist`，桌面前台未变化、0 自动写入 |
| P0.10 同窗账号框与重挂密码框配对（第 46 项） | 在本地窗口中验证：伴生重挂密码 `Edit` 可见且根与唯一普通 `Edit` 同焦时命中 `PairedAccountEdit`（`CanShowPreviewPopup=True`，按 `WriteCapabilityVerified` 决定是否允许填充）；隐藏伴生密码 `Edit` 后立即退回 `NotLoginForm`（阻断搜索/聊天窗误弹）；聚焦普通选项组保持 `None` |

`.\TestQQLab.cmd` 现为 **46/46 通过，退出码 0**，最终输出 `RESULT 46/46 pairedWrites=2 releases=2`（两次自动配对写入仍仅来自原有标准双框正例），`QQLab.exe --pid 1` 仍返回退出码 2。另提供交互演示入口 `.\RunQQDemo.cmd`（[QQDemo.cs](QQDemo.cs)），可直观体验本地 QQ 同构登录窗上的原生紧凑浮窗弹出、L2 虚构凭据填充、L4 受保护剪贴板降级及主界面/选项组反例。
