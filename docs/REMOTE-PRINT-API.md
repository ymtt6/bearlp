# 独立远程打印 API

完整接口说明已内置在软件左下角「文档中心 → 接口文档」，正文源为 `diagnostics/bearlp-src/help/api-reference.txt`，随客户端 EXE 离线分发。本页保留简要接入说明。

工位接收服务无需 CETA。桌面“远程打印”、工位网页及外部系统调用同一套 v2 接口；桌面与网页从远端目录读取字段并手工填值，业务系统直接传入 JSON。接收电脑安装驱动及工位服务，发送电脑只需 bearlp 客户端或自己的 HTTP 调用程序。浏览器方式访问接收电脑地址。第一版桌面可填写其它工位地址，网页固定操作其当前地址所在工位。

## 连接配置

示例工位地址为 `http://192.168.1.50:18190/`，仅作为占位示例，替换为实际地址。所有 API 请求携带 `X-bearlp-Key` 请求头，值为工位配置的 API Key；不要把密钥放到 URL。POST 使用 `Content-Type: application/json`。工位设置中的“允许访问的电脑 IPv4”需填发送电脑或业务服务器的地址，旧安装向导仍可能显示“CETA 服务器”，含义相同。现有配置字段 cetaHost 保留兼容，功能不依赖 CETA。

不要求同一网段，要求发送端到工位地址/端口路由可达且防火墙允许。首版适用于受控内网/VPN；工位账号需保持登录、接收任务运行。模板保存在接收电脑的 Runtime/template 中，打印机由接收电脑的 Windows 队列提供。

## 接口

| 方法与路径 | 功能 |
| --- | --- |
| GET /bearlp/v2/status | 工位名称、逻辑打印机及队列可用状态 |
| GET /bearlp/v2/templates | 模板编码、字段键 templateFields、SHA-256 templateHashes |
| POST /bearlp/v2/preview | 校验目标及字段并返回 PNG 预览，不打印 |
| POST /bearlp/v2/print | 按目标模板与队列提交打印 |
| GET /bearlp/v2/jobs/{jobId} | 查询原作业回执 |

状态返回的 station、printerKey 以及目录中的 templateCode 都要按原值发送，区分大小写。字段键沿用模板原键，即使界面显示中文名称也不改键。

## 请求示例

先调用状态和目录取得真实工位、队列、模板与字段。以下仅展示“自助-资产标签”的载荷形状：

```json
{
  "station": "工位A",
  "jobId": "order-20261120-000001",
  "templateCode": "自助-资产标签",
  "printerKey": "main",
  "copies": 1,
  "fields": {
    "assetId": "ASSET0001",
    "owner": "仓库"
  }
}
```

用该载荷调用 preview，成功结果含 `pngBase64` 和实际 `templateSha256`。确认预览后，以相同 jobId、目标、字段及份数调用 print，并将预览返回的哈希加为 `templateSha256`。字段/份数/目标改变后应重新预览；新一次有意打印应使用新 jobId。份数为 1～32767 的 JSON 整数；所有通用业务字段值都须以字符串传递，包括配置为整数、小数和日期的字段。预览为 300 DPI 设计渲染，不代替实际打印时的驱动预检。使用默认作业日期且跨日时，应显式填写日期并重新预览。

## 回执与重试

`code: "0"` 表示该次接口操作成功，需继续核对回执中的实际作业状态。`queueAccepted: true` 表示 Windows 队列接受，不代表已确认实物出纸。错误返回包含 `code: "1"` 和 message，并配合 HTTP 状态码。

提交超时或连接断开时，先按原 jobId 查询。相同 ID 与相同内容重复请求由工位回执去重；相同 ID 改内容会冲突。对于状态不明的作业，不换新 ID 自动重发。人工核对确需补打后才创建新作业，可携带 originalJobId 和 reason 记录关联。

旧版 CETA 兼容接口及请求保持原有行为；本轮桌面/网页使用上述 v2 路由，不要求外部系统跟随界面操作。
