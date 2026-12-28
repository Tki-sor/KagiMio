# Qt Widgets 独立表单

在 Windows x64 的项目根目录运行以下 PowerShell 命令。第一条准备依赖，后两条单独打开表单。自动填充测试由外部客户端启动自己的实例，测试前请先关闭手动实例。

~~~powershell
& .\compat\qt\Prepare.ps1
$pythonw = [IO.File]::ReadAllText((Resolve-Path .\bin\compat\qt\pythonw.txt).Path)
& $pythonw -I -B (Resolve-Path .\compat\qt\main.py).Path
~~~

在最后添加 `--en` 可切换为英语。脚本默认查找本机已有的私有 CPython，其他环境可在第一条命令添加 `-PythonPath 'C:\Path\To\python.exe'`。选用带 pip 和 pythonw.exe 的常规 x64 CPython 3.10 至 3.14，避免虚拟环境启动器造成 PID 不一致。此处验证的是 3.12。

脚本从 PyPI 取得 [PySide6 Essentials 6.12.1](https://pypi.org/project/PySide6-Essentials/6.12.1/) 与 [shiboken6 6.12.1](https://pypi.org/project/shiboken6/6.12.1/) 的 Windows x64 wheel。逐个核对固定 SHA-256 后，只把包安装到 `bin/compat/qt/packages/`。解释器绝对路径另存于同级的 pythonw.txt，不改系统 PATH 或全局包。重新分发依赖前请核对 Qt 与 PySide 许可。

窗口只使用标准 QLabel 与 QLineEdit，按普通标签关系关联输入框。只输入虚构数据。表单没有提交动作，密码框下方的长度只供观察，不能证明内容逐字正确。
