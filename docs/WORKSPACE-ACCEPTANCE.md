# 工作区与厂内码统一编辑验收

2026-11-20，已成套发布2026.11.20.7，基线2026.11.20.6。

## 使用行为

普通启动进入没有活动模板的欢迎页，不加载示例客户、不加载上次模板。选择模板目录后只列该目录第一层有效XML，点击模板才打开；空目录可以新建或导入。最近目录只作手动入口。工作区菜单支持切换目录、返回目录面板、关闭及复制路径；未保存时可保存、放弃或取消，取消保留原工作区和文档。明确双击/指定XML启动时使用文件所在目录，不复制到内置库。设置和远程打印可以直接从欢迎页打开。

工作区为当前桌面进程的目录选择，后台CLI和工位接收服务不读取桌面最近目录，仍使用部署的Runtime/template；不会把桌面工作区自动同步到远程工位。

标准厂内码进入与其它模板相同的七项导航和通用编辑页面，五个独立对象为条码、明文、料号、工单和生产日期，可以移动、修改字形、图层、复制和保存。日期提供格式、跟随工单/固定左距/条码右对齐及间距设置；保留补粗0–3、整数点条宽及长码边距回退。原CETA三个字段键保留，日期可选；清空可选文字或日期时预览与正式输出均保持空值。打开用户旧XML仅内存适配，保存才写回。

发布包的示例客户模板从20.6实际Runtime原稿迁移，源模板与运行包同步；其余模板未修改。显式兼容标记和最低引擎20.7避免旧引擎静默误读。旧v1固定模板继续原可信引擎；迁移模板的v1请求改走SHA钉扎的新目录引擎，支持原三字段及原有可选生产日期，v2原字段也可使用。安装升级仅增加显式迁移标记白名单，未放宽旧引擎哈希检查。

## 验证记录

| 项目 | 结果 | 目录（相对工作区） |
| --- | --- | --- |
| 工作区、真实启动及统一示例客户UI | 75项主检查+5项无参启动+4项外部XML启动通过 | diagnostics/workspace-checks/results-final |
| v1/v2真实离线预览 | 12通过；明确历史日期和默认当天两组PNG一致，日期变更实际改变输出，无打印任务 | results-final/offline-preview-final-contract.json |
| 厂内码适配及渲染 | 55通过；203/300 DPI逐像素与旧版一致，PDF字节一致 | diagnostics/workspace-checks/factory-results-e4e7581f |
| 运行模板迁移 | 203/300 DPI精确比较通过后保存 | diagnostics/workspace-checks/migration |
| 原设计器 | 196项及1项CLI导入通过 | diagnostics/workspace-checks/regression/designer |
| 接口、远程、图层、字段、七页 | 65、37、162、16、37项通过 | diagnostics/workspace-checks/regression |
| 实际144 DPI按钮与导航 | 522及37项通过 | diagnostics/workspace-checks/buttons-final、navigation-final |
| 实际144 DPI统一页面 | 19通过，含示例客户七项导航及属性/打印入口 | diagnostics/workspace-checks/pages-final |
| 同DPI旧新版打印图 | 18项通过，三类模板两档DPI一致 | diagnostics/workspace-checks/render-final |
| 安装兼容检查 | 8通过；独立提取安装函数，不执行安装；XML白名单分支用可信引擎SHA夹具，真实候选SHA拒绝检查保留 | diagnostics/workspace-checks/installer-compatibility |
| 安装封装自检 | 6通过，无UAC安装 | diagnostics/workspace-checks/bundle-final |
| 新站端目录校验 | 9个模板及示例客户新hash一致 | diagnostics/workspace-release/catalog.out |
| 发布后旧输出基线 | 12/12原hash全部匹配，未更新基线 | diagnostics/workspace-checks/post-publish-baseline |

工作区检查含A/B同名文件隔离、空目录不造默认标签、真实文件IO、取消四种离开操作、导入回收、新建向导、损坏偏好、最近目录单选不打开、后台跨进程目录隔离。统一编辑检查含日期属性实际setter、保存重开、清空可选值、必填条码不吃旧默认值、四档补粗、多选只移动一次、粘贴锚点重绑以及跨普通模板粘贴。

本轮未改Windows显示比例，未安装服务或提交实物打印；144 DPI为真实系统环境，未承诺跨显示器动态DPI或原生125%显示器验证。普通目录访问仍沿用文件/目录链接校验。

## 发布一致性

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | A138D5B6FF1239B2A10B27C83331060BA4D9EA83ABF160524E4EBEBDBB80B486 |
| StationAgent.exe | 0DF584B5DC77AB6C420E6EED2BCE95D00FED154E3AEAC3C0FCB3DB11E85675F8 |
| Runtime/template/标准厂内码.xml | 430293C154B5C92EA187CA6640591363FF9DA3E4ADCE0847730E29C7F4A7EF68 |
| Runtime.zip / LabelPrint-Client-2026.11.20.7.zip | 4E4CFEB8D62704D07E7C4E458FD8A8B5AFD346959DD6D4878AF12DFC0E487D71 |
| LabelPrint-Setup-2026.11.20.7.zip | A4FE3317D983580C2B6EB6289A42E4D6BCB512CC3780F15D3BE5B54DE03B00E4 |
| LabelPrint-Setup-2026.11.20.7.exe | B97D7E154C6CFE93A86C12496C3064898C55CD4838F66B825ED5A1BE88F497A2 |

CatalogEngineHash与重建站端同步，清单18项与实际文件一致；运行/客户端ZIP各11项、安装ZIP19项逐项核对通过。20.6整套备份位于diagnostics/backup-2026.11.20.6-workspace，其中另存了迁移前的源模板。回滚需引擎、站端、模板、清单及ZIP成套恢复。
