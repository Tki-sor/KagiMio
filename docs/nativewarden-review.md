# NativeWarden 中文源码包复用审查

**建议在 P1 的隔离分支验证 Rust 登录、只读同步和解锁逻辑。** 保留现有客户端与用户数据。主界面按 KagiMio 的 Avalonia 方案开发，Windows 浮窗沿用 P0 验证过的交互契约。手动指定 Argon2id 参数的逻辑只保留为回归场景，暂不接入默认登录。

## 审查范围

只读检查 `NativeWarden-zh-CN-source.zip` 的 483 个归档条目及选定源码，没有解压、构建、执行或连接服务器。整包 SHA-256 校验值为 `E2826DF2483ED958ADC54D40ED6836C877CB1174BA0DAE1483B0B51C0C083840`。此值用于复核包内容，不能证明来源。

包根 `UPSTREAM.txt` 指向 [hronro/nativewarden 的提交 ee1caa21dc20](https://github.com/hronro/nativewarden/commit/ee1caa21dc209413f63575536a36502d038e190a)。GitHub 已确认该提交存在。[对应源码树](https://github.com/hronro/nativewarden/tree/ee1caa21dc209413f63575536a36502d038e190a) 的官方压缩包下载超时，未完成逐文件校验，不能确认本地代码与该提交的实际差异。

随包 `NativeWarden-zh-CN.patch` 的文件头列出 30 个不同路径，在包内均能找到，涉及 `nw-core` 9 项、`nw-ffi` 与 C 头文件 4 项、Windows 15 项、文档 2 项。此统计只反映补丁声明的范围。以下描述本地源码行为，其余路径均相对包内 `nativewarden/`。

## 复用边界

| 范围 | 源码证据与建议 |
| --- | --- |
| 版本与授权 | `core/Cargo.toml` 标明工作区版本 0.1.4、Rust 2024、GPL-3.0-or-later。`LICENSE` 收录 GPLv3 正文，`README.md` 允许后续版本。若整合并分发衍生程序，建议采用兼容的 GPL 许可，保留版权与许可、修改说明，提供对应源码和构建材料。逐项核查第三方依赖、图标和品牌授权。 |
| 核心与依赖 | `core/crates/` 中 `nw-core` 管理 API、会话和存储，`nw-crypto` 封装密码学库，另有 `nw-agent`、`nw-ffi`、`nw-testkit`。主工作区 `core/Cargo.lock` 中未发现 `bitwarden-*` 包。独立的 `core/reference/Cargo.toml` 固定 `bitwarden-crypto = 4.0.0` 用于测试对照，不应当作生产 SDK 依赖。 |
| C ABI | `core/crates/nw-ffi/Cargo.toml` 仅产出静态库。`core/include/nativewarden.h` 提供登录、参数查询、解锁、同步和快照接口。Avalonia 若采用 P/Invoke，需另做精简动态库，验证缓冲区寿命、释放、线程和锁库撤销。避免将整库明文、令牌传给视图层。 |
| Windows | `windows/NativeWarden/AutoType.cpp` 含 `SendInput`，不移植到字段级填充通路。`Hello.cpp` 使用 KeyCredential 和用户确认接口，仍须逐机验证密钥保护、取消与失效处理。新程序使用独立应用标识、缓存、设备凭据和浏览器通信端点。 |
| 简体中文 | `windows/NativeWarden/NativeWarden.vcxproj` 默认简中，列入简中资源。同目录 `Strings/{en-US,zh-CN}/Resources.resw` 各有 469 个不同资源名，两组一致。`Words.cpp` 使用资源加载器，`ProblemText.h` 包含错误翻译及原文回退。可提取双语词表，补测未知错误脱敏、格式占位符和语言切换。键名相同不能证明译文完整或其他平台已汉化。 |

## 登录兼容性

下列源码路径相对 `core/crates/nw-core/src/`。

1. `api.rs:270–292, 637–738` 优先请求密码专用预登录接口，仅遇 404 或 405 转入旧接口。兼容嵌套和扁平字段，拒绝不完整的嵌套参数。有效的显式盐按规则使用，缺省使用规范化邮箱。Argon2id 需要内存与并行参数。客户端版本头写死在 `api.rs:18–25`，须按目标服务版本验证。
2. `session/login.rs:33–75, 120–135` 的人工确认仅限默认美国区及特定回环测试地址。只有旧格式、无显式盐且返回 PBKDF2 600,000 次时，才允许按确认值切换至 Argon2id 6 次、32 MiB、并行 4。若服务端原本就返回这组 Argon2id 参数则保持原值。其他不符响应会中止，登录失败不会再试第二套参数。Windows 入口见 `windows/NativeWarden/LoginPage.xaml.cpp`。这项例外不能推广为其他账号或自托管服务器的默认策略。
3. `session/login.rs:178–185` 对嵌套或人工确认流程保留所用参数，旧流程可采用令牌响应中的 KDF。`store.rs` 和 `session/unlock.rs` 处理非默认盐与再次解锁。应特别测试预登录和令牌参数冲突、重启后离线解锁、二次验证和重新输入主密码。
4. `core/crates/nw-crypto/src/kdf.rs:32–126` 检查参数上下限并把 MiB 转为 KiB 后调用 Argon2 库。继续按账户协议派生密钥，异常响应停止。额外验证低内存设备的资源消耗和失败行为。

## P1 前的验证顺序

1. 在独立副本核对上游提交、补丁与实际源码，锁定依赖并审查许可证。隔离应用数据与密钥命名空间，关闭自动更新、图标请求和其他无关网络访问。
2. 用虚构数据运行上述 `api.rs`、`session/login.rs`、`session/unlock.rs` 内单测及 `core/crates/nw-ffi/tests/` 接口测试。另跑 `nw-crypto/tests/against_bitwarden.rs` 的官方实现对照和 `nw-core/tests/live.rs` 的临时 Vaultwarden 集成测试。后两组默认跳过，源码存在无法证明测试已通过。
3. 在独立测试账号分别验证官方及自托管 Bitwarden、Vaultwarden 的登录、`session/sync.rs` 只读同步、组织权限与锁库。未经验证的条目格式和组织写入保持禁用。此次未验证这些服务器的实际兼容性，也未复现原有构建。
