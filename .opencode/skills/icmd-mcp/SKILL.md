---
name: iCmd MCP via curl
description: 通过 curl 调用 iCmd 本地 MCP 服务的全部功能，包括初始化、任务查询、日志、启动/停止/重启、系统通知、任务新增/修改/删除，以及 Basic/Bearer 认证和错误排查。
---

# 用 curl 调用 iCmd MCP

iCmd 内置一个**无会话（stateless）**的 MCP HTTP 服务，使用 JSON-RPC 2.0。所有请求都是 `POST`，服务端不要求 `Mcp-Session-Id`，因此可以直接用 `curl` 逐步调用。

## 1. 准备

默认端点：

```text
http://127.0.0.1:8765/mcp
```

实际地址可在 iCmd 托盘菜单 → **设置…** → **MCP** 中查看。默认绑定 `0.0.0.0`（所有 IPv4 网卡），端口 `8765`；本机访问使用 `127.0.0.1`。也支持 IPv6：`::` 为双栈（同时接受 IPv4），`::1` 仅本机 IPv6；使用 IPv6 地址时 URL 要写方括号，例如 `http://[::1]:8765/mcp`。

首次监听非回环地址时，Windows 防火墙可能弹出允许提示；端口为独占绑定。若局域网无法连接，请先在防火墙提示中允许 iCmd。

设置环境变量（bash / sh）：

```bash
export ICMD_MCP_URL='http://127.0.0.1:8765/mcp'
export ICMD_MCP_TOKEN='你的访问令牌'
```

PowerShell：

```powershell
$env:ICMD_MCP_URL = 'http://127.0.0.1:8765/mcp'
$env:ICMD_MCP_TOKEN = '你的访问令牌'
```

认证规则：

- 未启用认证：不需要 `Authorization`。
- 启用 Basic 认证：用户名任意，密码为访问令牌。推荐 `-u "icmd:$ICMD_MCP_TOKEN"`。
- 也兼容 Bearer：`-H "Authorization: Bearer $ICMD_MCP_TOKEN"`。
- 令牌在 **设置 → MCP → 认证与客户端配置** 中查看、随机生成或复制。

所有请求都要带：

```text
Content-Type: application/json
```

建议同时带 MCP 标准的 Accept 头：

```text
Accept: application/json, text/event-stream
```

## 2. 推荐的调用方式

### PowerShell（Windows 推荐）

`curl.exe` 可以避免中文和引号转义问题。把 JSON 写入 UTF-8 临时文件后调用：

```powershell
function Invoke-Mcp {
    param(
        [Parameter(Mandatory)] [string] $Json,
        [string] $Url = $(if ($env:ICMD_MCP_URL) { $env:ICMD_MCP_URL } else { 'http://127.0.0.1:8765/mcp' }),
        [string] $Token = $env:ICMD_MCP_TOKEN
    )

    $tmp = Join-Path $env:TEMP ('icmd-mcp-' + [guid]::NewGuid().ToString('N') + '.json')
    [IO.File]::WriteAllText($tmp, $Json, [Text.UTF8Encoding]::new($false))

    $curlArgs = @(
        '-sS', '-X', 'POST', $Url,
        '-H', 'Content-Type: application/json',
        '-H', 'Accept: application/json, text/event-stream',
        '--data-binary', "@$tmp"
    )
    if ($Token) { $curlArgs += @('-u', "icmd:$Token") }

    try { & curl.exe @curlArgs }
    finally { Remove-Item -LiteralPath $tmp -ErrorAction SilentlyContinue }
}
```

调用并解析结果：

```powershell
$response = Invoke-Mcp '{"jsonrpc":"2.0","id":1,"method":"tools/list"}' | ConvertFrom-Json
$response.result.tools | Select-Object name, description
```

### bash / sh

```bash
mcp() {
  curl -sS -X POST "${ICMD_MCP_URL:-http://127.0.0.1:8765/mcp}" \
    -H 'Content-Type: application/json' \
    -H 'Accept: application/json, text/event-stream' \
    -u "icmd:${ICMD_MCP_TOKEN}" \
    --data-binary "$1"
}
```

未启用认证时去掉 `-u` 这一行。

### cmd.exe

`cmd.exe` 不支持单引号 JSON，建议把请求体保存为 UTF-8 文件（无 BOM）：

```bat
curl.exe -sS -X POST http://127.0.0.1:8765/mcp ^
  -H "Content-Type: application/json" ^
  -H "Accept: application/json, text/event-stream" ^
  --data-binary @payload.json
```

需要认证时追加：

```bat
-u "icmd:%ICMD_MCP_TOKEN%"
```

## 3. 协议流程

### 3.1 initialize

标准 MCP 客户端的第一步。iCmd 不强制要求先初始化，但建议照做：

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"curl","version":"1.0"}}}'
```

返回示例：

```json
{
  "jsonrpc": "2.0",
  "id": 1,
  "result": {
    "protocolVersion": "2025-06-18",
    "capabilities": { "tools": {} },
    "serverInfo": { "name": "iCmd", "version": "1.3.1" },
    "instructions": "..."
  }
}
```

### 3.2 notifications/initialized

通知消息没有 `id`，服务端返回 **HTTP 202** 且响应体为空：

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","method":"notifications/initialized"}'
```

### 3.3 ping

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":2,"method":"ping"}'
```

返回 `result: {}`。

### 3.4 tools/list

列出当前权限下可用的工具。被关闭的工具不会出现：

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":3,"method":"tools/list"}'
```

### 3.5 tools/call 通用格式

```json
{
  "jsonrpc": "2.0",
  "id": 10,
  "method": "tools/call",
  "params": {
    "name": "工具名",
    "arguments": {}
  }
}
```

HTTP 始终是 200；工具执行失败时看 `result.isError`：

```json
{
  "result": {
    "content": [{ "type": "text", "text": "错误信息" }],
    "isError": true
  }
}
```

成功时 `content[0].text` 是一个**被转义的 JSON 字符串**，需要再解析一次：

```powershell
$r = Invoke-Mcp '...' | ConvertFrom-Json
$data = $r.result.content[0].text | ConvertFrom-Json
```

bash 配合 `jq`：

```bash
mcp '...' | jq -r '.result.content[0].text | fromjson'
```

## 4. 全部工具

### 4.1 list_tasks

查看任务列表和运行状态。

参数：

- `id`（可选）：只查询指定任务。
- `includeOutput`（可选）：是否返回最近一次输出。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":10,"method":"tools/call","params":{"name":"list_tasks","arguments":{}}}'
```

查询单个任务并包含输出：

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":11,"method":"tools/call","params":{"name":"list_tasks","arguments":{"id":"<TASK_ID>","includeOutput":true}}}'
```

返回结构：

```json
{
  "count": 1,
  "tasks": [
    {
      "id": "…",
      "name": "…",
      "fileName": "cmd.exe",
      "arguments": "/c …",
      "command": "cmd.exe /c …",
      "workingDirectory": "",
      "enabled": true,
      "status": "running",
      "running": true,
      "runningCount": 1,
      "maxInstances": 1,
      "pids": [1234],
      "schedule": "interval",
      "scheduleText": "每 5 分钟",
      "intervalSeconds": 300,
      "dailyTime": "09:00",
      "headless": true,
      "captureOutput": true,
      "outputEncoding": "utf-8",
      "timeoutSeconds": 0,
      "retryOnFailure": false,
      "retryIntervalSeconds": 5,
      "allowMultipleInstances": false,
      "notifyOnFailure": true,
      "notifyOnSuccess": false,
      "notifyBeforeRun": false,
      "beforeRunNotifyLevel": "normal",
      "beforeRunNotifyMessage": "",
      "hotkey": "",
      "runCount": 3,
      "lastStartTime": "2026-12-14 10:00:00",
      "lastEndTime": "2026-12-14 10:00:01",
      "lastExitCode": 0,
      "lastDurationMs": 812,
      "lastError": "",
      "nextRunTime": "2026-12-14 10:05:00",
      "retryAt": null,
      "lastOutput": "…"
    }
  ]
}
```

`status` 取值：`disabled`、`running`、`failed`、`stopped`。

### 4.2 get_task_logs

读取无头任务的日志尾部。默认最近 512 KB，范围 1024–2097152 字节。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":20,"method":"tools/call","params":{"name":"get_task_logs","arguments":{"id":"<TASK_ID>","maxBytes":131072}}}'
```

返回 `id`、`name`、`length`（日志总字节数）和 `text`（读取内容）。

### 4.3 start_task

启动任务。任务必须存在且已启用；达到实例上限会报错。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":30,"method":"tools/call","params":{"name":"start_task","arguments":{"id":"<TASK_ID>"}}}'
```

### 4.4 stop_task

停止任务的全部运行实例。任务未运行时返回错误。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":31,"method":"tools/call","params":{"name":"stop_task","arguments":{"id":"<TASK_ID>"}}}'
```

### 4.5 restart_task

重启任务（先停止再启动）。任务必须已启用。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":32,"method":"tools/call","params":{"name":"restart_task","arguments":{"id":"<TASK_ID>"}}}'
```

### 4.6 send_notification

弹出 Windows 系统通知；即使被级别或时间段规则拦截，也会写入通知历史。

参数：

- `message`（必填）：通知正文。
- `title`（可选）：默认 `iCmd 通知`。
- `level`（可选）：`minor` / `normal` / `urgent`，默认 `normal`。
  - 也接受 `low`、`info`、`high`、`critical` 及中文 `次要` / `普通` / `紧急`。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":40,"method":"tools/call","params":{"name":"send_notification","arguments":{"title":"磁盘告警","message":"C: 剩余空间低于 5%","level":"urgent"}}}'
```

返回示例：

```json
{
  "ok": true,
  "id": "通知记录 ID",
  "level": "urgent",
  "levelName": "紧急",
  "title": "磁盘告警",
  "shown": true,
  "time": "2026-12-14 12:00:00"
}
```

`shown=false` 时可能带有 `note`，例如“紧急通知已关闭”“处于屏蔽时间段”“不在允许的时间段内”“系统通知总开关已关闭”（具体语言跟随 iCmd 界面语言）。

### 4.7 add_task

新增任务，`fileName` 必填。

任务字段：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `name` | string | 任务名称，留空则取可执行文件名 |
| `fileName` | string | **必填**，可执行文件或命令 |
| `arguments` | string | 命令参数 |
| `workingDirectory` | string | 工作目录 |
| `schedule` | string | `manual` / `interval` / `daily`，默认 `manual` |
| `intervalSeconds` | integer | 间隔秒数，最小 1，默认 300 |
| `dailyTime` | string | 每天执行时间，`HH:mm`，默认 `09:00` |
| `enabled` | boolean | 是否启用，默认 `true` |
| `runOnStartup` | boolean | iCmd 启动时是否运行，默认 `false` |
| `headless` | boolean | 无头（隐藏窗口），默认 `true` |
| `captureOutput` | boolean | 捕获输出到日志，默认 `true` |
| `outputEncoding` | string | `utf-8` / `gb18030` / `system`，默认 `utf-8` |
| `timeoutSeconds` | integer | 超时秒数，`0` 表示不限制 |
| `retryOnFailure` | boolean | 失败后自动重试，默认 `false` |
| `retryIntervalSeconds` | integer | 重试间隔 1–3600，默认 5 |
| `allowMultipleInstances` | boolean | 是否允许多实例，默认 `false` |
| `maxInstances` | integer | 多实例上限 1–99，默认 3 |
| `notifyOnFailure` | boolean | 失败时通知，默认 `true` |
| `notifyOnSuccess` | boolean | 成功时通知，默认 `false` |
| `notifyBeforeRun` | boolean | 任务执行前发送通知，默认 `false` |
| `beforeRunNotifyLevel` | string | 执行前通知级别：`minor` / `normal` / `urgent`，默认 `normal` |
| `beforeRunNotifyMessage` | string | 执行前通知内容，留空使用默认文案 |
| `hotkey` | string | 全局快捷键，例如 `Ctrl+Alt+1` |

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":50,"method":"tools/call","params":{"name":"add_task","arguments":{"name":"每日备份","fileName":"cmd.exe","arguments":"/c echo backup","schedule":"daily","dailyTime":"02:30","headless":true,"captureOutput":true,"notifyOnSuccess":true,"enabled":true}}}'
```

返回新任务 `id`。

### 4.8 update_task

修改已有任务。`id` 必填，其余字段只需提供要修改的项。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":60,"method":"tools/call","params":{"name":"update_task","arguments":{"id":"<TASK_ID>","enabled":false,"schedule":"interval","intervalSeconds":600}}}'
```

### 4.9 delete_task

删除任务及其日志文件。

```powershell
Invoke-Mcp '{"jsonrpc":"2.0","id":70,"method":"tools/call","params":{"name":"delete_task","arguments":{"id":"<TASK_ID>"}}}'
```

## 5. 批量请求

请求体可以是 JSON 数组，服务端返回对应结果数组；通知类消息不会产生结果项。

```powershell
Invoke-Mcp '[{"jsonrpc":"2.0","id":1,"method":"ping"},{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"list_tasks","arguments":{}}}]'
```

如果数组里全是通知（无 `id`），返回 HTTP 202。

## 6. 权限与默认值

在 **设置 → MCP → 访问权限** 中控制。默认：

| 工具 | 默认 |
| --- | --- |
| `list_tasks` | 开启 |
| `get_task_logs` | 开启 |
| `send_notification` | 开启 |
| `start_task` / `stop_task` / `restart_task` | 关闭 |
| `add_task` | 关闭 |
| `update_task` | 关闭 |
| `delete_task` | 关闭 |

关闭后：

- `tools/list` 不返回该工具；
- 直接 `tools/call` 返回 `isError: true`，文本包含“工具不可用或已在设置中关闭”。

## 7. 状态码与排查

| 状态 | 含义 |
| --- | --- |
| `200` | 正常 JSON-RPC 响应（工具错误也可能是 200） |
| `202` | 通知消息已接收，无响应体 |
| `401` | 已启用认证，但缺少或令牌错误 |
| `403` | `Origin` 头不被允许 |
| `405` | 使用了非 POST 方法 |
| `413` | 请求体超过 4 MB |
| `500` | 服务内部异常 |

常见问题：

- **连接被拒绝**：iCmd 未运行、MCP 服务未启用，或地址/端口不对。
- **PowerShell 里没有输出**：`curl` 在 PowerShell 中是 `Invoke-WebRequest` 别名，使用 `curl.exe`。
- **401**：确认令牌与设置一致；Basic 用户名可任意，但密码必须是令牌。
- **中文乱码或 JSON 解析失败**：请求体使用无 BOM 的 UTF-8 文件，并加 `--data-binary`；cmd 可先执行 `chcp 65001`。
- **`shown=false`**：检查通知总开关、对应级别的启用状态、时间段规则；`note` 会说明原因。
- **工具不存在/不可用**：到设置里打开对应权限。
- **局域网访问失败**：确认监听地址是 `0.0.0.0`、`::` 或本机对应网卡的 IPv4/IPv6 地址，并在 Windows 防火墙提示中允许 iCmd；端口为独占绑定，被其他程序占用时服务无法启动。
