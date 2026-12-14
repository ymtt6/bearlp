# bearlp 2026.11.20.9 模板转场验收

基线：2026.11.20.8。状态：2026.11.20.9 已成套发布至包根目录；1360项核心检查及封装/发布校验通过。

## 实际行为

模板目录进入编辑器、切换模板、返回目录使用 180ms 缓动淡入淡出。先覆盖旧页面，再同步完成新页面的模型、布局与首张预览；临时覆盖层仅显示页面截图，动画后揭开真实控件。快速重入取当前画面继续，不排队播放；取消未保存提示不开始切换；加载错误撤去覆盖层。

窗口大小改变、隐藏、关闭或销毁会停止动画并释放截图与计时器。截图失败、不可见窗口或面积超过 420 万像素时回退即时呈现；Windows 关闭客户端动画或使用高对比度时跳过效果。设置查询依据 [Windows 客户端动画接口](https://learn.microsoft.com/en-us/windows/win32/winauto/client-area-animation)，不修改用户系统设置。

覆盖层截获鼠标并短暂过滤本窗口内的键盘输入，防止旧画面尚可见时误触新页面动作；Esc 可以结束转场，Alt+F4 保留关闭窗口。没有使用窗口 Opacity、Application.DoEvents 或 Sleep 推动动画。截图只用于界面呈现，不进入标签预览位图、模板文件、PDF/PNG 导出或打印任务。

## 加载停顿归因与改动

先在可见的 144 DPI 窗口测量 20.8，再在诊断源码副本分段计时。10 次 LoadModel 的 ProbePaper 中位约 4061ms、最大约 33588ms，累计占 LoadModel 时间约 82.8%；XML Resolve 中位约 4ms、LoadSettings 约 2ms、RenderPreview 约 73ms。原始数据、诊断副本及结论保存在 diagnostics/transition-checks/PROFILE-REPORT.md、profile-visible-fixed/，没有把诊断代码写入发布引擎。

通用编辑器用于界面纸型摘要的驱动检查改到一个进程共享的后台 STA 工人：每个页面合并为最新等待请求，跨页面按 FIFO 调度，最多一个检查执行。加载真实模型前不检查会立即丢弃的默认空模板。请求使用独立模型快照；切模板、改打印机、刷新、正式打印及销毁页面会取消等待请求并废弃旧结果。结果经 UI 上下文回写，仅更新纸型摘要，不覆盖打印回执。

用户在异步检查中修改纸张尺寸时，失配请求会被取消，界面回到未核实状态。真正点击打印仍执行原有的实时同步预检；CLI、工位接口、标签渲染器、业务数据校验与 9 个模板均未改动。

加载耗时存在明显环境/驱动波动。较轻负载候选中的 Generic 切换测得约 306～446ms；最终整套测试测得 422～1842ms，目录首次进入约 3086～6151ms。不能把 180ms 动画时长当成加载时间或承诺固定提速倍数；最终转场从 Complete 到覆盖层移除实测约 206ms，独立观察器采样 14 次。

## 验证证据

- release-final/transitions：73/73。真实窗口中间帧，3965/3965 采样像素满足旧/新画面混合；进度在活动区间单调，最终图与真实页面一致。含快速切换、真实未保存取消、坏路径/错误期间保留文档、纸型请求失配及过期回调、关闭/缩放/隐藏/销毁/禁用动画/超大截图回退和键盘输入边界。
- probe-worker-checks/results-final：26/26，仅使用受控假检查。验证后台单 STA、并发上限 1、最新请求合并、FIFO、取消/销毁不等待、旧结果双重过滤、异常交回 UI 及 UI 上下文关闭后继续工作。没有调用真实驱动或提交打印。
- 包封装 6 项离线检查通过：自检、解包清单、已有目录拒绝、篡改引擎拒绝、ZIP 越界拒绝、无越界文件；见 bundle-final.out。
- release-final/home：19/19；release-final/menus：36/36（包括Closed内销毁与两种嵌套消息循环边界），无ThreadException。
- release-final/workspace：84/84，离线v1/v2日期预览12/12。
- release-final/regression：514/514（197设计器、65接口、37远程、162图层、16字段、37页面切换）。
- release-final/quality：596/596（522按钮、37导航、19页面、18渲染），没有重录像素基线。
- 加上26项后台工人专项，共1360项核心检查通过。发布引擎与站端hash见release-final/engines.json。
- 新站端品牌静态资源与路径校验 11 项通过，见 agent-brand.out；StationAgent --list-templates 校验当前引擎哈希并列出 9 个模板，见 catalog-final.json。

所有路径位于 diagnostics/transition-checks/。旧截图 helper 仅增加有界等待转场结束，避免原来的 100ms 等待把 180ms 中间画面当成最终截图；原行为断言和渲染基线保留。坏路径专项将实际 FileNotFound 拒绝、文档保留、覆盖层清理分别严格断言，模态框是否被观察到单独记录；未保存取消仍必须观察真实提示并取消。

## 成套文件

| 文件 | SHA-256 |
| --- | --- |
| Runtime/LabelPrint.exe | BDCEC3CF3E5E2CF917ADE258454C73B8E31563412803D69851A16D2FCB130DAA |
| StationAgent.exe | 7F34F5A3211EE38AD8CABCA75F7E83803E17CC99AAD0A448621C5FB2CA90BE84 |
| Runtime.zip / bearlp-Client-2026.11.20.9.zip | 99122CA3D33F80DCA9491BD919B177CE202C3AF9422C2DBF2C0BAF21689ECCC8 |
| bearlp-Setup-2026.11.20.9.zip | 232D781B09D02417788B4F2C9B9DA3E48C227C054DC4D82B470D328429F5C7E9 |
| bearlp-Setup-2026.11.20.9.exe | 32807C13A04FAAF2BE58F772411D3A3F2E190A455F545DFA6A61A59538D11681 |

清单 18 项、运行 ZIP 11 项、安装 ZIP 19 项逐项校验。安装/卸载向导与脚本沿用已核验的 20.8 版本，9 个模板与备份逐文件 SHA-256 一致，CatalogEngineHash 已同步并重建站端。隔离验证配置不会进入发行包。

发布日志见 diagnostics/transition-checks/package-publish.out：根清单18项、运行/客户端ZIP各11项、安装ZIP19项再次逐文件匹配，两个实际EXE与清单一致。发布站端与成功执行 --list-templates 的已测试二进制逐字节相同；包根未创建工位配置文件。

## 验证边界与回滚

没有安装/卸载服务、修改公共桌面/防火墙/系统动画偏好，也没有提交实物打印。UI、模板、偏好与业务数据使用隔离测试进程和目录。驱动查询不可安全强杀，正在执行的旧查询会在返回后丢弃结果，后台线程不会阻止程序退出；正式打印的驱动预检仍可能受现场驱动响应影响。

回滚使用 diagnostics/backup-2026.11.20.8-transitions/ 按清单成套恢复，不混用不同版本引擎与站端。
