# 示例数据与覆盖输出验收

2026-11-20，发布2026.11.20.4，基线2026.11.20.3。本记录替代历史P0及旧版验收中“示例来源必须阻止输出”“对象进入条码或静区必须拒绝”的策略。

## 当前行为

“填入示例值”后，可直接使用当前已填数据打印、导出PNG/PDF，不要求重新输入相同值或加载业务JSON。来源标记仍保留，显示“示例值 × N 字段 · 将按当前值输出”，不再作为拒绝条件。没有新增示例值确认框；原有打印目标与份数确认流程保留。

预览使用已填字段当前值，不再因为sampleInputs标记而重新读取模板默认样值。填入示例后再修改默认样值，不会悄悄替换输入框或预览中的旧实际值；再次主动填入示例时才采用新默认样值。未填字段仍可在设计预览中用默认值辅助显示，正式输出的必填校验保持，因此本轮一致性承诺针对已填当前值。

对象重叠、图片/文字/线条进入条码或二维码区域、静区侵入，统一只记录提示，正式输出继续按原层序绘制，不自动移动、抹除或修复覆盖。缩放预检中一维码/二维码静区不足由Blocking改为Warnings。同一DPI和同一输入下，覆盖预览与正式位图一致，PNG/PDF保留实际覆盖像素。对象辅助框仍不进入输出。

无效码值、无法编码、缺失必填、对象尺寸不足实际打印点、文字框自身无法容纳、对象实际输出超纸面、驱动不可用及纸型适配规则未改。本轮未更换编码器、打印DPI、纸型或缩放算法，不承诺不同设备DPI下的位图逐点相同。未填写字段自动补值、纸外裁切策略不在本轮。

## 代码边界

- GenericEditorForm.cs：删除SampleFieldBlocker、EnsureFormalData和仅用于拦截的FocusField；Data(false)读取已填values并执行既有ValidateData；Data(true)只在空白设计预览回退样值，不用来源标记覆盖已填值；更新来源提示。
- TemplateExportDialog.cs：说明当前已填示例亦可输出，移除必须正式业务数据的误导文案。
- GenericLabelLayout.cs：覆盖检查由“预览警告/正式抛错”改为同一提示，绘图和层序不变。
- PrintFit.cs：只将两处静区不足转为Warnings；编码点数检查保持原规则。
- DesignerChecks.cs：旧拒绝断言替换成当前值、警告、实际输出及像素检查，不简单删除验证。

## 验证

| 检查 | 结果/证据 |
| --- | --- |
| 新策略矩阵及UI | 750项通过，0失败，diagnostics/output-policy-checks/results-verified/checks.out |
| 完整设计器 | 196项C#及CLI未知导入拒绝1项，共197项通过，diagnostics/output-policy-checks/designer-final |
| 独立渲染/预检 | 9项通过，diagnostics/output-policy-checks/render-results-01b81ca1/summary.json |
| 接口设置 | 65项通过，diagnostics/output-policy-release/interface-final |
| 桌面远程客户端 | 37项通过，diagnostics/output-policy-release/remote-final，模拟API |
| 图层与静区 | 当前161项及旧引擎更新提示1项，共162项通过，diagnostics/output-policy-release/layer-final |
| 安装包封装 | 6项离线检查通过，diagnostics/output-policy-release/bundle-verification |

覆盖矩阵含203/300DPI、四个旋转、Code128/EAN13/QR四模式、条码着墨/静区重叠、不透明白图及层序反转。使用原始像素比较预览、正式位图、实际PNG和独立解压PDF图像；PNG文件编码元数据不作为像素一致的判断。DesignInkAtOrigin的仅静区冲突沿用原“按原稿坐标绘制，二维码静区不足”提示，其余冲突保留两个对象ID。所有矩阵输出成功且顺序像素正确。

示例UI验证包含实际FillSamples、打印共用Data(false)取得正确值、默认样值修改后一致性、PNG/PDF实际输出、业务JSON替换和示例标记清除。空必填、坏EAN、微尺寸、模块不足和纸外等负例继续校验。填值截图在results-verified/filled-ui.png，固定业务说明区末尾有轻微文字裁切，顶部来源状态和实际操作不受影响；本轮未扩大布局修改。

未提交任何真实Windows打印队列。打印共用数据和绘制路径、实际PNG/PDF均已验证，真实出纸仍需在目标驱动与打印机上确认。新版程序需保存模板后重新启动；远程打印时打印工位引擎也需更新，旧工位仍执行旧覆盖策略。

历史diagnostics/p0-checks/SampleGuardChecks.cs、InstanceSampleChecks.cs及旧QuietGeometryChecks.cs保留旧版本验收用途，不能作为20.4策略验收。新策略由本轮测试覆盖。

## 发布完整性与回滚

清单18项与散件一致，运行/客户端ZIP各11项、安装ZIP19项逐条哈希核对。更新CatalogEngineHash后重建StationAgent，隔离站点 --list-templates 返回9份模板。根目录实际程序版本20.4及单EXE载荷检查通过。未将测试站点配置打入安装包。

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | F031ADBB904221F3391C36CCC3A14A8225D1CE89C45A4942696D87F093B1DD05 |
| StationAgent.exe | F352DECA080313FA638B4279796B03F6E9D83307360178AD787B0A4676E033C2 |
| Runtime.zip / LabelPrint-Client-2026.11.20.4.zip | 584B8CD0B7ECFBD0B9A65C27597B542ECFB2F60291B5407D6389B3EDBB213B99 |
| LabelPrint-Setup-2026.11.20.4.zip | DE041598CABDB4DC79AD11A6A9514CA9B6D0BBFD189A7249AADEE1AFE8D2D66D |
| LabelPrint-Setup-2026.11.20.4.exe | 89C7FB7ED61AC637FDA09D83C541E4000DCDD944278F93D1EE009B6A346DBD4F |

旧套件备份diagnostics/backup-2026.11.20.3-output-policy已完整校验，回退会恢复旧拦截策略；工位任务历史不因回退清除或自动重发。
