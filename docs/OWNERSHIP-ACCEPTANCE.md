# yinming / bearlp 归属标记 · 2026.11.23.5

按用户指定作者yinming、品牌bearlp加入界面及内部标记。首页与模板目录页底栏显示`Copyright © 2026 yinming. bearlp.`；首页及两编辑器的“版本”窗口、CLI `--version`显示作者、品牌、版权及固定归属ID。Windows文件属性中，LabelPrint.exe和StationAgent.exe的公司/产品/版权信息亦可查看。

两个EXE同时编入作者/品牌/归属ID/指纹的程序集元数据，以及`bearlp.Provenance.v1.json`嵌入式资源；不依赖旁置文件。固定归属ID为`d0a3d6b0-d5e2-4cf9-920e-669f2154ea7b`。指纹是UTF8字符串`bearlp|yinming|该归属ID|v1`的SHA256：`A85F326538B7CCD2B1D7F50CDC1142D351EA631174C89738BC3EAFFEE8B3E104`。这些值便于从软件副本识别归属；不是授权密钥、密码或数字签名，也不能保证阻止复制、修改和逆向。

来源集中在`diagnostics/LabelPrint-src/ProductOwnership.cs`、`OwnershipMetadata.cs`及`assets/bearlp-provenance-v1.json`，PowerShell及csproj构建均内嵌同一记录。工位代理复用这些源/资源，打印/HTTP协议逻辑不改。第三方库及许可证声明保留，不把第三方库归为自有代码。本轮没有授权码、设备绑定、联网追踪、反调试或数据破坏功能。

首页底栏使用独立空间，不覆盖工作流程或标签画布。在真实144DPI合法最小窗口验证作者/品牌、文字尺寸、页脚边界、目录切换和缩放，并保存截图到`diagnostics/ownership-checks/ownership-final2`。24项针对实际EXE的提取、独立指纹计算、Windows版本资源、版本窗口文本及真实界面检查通过。

相关回归968项：首页19、质量/布局596、条码核心230、无旁置DLL7、业务规则87、工位目录/离线v2预览29。当前9个现场模板203/300DPI的18张新旧像素逐字节相同。6项安装封装检查通过。没有真实打印、安装服务/驱动或更改工位连接；没有向用户模板、业务数据、导出标签或打印内容加入水印。

发布成套更新两个EXE、引擎CatalogEngineHash、19项清单、12项运行ZIP、20项安装ZIP、客户端ZIP及安装EXE。新StationAgent以已发布字节的隔离副本运行`--list-templates`核验9个模板，避免给尚未配置的安装目录创建工位连接。最终hash和证据见`diagnostics/ownership-release/final-verification.json`。

回滚备份为`diagnostics/backup-2026.11.23.4-ownership`，需还原引擎、代理、清单及运行包整套。现有用户模板原字节保留，无需回退模板。
