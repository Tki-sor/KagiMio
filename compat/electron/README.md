# Electron 独立表单

在 Windows x64 的项目根目录运行以下 PowerShell 命令。第一条只准备依赖，第二条单独打开表单。自动填充测试由外部客户端启动自己的实例，测试前请先关闭手动实例。

~~~powershell
& .\compat\electron\Prepare.ps1
& .\bin\compat\electron\dist\electron.exe (Resolve-Path .\compat\electron\main.js).Path
~~~

在最后添加 `--en` 可切换为英语。脚本从 [Electron 45.8.2 官方发行版](https://github.com/electron/electron/releases/tag/v45.8.2) 取得 Windows x64 ZIP，按[发行校验表](https://github.com/electron/electron/releases/download/v45.8.2/SHASUMS256.txt)中的固定 SHA-256 校验后解压。该电子发行包中的 electron.exe 没有 Authenticode 签名。只把源码纳入版本控制，重新分发二进制前请保留发行包的许可及第三方声明。

依赖与运行配置在 `bin/compat/electron/`。窗口只加载随附的本地 HTML，页面使用内存会话、浏览器标准输入框和标签，未开启调试口、Node 集成或强制辅助功能。Electron 可能使用多个进程，自动化程序需要通过实际窗口和控件确认归属，不能只靠可执行文件名。

只输入虚构数据。表单没有提交动作，密码框下方的长度只供观察，不能证明内容逐字正确。
