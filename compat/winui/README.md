# WinUI 3 独立表单

仅用于虚构数据。窗口提供搜索、用户名、密码和本地长度提示。密码框关闭显示明文功能。没有预设账号、提交、文件写入、网络请求或对接填充端的接口。长度只能辅助观察写入结果，无法证明密码内容一致。

在项目根目录运行以下命令。仅启动示例时不会带出候选窗，配对验证由外部测试客户端负责。

```powershell
& .\compat\winui\Build.ps1
.\bin\compat\winui\Login.exe
# 关闭中文窗口后可单独运行英文版
.\bin\compat\winui\Login.exe --en
```

要求 Windows x64 已安装 .NET 8 及 [Windows App Runtime 1.8](https://learn.microsoft.com/windows/apps/windows-app-sdk/deploy-unpackaged-apps)。无需 Visual Studio、.NET SDK 或管理员权限。首次构建从官方 NuGet 下载固定版本包并校验 SHA-256，依赖缓存于 `bin/compat/deps/winui/`。后续可离线重建，重建前先退出本示例。脚本仅生成本地未打包的测试应用，运行时使用系统现有 WinUI 组件。
