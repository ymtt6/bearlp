# bearlp 安装向导源码恢复

原始输入：安装包根目录 LabelPrint-Setup.exe（46080 字节）。SHA-256：8132370AE5F940401419EB9ABA080BD4F6E764AD8311395D082EA9E4491D1395。

使用 ICSharpCode.Decompiler 8.2.0.7535 将该 .NET Framework WinForms 程序恢复到 OriginalSetup.decompiled.txt，原始恢复文件不做品牌改写。包及其许可证保存在 tools/decompiler/。SetupWizard.cs 以该文件为基线，仅增加显示品牌、品牌图标/页头图片和资源加载方法；安装配置/校验、取消/忙碌保护、管理员检查、PowerShell 调用、结果核对和原 17 项自检均保留。

app.manifest 从原 EXE 的 RT_MANIFEST(24)/1 原样提取，SHA-256：5529EFD68CD6653D24E09DDF0837FD6294467E02E560EBEE0863787F1BED1795。默认构建仍为 requireAdministrator，内部身份 LabelPrint.Setup、原 DPI 和 Common Controls 声明不变。-NoElevate 仅用于独立目录的界面预览，不可作为发布包输入。

默认构建：powershell -NoProfile -ExecutionPolicy Bypass -File diagnostics/setup-wizard/Build-SetupWizard.ps1 -OutDir diagnostics/directory-home-release

卸载向导构建：powershell -NoProfile -ExecutionPolicy Bypass -File diagnostics/uninstall-wizard/Build-UninstallWizard.ps1 -OutDir diagnostics/directory-home-release

原向导、恢复 baseline 和带品牌新向导通过反射仅执行原 SelfTest：每个 17 项通过，installationExecuted=false、printingExecuted=false。检查脚本位于 diagnostics/directory-home-checks/Check-InstallerBrand.ps1，并在工作目录隔离快捷方式验证，不操作公用桌面、开始菜单、服务、计划任务或注册表。

实际界面预览：diagnostics/directory-home-checks/setup-bearlp-preview.png 与 uninstall-bearlp-preview.png，两个 asInvoker 测试进程均返回 0，没有执行安装或卸载。默认正式 EXE 位于 diagnostics/directory-home-release/；root 原 EXE 和安装清单由主 agent 最后整合，未在本子任务替换。