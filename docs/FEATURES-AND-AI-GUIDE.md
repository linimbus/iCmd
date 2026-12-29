# iCmd 功能全景与 AI 复刻开发指南

> 适用版本：iCmd v1.5.4（.NET 10 / WPF + WPF-UI 4.3.0 / Windows 11 x64）
>
> 本文档面向两类读者：
> 1. 想了解 iCmd 现在到底有哪些功能的人；
> 2. 想把 iCmd 作为蓝本，让 AI 从零开发一个同类 Windows 托盘后台任务管理器的开发者。
>
> 文档内容以仓库当前源码为准，功能清单可直接当作需求规格（PRD）使用。

---

## 1. 产品概览

**一句话定位**：iCmd 是一个原生 Windows 托盘常驻的后台任务管理器，用来托管本机的后台命令、脚本和长时间运行的程序；自身不占用任务栏，只驻留在系统托盘，并通过内置的 HTTP MCP 服务把本机任务开放给 AI 客户端。

**核心特征**

- WPF + WPF-UI 4.3.0（Fluent Design）界面，单进程单实例；仅托盘图标 `NotifyIcon` 与全局热键 `NativeWindow` 保留 WinForms 互操作。
- 无主窗口常驻托盘，双击托盘图标才显示任务列表；界面以 C# 代码构建，无需 XAML。
- 任务可手动、定时、开机启动、全局快捷键触发。
- 无头（隐藏窗口）/ 有头（显示程序窗口）两种运行模式。
- 多实例、超时停止、失败自动重试。
- 分级（次要/普通/紧急）系统通知、时间段规则、常驻托盘、图标闪烁、通知历史。
- 9 种界面语言（含跟随系统）。
- 内置 JSON-RPC 2.0 MCP HTTP 服务，带权限开关与 Basic/Bearer 认证。
- 数据全部落地为本地 JSON 文件，可用 `ICMD_DATA_DIR` 重定向。

**技术栈**

| 项 | 选型 |
| --- | --- |
| 语言 / 运行时 | C# / .NET 10（`net10.0-windows`） |
| UI 框架 | WPF（`UseWPF=true`，`FluentWindow` + WPF-UI 4.3.0 浅色 Fluent 主题）；`UseWindowsForms=true` 仅用于托盘与热键互操作 |
| DPI | `PerMonitorV2`，同时支持 100%–200% 缩放 |
| 进程通信 | 内置 `TcpListener` 实现的 HTTP + JSON-RPC（非 ASP.NET Core） |
| 系统集成 | WinForms `NotifyIcon` 托盘图标/气泡、`NativeWindow` + `RegisterHotKey`、WPF 托盘/行右键 `ContextMenu`、注册表 `Run` 项、启动文件夹快捷方式 |
| 数据存储 | `System.Text.Json`，文件存储于 `%APPDATA%\iCmd` |
| 发布产物 | 框架依赖单文件 `iCmd.exe`（需 .NET 10 Desktop Runtime x64） |

---

## 2. 功能全景

### 2.1 应用生命周期与托盘

- **单实例**：使用命名互斥量 `Local\iCmd.SingleInstance`；重复启动时向已运行实例发送激活事件（`Local\iCmd.Activate`），旧实例通过后台等待线程收到事件后在 WPF Dispatcher 打开主窗口，新进程退出。
- **托盘常驻**：启动后只创建 `NotifyIcon`，不显示任务栏按钮；托盘图标默认使用 16×16 应用图标，提示文字带运行状态（如 `iCmd · 2 个实例运行中 / 5 个任务`、`iCmd · 紧急通知`）。
- **托盘交互**：
  - 双击图标或点击通知气泡：打开任务列表。
  - 右键菜单（WPF Fluent `ContextMenu`，带 Symbol 图标和“快捷键”子菜单）：打开任务列表、添加任务…、全部启动、全部停止、快捷键（子菜单）、设置…、通知记录…、清除常驻通知（无通知时禁用）、打开数据目录、关于 iCmd、退出。
- **窗口行为**：
  - 主窗口关闭/最小化都隐藏到托盘，不退出程序；最小化到托盘不弹提示。
  - 退出时若仍有任务运行，弹出确认框列出运行任务数量；确认后终止由 iCmd 启动的任务进程。
- **首次启动提示**：可配置（`showStartupHint`）弹出气泡提示“iCmd 正在后台运行 / 双击托盘图标打开任务列表，右键可添加命令”。
- **关于对话框**：Fluent 对话框，显示版本号、简介、数据目录路径。

### 2.2 任务管理（主窗口）

主窗口为 WPF `FluentWindow`（自定义标题栏），使用带 Fluent 主题的 WPF `DataGrid` 展示任务，底部操作按钮左对齐，可随窗口宽度自动换行。

- **列表列（11 列）**：状态、任务名称、命令、执行计划、快捷键、运行次数、实例、上次运行、下次运行、退出码、PID。
- **状态徽标**：运行中（绿色）、已停止（灰色）、已禁用（黄色）、异常（红色）。
- **搜索与筛选**：
  - 搜索框检索任务名称、命令、参数、工作目录等，支持占位提示“搜索任务或命令”。
  - 筛选下拉：全部任务 / 运行中 / 已停止 / 已禁用。
  - 下拉框使用 WPF-UI `ComboBox`，与搜索框同为 36 逻辑像素高。
- **横向滚动**：`Ui.FitHorizontalScroll` 在星号列最小宽度总和超过可视宽度时启用横向滚动条，默认宽度下不出现多余滚动条。
- **空状态**：无任务时提示“暂无任务 / 点击添加创建第一个后台命令”；筛选无结果时提示“没有匹配的任务 / 试试调整搜索或筛选条件”。
- **操作按钮**：添加、启动、停止、重启、编辑、日志、删除（危险色）。按钮下方为状态栏/提示区。
- **行内右键菜单**：启动任务（多实例时为“启动新实例”）、停止任务（多实例时为“停止全部实例”）、重启任务、编辑任务…、查看日志…、复制命令行、禁用/启用任务、删除任务。
- **任务启用/禁用**：禁用任务不会注册快捷键、不参与计划调度；禁用/启用会立即持久化并刷新列表。
- **删除任务**：先停掉正在运行的实例，再删除配置与日志文件，二次确认。
- **任务详情悬浮提示**：显示完整状态、实例数、运行时长、命令模式（无头/有头）、多实例上限、失败通知开关等。
- **布局约束（重要）**：
  - 所有控件在窗口缩放和高 DPI 下必须完整可见，无重叠/裁切。
  - 主界面操作按钮位于表格下方独立一行，左对齐，窄宽度自动换行；“添加”必须排在第一位。
  - 对话框底部按钮（保存/确定、取消）单独占一行、靠右对齐，顺序为“保存/确定”后“取消”，按钮高度为 **36 逻辑像素**（192 DPI 下为 72 物理像素）。

### 2.3 任务编辑（添加 / 编辑任务）

任务编辑窗口是纵向可滚动表单，分为若干分组：

- **基本**：
  - 任务名称（留空时自动取可执行文件名）
  - 命令 / 可执行文件（“浏览…”文件选择）
  - 命令参数
  - 工作目录（“选择…”目录选择）
- **执行计划**：
  - 计划方式：手动运行 / 固定间隔 / 每天定时
  - 固定间隔：数值 1–100000 × 单位（秒/分钟/小时），界面文案“执行一次”
  - 每天定时：`TimeField`（小时/分钟下拉选择，`HH:mm`）
  - “iCmd 启动时立即运行一次”（`RunOnStartup`）
  - 全局快捷键（可选）：点击输入框直接按组合键录入，`Backspace` 或“清除”移除
  - 计划方式切换时动态显示/隐藏对应输入控件
- **运行选项**：
  - 运行方式：无头（隐藏窗口）/ 有头（显示程序窗口）
  - 启用任务
  - 记录输出日志（仅无头可捕获；有头不捕获输出）
  - 日志编码：UTF-8 / GB18030(GBK) / 系统 ANSI
  - 超时停止：分钟（0 表示不限制）
- **失败重试**：
  - 失败后自动重试
  - 重试间隔（秒，1–3600，默认 5）
  - 异常退出、超时、启动失败触发；手动停止/禁用/关闭重试会取消待执行重试；重试受多实例上限约束
- **多实例**：
  - 允许多实例同时运行
  - 最大实例数（1–99）
  - 达到上限后，手动启动、快捷键、计划触发均不再创建新实例；计划触发跳过本次而不是恢复后集中补跑
  - “停止”停止全部实例；“重启”按原有实例数量重新启动（受上限约束）
- **通知**：
  - 任务失败时通知（受全局“任务失败时通知”开关控制）
  - 任务成功时通知（退出码为 0 时弹出“任务完成”）
- **执行前通知**：
  - 任务执行前发送通知
  - 通知级别：次要 / 普通 / 紧急
  - 通知内容（留空使用默认文案“任务即将开始执行。”），标题为“任务即将执行 · 任务名”
- **校验与错误提示**：表单底部有红色错误标签；保存前校验名称/命令/时间/快捷键等。
- **保存/取消**：右下角独立一行，36 逻辑像素高。

### 2.4 调度与执行引擎

- **调度方式**：
  - 手动运行
  - 固定间隔（按上次启动时间计算下一次；间隔配置为秒）
  - 每天定时（`HH:mm`，跨天正确计算下一次）
  - iCmd 启动时立即运行（`RunOnStartup`）
  - 全局快捷键触发
  - MCP `start_task` / `restart_task` 触发
- **下次运行时间**：在任务列表实时显示；达到多实例上限时计划触发跳过本次，避免恢复后集中补跑；禁用任务不调度。
- **进程启动**：
  - 无头：`UseShellExecute=false`、`CreateNoWindow=true`，可捕获 stdout/stderr 并按所选编码写入日志。
  - 有头：`UseShellExecute=true` 通过 Shell 启动，显示程序窗口，不捕获输出。
  - 进程退出后记录退出码、结束时间、耗时、最后错误信息并更新运行次数。
- **停止/终止**：使用 `Process.Kill(entireProcessTree: true)` 结束整个进程树；停止全部实例。
- **超时停止**：设定超时分钟后，定时器触发终止整个进程树并标记失败/超时。
- **失败重试**：按 `RetryIntervalSeconds` 调度下一次启动，遵守多实例上限。
- **事件**：任务状态变化通知 UI 刷新（`Changed`），失败（`TaskFailed`）、成功（`TaskSucceeded`）、即将启动（`TaskStarting`）事件供通知层消费。
- **持久化**：添加/修改/删除/启用禁用/运行统计（运行次数、上次/下次时间、退出码、错误等）写回 `tasks.json`。

### 2.5 全局快捷键

- 每个任务可绑定一个系统级热键，如 `Ctrl+Alt+1`、`Ctrl+Shift+F9`。
- 至少需要一个修饰键（`Ctrl` / `Alt` / `Shift`），功能键支持 `F1`–`F24`。
- 使用隐藏的 `NativeWindow` 接收 `WM_HOTKEY`，通过 `RegisterHotKey` 注册；任务禁用时不注册。
- 注册冲突/失败会聚合提示，并在托盘弹出“部分快捷键未生效”气泡。
- 托盘菜单 → **快捷键** 子菜单列出所有快捷键及运行状态（运行中显示 `（运行中 x/y）`），点击可直接触发任务。
- MCP/界面修改快捷键后重新注册全部绑定。

### 2.6 系统通知

通知服务 `NotificationService` 独立于任务管理，统一处理来自任务与 MCP 的通知。

- **级别**：`minor` 次要（灰色）、`normal` 普通（蓝色）、`urgent` 紧急（红色）；弹出时托盘图标临时切换为对应级别图标。
- **全局开关**：
  - `notificationsEnabled`：关闭后不再弹出系统通知，但通知仍记录历史。
  - `notificationIconBlink`：通知到达时是否让托盘图标闪烁（默认开启）。
- **图标闪烁**：通知弹出时以对应级别图标每 450ms 切换显隐，约 10 次（约 4.5 秒）后停止；若存在常驻通知级别则恢复该级别图标，否则恢复默认小图标。设置中关闭后托盘图标保持常亮。
- **分级规则（每个级别独立）**：
  - `enabled`：该级别通知是否启用。
  - `windowMode`：`Always` 始终显示 / `BlockWithin` 在时间段内屏蔽 / `AllowWithin` 仅在时间段内显示。
  - `start` / `end`：`HH:mm`，支持跨午夜（如 22:00–08:00），起止相同表示一整天。
  - `persistent`：常驻通知栏；勾选后该级别图标一直保留在托盘并显示级别提示文字，直到打开主窗口或手动“清除常驻通知”。未勾选时图标 7 秒后自动恢复。
- **任务通知来源**：
  - 执行前通知（任务可自定义级别与内容，标题包含任务名）
  - 任务失败通知（全局“任务失败时通知” + 任务级 `notifyOnFailure`）
  - 任务成功通知（任务级 `notifyOnSuccess`，退出码 0，标题“任务完成 · 任务名”，正文含耗时）
- **MCP `send_notification`**：可指定 `title`、`message`、`level`，受同一套规则控制。
- **通知历史**：所有通知（包括被级别/时间段拦截未弹出的）都记录；保留最近 200 条；历史记录保留完整标题/正文（不受托盘气泡 63/255 字符截断影响）；未弹出的记录保存未显示原因。
- **Windows 托盘气泡限制**：标题最长 63 字符、正文最长 255 字符，超出截断。
- **历史查看窗口**：
  - 表格列：时间、级别、标题、内容、来源、状态（已显示/未显示）。
  - 按级别筛选（全部/次要/普通/紧急）；刷新；清空记录（确认）。
  - 选中记录在下方显示完整内容、来源、状态及未显示原因。
  - 从设置页也可查看/清空通知记录，并显示历史条数。

### 2.7 多语言界面

- 设置 → 常规 → 界面语言下拉：跟随系统、简体中文、繁體中文、English、日本語、한국어、Deutsch、Français。
- 中文为源语言与回退语言；各语言文案在 `Localization.*.cs` 中以中文 key 映射到本地化文本。
- 保存设置后立即生效：重建主窗口与托盘菜单，刷新 WPF 字体（`Loc.UiFontName` 应用于 `FontFamily` / `FontIconFontFamily`），保证中日韩字形正确。
- “跟随系统”根据 Windows 显示语言自动选择语言。
- 本次新增文案已同步到 6 个非中文语言文件（繁體中文、English、日本語、한국어、Deutsch、Français）。

### 2.8 设置窗口

独立设置窗口，包含三个选项卡，底部“确定 / 取消”按钮行（36 逻辑像素高、右对齐）。

- **常规**：
  - 界面语言
  - 开机自启动（优先写当前用户注册表 `HKCU\...\Run`；若注册表受限自动回退为“启动”文件夹快捷方式）
  - 任务失败时通知（全局）
  - 显示启动提示
- **通知**：
  - 通知服务：启用系统通知、通知时闪烁托盘图标、查看通知记录…、清空记录、历史条数
  - 级别与时间段：表格按级别配置 启用 / 时间段 / 开始 / 结束 / 常驻（含时间选择器、说明文案）
- **MCP**：
  - 启用 MCP 服务
  - 监听地址（下拉列出本机 IPv4/IPv6 地址，含 `0.0.0.0`、`127.0.0.1`、`::` 等）
  - 端口
  - 权限：允许查询任务、允许查看任务日志、允许发送系统通知、允许控制任务（启动/停止/重启）、允许添加任务、允许修改任务、允许删除任务
  - 认证与客户端配置：启用 Basic 认证、访问令牌、随机生成令牌、复制 MCP 配置
  - 修改 MCP 相关设置后保存时会重启/应用 MCP 服务（失败会在托盘气泡/设置界面提示）
- 保存时把设置写回 `settings.json`，并应用到托盘、通知、MCP、自启动等。

### 2.9 内置 MCP 服务

- **协议**：HTTP + JSON-RPC 2.0，MCP Streamable HTTP 风格端点；支持单请求和批量请求、`initialize`、`ping`、`tools/list`、`tools/call`、`notifications/*`（返回 202）等。
- **端点**：`http://{host}:{port}/mcp`（仅 `/mcp` 和 `/mcp/`，其他路径 404）。
- **网络行为**：
  - 使用 `TcpListener` 独占绑定端口（支持 `0.0.0.0`、`127.0.0.1`、`::` IPv6 双栈、指定 IPv6 地址），不需要管理员权限或 URL ACL。
  - 首次监听非回环地址时 Windows 防火墙可能弹出允许提示。
  - 非 POST 请求返回 405（`Allow: POST`）；不满足 Origin 校验返回 403；认证失败返回 401 + `WWW-Authenticate: Basic`；请求体过大返回 413。
  - 请求头上限 64 KB，请求体上限 4 MB；支持 `Content-Length`、`Transfer-Encoding: chunked`、`Expect: 100-continue`。
  - 说明：MCP 线程与 UI 线程之间通过事件/回调调度，通知实际弹出在 UI 线程执行。
- **认证**：可选 Basic 认证（用户名任意，密码为访问令牌）；同时兼容 `Authorization: Bearer <令牌>`；未启用认证则无身份校验。令牌可随机生成（加密随机数）。
- **权限控制**：`tools/list` 只暴露已授权工具；`tools/call` 再次校验权限，未授权工具调用返回错误。
- **工具列表（9 个）**：
  - `list_tasks`：查询任务列表与状态；可选 `id`、`includeOutput`。
  - `get_task_logs`：读取任务日志；`id` 必填，可选 `maxBytes`（1024–2097152，默认 524288=512 KB）。
  - `start_task`：启动任务（`id`）。
  - `stop_task`：停止任务全部实例（`id`）。
  - `restart_task`：重启任务（`id`）。
  - `send_notification`：发送系统通知；`message` 必填，可选 `title`（默认“iCmd 通知”）、`level`（minor/normal/urgent，默认 normal）。
  - `add_task`：新增任务；至少提供 `fileName`，其余字段可选。
  - `update_task`：修改任务；`id` 必填，只需传要调整的字段。
  - `delete_task`：删除任务及其日志（`id`）。
- **任务字段（MCP 侧）**：`name`、`fileName`、`arguments`、`workingDirectory`、`schedule`（manual/interval/daily）、`intervalSeconds`、`dailyTime`、`enabled`、`runOnStartup`、`headless`、`captureOutput`、`outputEncoding`（utf-8/gb18030/system）、`timeoutSeconds`、`retryOnFailure`、`retryIntervalSeconds`（1–3600）、`allowMultipleInstances`、`maxInstances`（1–99）、`notifyOnFailure`、`notifyOnSuccess`、`notifyBeforeRun`、`beforeRunNotifyLevel`、`beforeRunNotifyMessage`、`hotkey`。
- **一键复制配置**：`BuildClientConfig` 生成可直接粘贴到客户端的 `mcpServers` JSON；若绑定 `0.0.0.0` 则输出 `127.0.0.1`，IPv6 地址加方括号与转义，认证开启时附加 Basic `Authorization` 头。
- **升级兼容**：从旧版本升级时一次性把历史保存的 `127.0.0.1` 迁移为 `0.0.0.0`。

### 2.10 日志

- 无头任务按任务 ID 分文件写入 `logs\{taskId}.log`，可记录 stdout/stderr，编码可选 UTF-8 / GB18030 / 系统 ANSI。
- 多实例共享任务日志文件，并按实例分段记录。
- **日志查看窗口**：
  - 显示任务名与标题“运行日志 · 仅显示最近 512 KB”。
  - 自动刷新、滚动到底部开关。
  - 刷新、打开日志目录、清空（任务运行中禁止清空并提示先停止任务）、关闭。
  - 有头模式提示“有头模式不捕获输出日志。如需记录输出，请在任务编辑中改为‘无头’模式。”
  - 空日志提示“尚无日志。任务运行后，标准输出和错误输出会记录在这里。”
  - 每次读取只显示文件尾部最多 512 KB；日志内容按 UTF-8 读取容错。
- 清空日志或文件被占用失败时给出明确提示。

### 2.11 数据存储

数据目录默认 `%APPDATA%\iCmd`，可用环境变量 `ICMD_DATA_DIR` 覆盖（便于便携使用和自动化测试）。

| 文件 | 内容 |
| --- | --- |
| `tasks.json` | 任务定义、运行统计、通知配置等 |
| `settings.json` | 语言、通知规则、闪烁开关、MCP 配置、认证令牌等 |
| `notifications.json` | 通知历史（最多 200 条） |
| `logs\{taskId}.log` | 任务运行日志 |

- 所有 JSON 使用 `camelCase`、枚举转字符串、带缩进、中文不转义。
- 写入采用临时文件 + `File.Move(..., overwrite: true)`，尽量避免半写损坏。
- 加载时做健壮性清洗：补全缺失 ID、去重 ID、规范化默认值、截断/校验数值范围等；读取失败给出警告（托盘气泡/启动提示）而不是崩溃。

### 2.12 界面与主题规范

- 基于 WPF-UI 4.3.0 浅色 Fluent 主题：`App` 加载 `ThemesDictionary`（Light）与 `ControlsDictionary`，并调用 `ApplicationThemeManager.Apply(ApplicationTheme.Light)`。
- 所有窗口继承 `Wpf.Ui.Controls.FluentWindow`，通过 `Ui.InitWindow` / `Ui.CreateShell` 统一自定义标题栏、背景、字体与尺寸限制；界面全部用 C# 代码构建（无 XAML），`Ui` 提供按钮、输入框、ComboBox、NumberBox、Hint、卡片 `GroupCard`、`FormGrid`、`TimeField`、`Footer` 与模态窗口辅助。
- 卡片式分组与 Fluent 按钮外观：`Button` / `PrimaryButton`（默认主色）/ `Danger`（危险操作）；`ControlAppearance` 区分主要、次要、危险按钮；图标使用 `SymbolIcon`（Segoe Fluent Icons）。
- 高 DPI（PerMonitorV2 + WPF 设备无关像素）下自适应布局，确保：
  - 192 DPI（200%）下控件完整可见、不溢出。
  - 搜索框与筛选下拉框同为 36 逻辑像素高。
  - 操作按钮位于表格下方、左对齐、可换行，“添加”固定首位。
  - 对话框底部 36 逻辑像素按钮，右对齐，保存/确定在前、取消在后。
  - 主窗口 DataGrid 使用星号列 + 最小宽度；`Ui.FitHorizontalScroll` 仅在列最小宽度总和超出可视宽度时显示横向滚动条，消除 WPF DataGrid 约 2–3px 的假溢出。
  - `TimeField` 的小时/分钟下拉宽度至少 72 逻辑像素，避免 WPF-UI ComboBox 选中文本被裁切。
- 对话框不使用系统 MessageBox：`Dialogs.Confirm`（支持危险确认样式）与 `Dialogs.Alert` 为自绘 `FluentWindow`，同步返回结果，按钮文案可本地化。
- 文件选择/目录选择使用 WPF `Microsoft.Win32.OpenFileDialog` 与 WinForms `FolderBrowserDialog`。
- 托盘右键菜单与表格行右键菜单均使用 WPF `ContextMenu`，托盘菜单通过隐藏宿主窗口激活后在最前端弹出。

### 2.13 构建、测试与发布

- 构建：`dotnet build iCmd.csproj -c Release`（需 .NET 10 SDK）。
- 运行：`dotnet run --project iCmd.csproj`。
- 发布：`publish.cmd` 生成框架依赖单文件 `publish\iCmd.exe` 和 `iCmd-win-x64.zip`（zip 内仅含 `iCmd.exe` + `README.md`）。
- 版本号同时体现在 `iCmd.csproj`（`Version` / `FileVersion`）、窗口标题/关于对话框（`AppInfo.Version`）和 MCP `initialize` 的 `serverInfo.version`。
- 仓库发布规范：小功能/修复按小版本递进，如 `1.5.0 → 1.5.1 → 1.5.2 → 1.5.3 → 1.5.4`，不再升级到 1.6/2.0（除非明确要求）。
- 发布流程（PowerShell）：构建 → `publish.cmd` → 停止旧进程并复制/替换已安装 `iCmd.exe` → 启动验证 `Version=` → 校验 MCP `initialize` 返回版本 → Git 提交/推送 → `gh release create/upload`。

---

## 3. 架构与源码地图

### 3.1 分层

```
Program.cs                 入口：单实例互斥 + 激活事件 + DPI 感知 + 启动 WPF App
App.cs                     WPF Application：加载浅色 Fluent 主题与 WPF-UI 控件字典、读取设置与语言、创建并释放 TrayAppContext
iCmd.csproj                项目配置（UseWPF + UseWindowsForms 互操作、WPF-UI 4.3.0、版本号）

Core/                      纯逻辑与基础设施（不依赖 WPF/WinForms 控件）
  AppInfo.cs               版本等应用信息
  DataStore.cs             AppSettings / NotificationLevelRule 等设置模型 + JSON 读写 + 路径解析
  TaskDefinition.cs        任务定义模型、计划类型、输出编码、格式化辅助
  TaskInfo.cs              任务运行时快照与事件参数（TaskInfo / TaskFailedEventArgs / ...）
  TaskManager.cs           任务调度、进程启动/停止/日志捕获/超时/重试/多实例/事件
  LogStore.cs              日志文件路径、存在性/大小、读取尾部、追加/截断
  Notifications.cs         通知级别、时间段模式、规则模型与时间段判断
  NotificationService.cs   通知过滤、记录历史、触发 UI 显示事件
  McpServer.cs             内置 HTTP + JSON-RPC 2.0 MCP 服务、工具定义与权限/认证
  Hotkey.cs                热键字符串解析/格式化/校验
  StartupManager.cs        开机自启动（注册表优先，启动文件夹回退）
  Localization.cs          语言选项、当前语言、T()/F() 回退与插值
  Localization.*.cs        各语言字典

UI/                        WPF 界面（FluentWindow + WPF-UI）与系统集成
  TrayAppContext.cs        IDisposable 托盘上下文：托盘图标/菜单、Dispatcher 定时器、窗口显示、通知气泡/闪烁、常驻通知、快捷键、MCP 启动与退出清理
  MainWindow.cs            任务列表主窗口（标题/搜索/筛选/DataGrid/操作按钮/右键菜单/状态栏）
  TaskEditorWindow.cs      任务添加/编辑表单（卡片分组、快捷键捕获、校验）
  SettingsWindow.cs        设置三个选项卡（常规/通知/MCP）
  LogViewerWindow.cs       日志查看器
  NotificationsWindow.cs   通知历史查看器
  Dialogs.cs               自绘 Fluent 确认/提示对话框
  TaskRow.cs               主窗口表格行视图模型（状态徽标配色、格式化字段、悬浮提示）
  Ui.cs                    通用 Fluent 窗口/控件/卡片/表单/按钮/Footer/FitHorizontalScroll/模态辅助
  AppIcons.cs              （WinForms 互操作）应用图标与按通知级别着色/灰度的托盘图标、透明空白图标
  HotkeyManager.cs         （WinForms 互操作）隐藏 NativeWindow 接收 WM_HOTKEY，注册/重注册全局快捷键

Assets/iCmd.ico            应用图标资源
app.manifest               应用清单（PerMonitorV2、longPathAware 等）
README.md                  用户文档
docs/FEATURES-AND-AI-GUIDE.md  本文档
```

### 3.2 关键运行链路

1. **启动**：`Program.Main` 获取互斥量并创建激活事件 → `App` 加载 WPF-UI 浅色主题、读取设置并应用语言 → 创建 `TrayAppContext`（初始化 `TaskManager`、`NotificationService`、托盘图标/菜单/定时器，后台线程等待激活事件）→ 加载任务并启动调度 → 初始化热键 → 启动 MCP → 检测自启动/读取失败并气泡提示。`App` 在退出或会话结束时释放托盘上下文。
2. **计划触发**：`TaskManager` 内部 `System.Threading.Timer` 周期检查任务 → 满足间隔/每日时间/启动/重试条件 → `StartTask` → 检查启用/多实例上限 → 触发 `TaskStarting`（执行前通知）→ 启动进程 → 更新状态/事件 → 退出时记录统计 → 触发 `TaskSucceeded`/`TaskFailed` → 通知层调用 `NotificationService.Send`。
3. **通知**：`NotificationService.Send` 校验总开关、级别启用状态与时间段规则 → 生成 `NotificationRecord` 存档 → 若允许显示则触发 `DisplayRequested` → `TrayAppContext.OnNotificationRequested` 在 UI 线程显示气泡、设置级别图标、处理常驻级别、启动闪烁。
4. **主窗口**：`ShowMain` 显示并激活 WPF 主窗口（`ShowMainWindow`），同时清除常驻通知；关闭/最小化拦截为隐藏到托盘。表格刷新由 `TaskManager.Changed` 转回 UI 线程并配合 1 秒 `DispatcherTimer` 驱动。
5. **MCP**：`TrayAppContext` 根据设置启动 `McpServer`；HTTP 请求在后台线程解析、按权限调用 `TaskManager`/`LogStore`/`NotificationService`，必要操作经 `Post` 回到 UI 线程。

---

## 4. 数据模型速查

### tasks.json 任务对象（核心字段）

```json
{
  "id": "32位十六进制无连字符GUID",
  "name": "任务名称",
  "fileName": "可执行文件或命令",
  "arguments": "参数",
  "workingDirectory": "工作目录",
  "enabled": true,
  "runOnStartup": false,
  "notifyOnFailure": true,
  "notifyOnSuccess": false,
  "headless": true,
  "allowMultipleInstances": false,
  "maxInstances": 3,
  "hotkey": "Ctrl+Alt+1",
  "schedule": "Manual | Interval | Daily",
  "intervalSeconds": 300,
  "dailyTime": "09:00",
  "captureOutput": true,
  "outputEncoding": "utf-8",
  "timeoutSeconds": 0,
  "retryOnFailure": false,
  "retryIntervalSeconds": 5,
  "runCount": 0,
  "lastStartTime": null,
  "lastEndTime": null,
  "lastExitCode": null,
  "lastDurationMs": null,
  "lastError": "",
  "nextRunTime": null,
  "notifyBeforeRun": false,
  "beforeRunNotifyLevel": "Normal",
  "beforeRunNotifyMessage": ""
}
```

### settings.json（核心字段）

```json
{
  "settingsVersion": 1,
  "language": "",
  "notifyOnFailure": true,
  "showStartupHint": true,
  "notificationsEnabled": true,
  "notificationIconBlink": true,
  "notifyMinor": { "enabled": true, "windowMode": "Always", "start": "22:00", "end": "08:00", "persistent": false },
  "notifyNormal": { "enabled": true, "windowMode": "Always", "start": "22:00", "end": "08:00", "persistent": false },
  "notifyUrgent": { "enabled": true, "windowMode": "Always", "start": "22:00", "end": "08:00", "persistent": false },
  "mcpEnabled": true,
  "mcpAddress": "0.0.0.0",
  "mcpPort": 8765,
  "mcpAllowList": true,
  "mcpAllowLogs": true,
  "mcpAllowControl": false,
  "mcpAllowNotify": true,
  "mcpAllowAdd": false,
  "mcpAllowUpdate": false,
  "mcpAllowDelete": false,
  "mcpAuthEnabled": false,
  "mcpToken": ""
}
```

### notifications.json 记录对象

每条记录包含：`id`、`time`、`level`、`title`、`message`、`source`（如 MCP / 任务）、`shown`（是否实际显示）、未显示原因等；最多保留 200 条。

---

## 5. AI 复刻开发指南

下面给出用 AI 从零复刻 iCmd 的推荐路线。每个阶段都提供**目标、实现要点、验收标准**，可直接拆成迭代任务。

### 阶段 0：立项与骨架

**目标**：搭建可编译运行、单实例、驻留托盘的最小 WPF + WPF-UI 应用。

**要点**
- 创建 `net10.0-windows` 项目，启用 `UseWPF=true`、`UseWindowsForms=true`（仅托盘/热键互操作）、`Nullable`、`ImplicitUsings`，引用 `WPF-UI` 4.3.0。
- 使用 `app.manifest` 声明 `PerMonitorV2` DPI 感知。
- 实现单实例互斥量与激活事件（`Local\iCmd.SingleInstance` + 命名 EventWaitHandle），第二个实例唤醒第一个后退出；`App` 后台等待事件并 `Dispatcher.Invoke` 显示主窗口。
- WPF `App` 不显示启动窗口（`ShutdownMode.OnExplicitShutdown`），加载 Light 主题与控件字典后创建 `TrayAppContext` 管理 `NotifyIcon` 与所有窗口。
- 数据目录解析：优先 `ICMD_DATA_DIR`，否则 `%APPDATA%\iCmd`；启动时创建目录。

**验收**
- 启动后仅托盘有图标；再次运行 exe 会打开已有实例窗口而不是启动两个进程。
- 退出后托盘图标消失。

### 阶段 1：任务模型与数据层

**目标**：定义任务/设置/通知模型，完成 JSON 持久化与容错清洗。

**要点**
- 模型与 `System.Text.Json` 选项：camelCase、枚举字符串、缩进、UnsafeRelaxedJsonEscaping。
- 数据目录：`tasks.json`、`settings.json`、`notifications.json`、`logs/`。
- 写入用临时文件 + 原子替换；读取做默认值补全、ID 去重、数值范围校正、字段 null 归一。
- 时间格式统一 `HH:mm`，提供解析/校验辅助。

**验收**
- 删除/损坏 JSON 后程序仍可启动且给出非阻塞提示；空配置自动生成默认设置。

### 阶段 2：任务管理器核心（先控制台可测）

**目标**：完成 `TaskManager` 的进程生命周期、调度、超时、重试、多实例、事件与日志。

**要点**
- 单后台定时器周期性扫描计划：手动、固定间隔、每天定时、启动时运行。
- 进程启动区分无头/有头（`UseShellExecute`、`CreateNoWindow`）；无头可选异步读取 stdout/stderr 按编码写日志。
- 使用 `Process.Kill(entireProcessTree: true)` 停止/超时终止；超时触发失败事件。
- 多实例：维护实例列表/计数，上限 1–99；达到上限时启动/计划/重试均拒绝；停止清空全部实例。
- 失败重试：仅异常退出、超时、启动失败触发；按配置间隔调度；手动停止/禁用/关闭重试清零待重试。
- 事件：`Changed`、`TaskStarting`、`TaskSucceeded`、`TaskFailed`；事件在加锁外触发避免死锁。
- 所有变更持久化；退出程序先终止所有运行中任务。

**验收**（建议写自动化测试或脚本）
- 间隔/每日任务按预期时间触发；禁用任务不触发。
- 多实例上限生效；停止全部实例、重启恢复实例数。
- 超时与失败重试按间隔触发并可被停止取消。
- 日志文件按任务 ID 生成，编码切换生效。

### 阶段 3：托盘、主窗口与任务编辑 UI

**目标**：完成可用的图形界面和所有布局规范。

**要点**
- `TrayAppContext`：托盘菜单、气泡、显示主窗口时清除常驻通知、退出前确认运行中任务。
- 主窗口：`FluentWindow` + WPF `DataGrid`（11 列，星号列与最小宽度）、搜索框、筛选下拉、操作按钮行（左对齐、可换行、添加在首位）、空状态、行右键菜单、状态徽标（DataGrid 模板列）+ `Ui.FitHorizontalScroll`。
- 任务编辑：可滚动表单 + 卡片分组；无头/有头、编码、超时、重试、多实例、通知、执行前通知；快捷键录入框；底部 36 逻辑像素按钮行。
- 统一用 WPF 逻辑像素尺寸与 `Ui` 辅助函数布局；顶部/底部按钮使用 `Ui.PrimaryButton` / `Ui.Button` / `Ui.Footer`；搜索框与筛选下拉同为 36 逻辑像素高。
- 自定义 Fluent 确认/提示对话框（`Dialogs`）代替系统 MessageBox。
- 主窗口关闭/最小化隐藏到托盘；不弹最小化通知。

**验收**
- 在 100% 与 200% 缩放下截图检查：控件完整可见、无重叠；搜索框与筛选框等高；按钮行位置/顺序符合规范。
- 双击托盘、关闭按钮、右键菜单等交互路径正常。

### 阶段 4：通知服务

**目标**：完成分级通知、时间段规则、常驻通知、闪烁、历史与查看器。

**要点**
- 模型：`NotificationLevel`、`NotificationWindowMode`、`NotificationLevelRule`（enabled/windowMode/start/end/persistent）。
- `NotificationService.Send`：总开关检查 → 级别启用检查 → 时间段判断（支持跨午夜、起止相同=全天）→ 生成记录（保留完整文本）→ 写入历史（裁剪到 200）→ 允许时触发 `DisplayRequested`。
- 托盘显示：`ShowBalloonTip(6000, title(<=63), message(<=255), icon)`；设置级别图标；常驻级别持久化显示提示文字，打开主窗口或“清除常驻通知”时恢复；非常驻 7 秒定时恢复。
- 闪烁：`Timer` 约 450ms 切换级别图标与透明空白图标，约 10 次后停止并恢复正确图标；由 `notificationIconBlink` 控制；常驻通知清除时停止闪烁。
- 历史查看器：级别筛选、WPF `DataGrid` 展示、详情区、刷新/清空/关闭；设置页入口显示条数。
- 任务侧接入：失败（全局+任务）、成功、执行前通知；执行前通知在进程真正启动前发送，标题含任务名。
- 托盘图标生成：按级别从应用图标着手工着色/灰度生成，透明空白图标用于闪烁隐藏帧。

**验收**
- 跨午夜规则（22:00–08:00）在 23:00 与 07:00 判定正确，12:00 相反；起止相同全天可用。
- 被拦截通知仍进历史且显示原因；200 条上限生效。
- 关闭闪烁开关后通知到达时图标不闪烁；开启时约 4.5 秒后恢复常驻或默认图标。
- 打开主窗口后常驻级别清除且图标恢复。

### 阶段 5：全局快捷键与自启动

**要点**
- 热键解析与格式化：支持 Ctrl/Alt/Shift + 键或 F1–F24，至少一个修饰键；解析失败给出清晰错误。
- `HotkeyManager`：隐藏 `NativeWindow` + `RegisterHotKey`；任务启用且配置合法时注册；重注册时先释放旧热键；冲突提示气泡/托盘菜单标记。
- 托盘“快捷键”子菜单动态重建，显示任务名/快捷键/运行实例数，点击触发。
- `StartupManager`：写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 值 `iCmd` 指向当前 exe；失败回退创建启动文件夹 `.lnk`；禁用时清理两处；记录 `LastError` 供设置界面提示。

**验收**
- 快捷键触发任务；占用冲突不崩溃并有提示；禁用任务不响应。
- 自启动开关切换后注册表/快捷方式状态正确。

### 阶段 6：多语言

**要点**
- `Loc.T(key)` / `Loc.F(key, args)`：当前语言查找 → 简体中文/源键回退 → 插值。
- 语言选项：空字符串跟随系统 + zh-CN、zh-TW、en、ja、ko、de、fr；根据 `CultureInfo` 解析系统语言（如 `zh-Hant`→繁體中文，其余中文→简体中文）。
- 所有界面文案使用 `Loc.T/F`，不得硬编码；新增语言时同步字典并跑“所有 key 是否齐全、占位符是否一致、是否有重复/多余”的校验脚本。
- 保存设置后重建主窗口与托盘菜单并刷新字体。

**验收**
- 8 个选项下关键窗口均可切换并立即生效；无未翻译残留（除品牌名/命令示例外）；缺少 key 时回退中文不报错。

### 阶段 7：MCP 服务

**要点**
- 用 `TcpListener` 实现最小 HTTP/1.1：解析请求行/头、限制头 64KB、支持 Content-Length/chunked/Expect 100-continue、限制 body 4MB、正确返回 400/401/403/404/405/413。
- 仅接受 POST `/mcp`；JSON-RPC 单请求与批量请求；处理 `initialize`（返回协议版本、serverInfo 含版本、instructions）、`ping`、`tools/list`、`tools/call`、`notifications/*`→202。
- 权限开关过滤 `tools/list` 与 `tools/call` 双重校验。
- 认证：Basic（用户名任意/密码令牌）+ Bearer；比较使用固定时间比较；未启用则跳过。
- 工具实现：任务列表/日志读取（默认 512KB，最大 2MB）/启动停止重启/发送通知/增改删任务；严格校验必填字段与范围（如重试 1–3600、实例 1–99、日志 maxBytes 1024–2097152）。
- 线程安全：MCP 后台线程调用 `TaskManager` 时加锁/转 UI 线程（通知、需要 UI 的操作）。
- 配置修改后重启服务；启动失败不崩溃，托盘气泡或设置提示（如端口占用、绑定失败）。
- 客户端配置生成：注意 `0.0.0.0`→`127.0.0.1`、`::`→`[::1]`、IPv6 方括号、认证 Basic base64。

**验收**
- `curl` / PowerShell 调 `initialize` 返回版本；按权限开关增删工具；认证开启后无头返回 401、有头 200；强制边界测试 413/405/403/404。
- 通过 MCP 实际完成：查询任务、启动任务、读取日志、发送通知、新增/修改/删除任务。

### 阶段 8：打磨、测试与发布

**要点**
- 编写自动化 UI 测试工具或截图脚本：多语言界面渲染、200% DPI 布局、控件边界检查、按钮高度/位置检查、保存设置持久化检查、时间段规则单元测试、MCP 冒烟测试。
- 版本号三处同步；README/功能文档同步更新。
- `publish.cmd` 打包 exe + README；发布 zip 与 GitHub Release。
- 提交信息使用清晰中文/英文摘要，发布说明列出新增/修复。

**验收**
- 所有自动化检查通过；部署后 `Version=` 与 MCP `initialize` 版本一致；Git 工作区干净；Release 可下载。

### 阶段 9：迭代规范（AI 协作建议）

- 先问清需求歧义（如“通知图标闪烁”指系统托盘图标还是主窗口内图标），再动手。
- 小步修改、每步构建与回归；UI 改动必须截图/布局检查，尤其是高 DPI。
- 每次修改同步：代码 → 多语言字典 → README → 自动化测试 → 版本号（1.5.x 小版本递增）→ 构建发布部署 → 提交推送 → Release。
- 界面基于 WPF-UI 4.3.0；新增功能优先复用现有 `Ui`/`Dialogs`/`Loc`/`DataStore` 模式，托盘与热键互操作保持最小化。
- 不要破坏既有约束：单实例、托盘常驻、数据目录可重定向、按钮布局与 36px 对话框按钮规范、MCP 权限默认值、通知历史 200 条等。

---

## 6. 复刻时的关键坑与对策

| 坑 | 现象 | 对策 |
| --- | --- | --- |
| 高 DPI 缩放 | WinForms 与 WPF 单位/像素换算不一致导致控件被撑大或裁切 | 使用 WPF 设备无关像素与 `PerMonitorV2`；WinForms 互操作（图标/热键）单独封装；截图脚本按 DPI 等比放大渲染验证 |
| ComboBox 高度/文本 | WPF-UI ComboBox 与 TextBox 高度不一致或选中文本被裁切 | `Ui.Combo` 统一 36 逻辑像素高；时间选择器 `TimeField` 下拉宽至少 72 逻辑像素 |
| DataGrid 假横向滚动 | WPF DataGrid 星号列在 `Auto` 模式下因约 2–3px 测量误差始终显示滚动条 | `Ui.FitHorizontalScroll` 按列最小宽度总和 +28 判断切换 `Disabled`/`Auto` |
| WPF 托盘菜单 | `ContextMenu` 直接设置 `IsOpen` 时点击外部不关闭或抢焦点 | 用隐藏 1×1 宿主窗口、激活并 `SetForegroundWindow` 后以 `Placement=MousePoint` 打开 |
| 托盘图标闪烁 | 直接持续切换图标可能闪烁不自然或退出后异常 | 独立 Timer、透明空白 Icon 作为隐藏帧、结束后根据常驻级别/默认图标恢复；退出/清理时停止并释放 |
| 常驻通知与闪烁冲突 | 闪烁结束恢复错图标，或清除常驻后仍闪烁 | 清除常驻/打开主窗口以统一恢复逻辑，闪烁结束始终读取当前 `_persistentLevel` 决定图标 |
| 退出时后台线程崩溃 | MCP/任务回调在窗口释放后访问 UI | 统一 `Post` 检查 `_exiting`/`IsDisposed`，捕获 `ObjectDisposedException`/`InvalidOperationException`；先停 timer、关 MCP、杀任务、隐藏托盘 |
| 多实例与重试竞争 | 同时触发多次启动或重试，超过上限 | 所有启动路径统一走 `StartTask`，在锁内检查/占位实例；计划触发在上限时跳过 |
| 跨午夜时间段 | 22:00–08:00 判断错误 | 明确处理 `start <= end` 与 `start > end` 两种区间；起止相等视为全天 |
| MCP 端口/权限 | 重复监听失败、未授权工具泄露 | TcpListener 独占绑定；`tools/list` 与 `tools/call` 双重过滤；修改设置时先停止旧服务再启动新实例 |
| 中文乱码 | 日志/JSON/界面字符异常 | JSON 用 `UnsafeRelaxedJsonEscaping` 且 UTF-8；日志读取做 UTF-8 容错；语言切换重建字体 |
| 发布版本不一致 | 标题/关于/MCP 显示旧版本 | 版本以 `iCmd.csproj` 为源头，`AppInfo.Version` 读取程序集版本，发布前统一检查三处 |

---

## 7. 验收清单（可直接作为测试用例）

- [ ] 单实例：重复启动不产生第二个进程，并唤起已有主窗口。
- [ ] 启动后仅托盘图标，无任务栏窗口；关闭/最小化主窗口隐藏到托盘且无提示气泡。
- [ ] 任务增删改查、启用禁用、复制命令行、搜索筛选正常。
- [ ] 手动/间隔/每日/开机启动触发符合预期；下次运行时间展示正确。
- [ ] 无头日志按编码写入；有头不捕获日志；日志查看器自动刷新/清空限制正确。
- [ ] 超时终止、失败重试、停止全部实例、多实例上限行为正确。
- [ ] 全局快捷键注册、触发、冲突提示、禁用不注册正确。
- [ ] 三种通知级别、三个时间段模式、跨午夜、常驻通知、清除常驻、闪烁开关全部正确。
- [ ] 通知历史 200 条上限、筛选、详情、清空、未显示原因正确。
- [ ] 9 种语言切换即时生效，无缺失 key / 占位符不一致。
- [ ] 设置页三个选项卡保存后全部生效；自启动注册表/快捷方式回退可用。
- [ ] MCP initialize/tools/list/tools/call、权限开关、Basic/Bearer 认证、边界状态码、配置复制正确。
- [ ] 主窗口与对话框在 100%/200% 缩放截图检查通过：按钮行、36px 按钮、等高搜索筛选框、无裁切重叠。
- [ ] `publish.cmd` 产物存在；部署后版本与 MCP 版本一致；Git 提交推送与 Release 完成。

---

## 8. 版本演进摘要

| 版本 | 变更 |
| --- | --- |
| 1.3.x | 基础托盘任务管理、MCP 服务（0.0.0.0 独占绑定、Basic 认证、配置复制）、通知历史、自启动回退、打包规范 |
| 1.4.0 | 多语言界面、按级别常驻通知、执行前通知 |
| 1.4.1 | 工具栏自适应换行、高 DPI 尺寸修复、表格横向滚动 |
| 1.4.2 | “添加”按钮移至操作行首位并简化文案 |
| 1.4.3 | 操作按钮移到表格下方左对齐；编辑窗口保存/取消左对齐 |
| 1.4.4 | 对话框保存/取消独立一行靠右，顺序保存在前、取消在后，高度加倍 |
| 1.4.5 | 搜索框与筛选下拉框等高 |
| 1.4.6 | 对话框保存/取消按钮高度调整为 36 逻辑像素 |
| 1.5.0 | 通知到达时托盘图标闪烁及开关（设置 → 通知 → 通知服务 → 通知时闪烁托盘图标） |
| 1.5.1 | 新增完整功能清单与 AI 复刻开发指南文档，并补充 README 入口 |
| 1.5.2 | 应用图标改为透明背景的灰白命令行 `>_` 图标 |
| 1.5.3 | 全部界面改用 WPF + WPF-UI 4.3.0（Fluent Design）重写：主窗口、任务编辑、设置、日志、通知历史、自绘对话框与托盘/行右键菜单，保留全部功能、多语言、高 DPI 与数据兼容 |
| 1.5.4 | 应用图标颜色与线宽校准：改为参考图标的实心灰蓝色 `#B9C1CC`，线宽比例提升至约 17.2% 画布，保持原 `>_` 透明背景造型 |

> 后续修改在 1.5.x 内递增小版本号。

---

## 9. 给 AI 的通用提示词模板

```text
你是一名资深 Windows 桌面开发工程师。请在当前仓库中实现/修改以下功能：

【项目背景】
这是一个 .NET 10 WPF（WPF-UI 4.3.0 / Fluent Design）托盘后台任务管理器（iCmd），单实例常驻系统托盘，
支持任务调度、无头/有头进程、多实例、失败重试、全局快捷键、分级通知、
多语言、内置 HTTP MCP 服务。数据存储在 %APPDATA%\iCmd，支持 ICMD_DATA_DIR 覆盖。

【本次需求】
（在此描述需求。若有歧义，请先向我确认关键行为，例如位置/触发条件/默认值/持久化方式。）

【必须遵守】
1. 使用 .NET 10 WPF + WPF-UI 4.3.0；沿用现有 Ui/Dialogs/Loc/DataStore 模式，避免 XAML，保持界面由 C# 构建。
2. 所有界面文案使用 Loc.T / Loc.F，并同步更新全部语言字典（zh-TW/en/ja/ko/de/fr）。
3. 所有 UI 在 100%–200% DPI 下完整可见；
   对话框按钮 36 逻辑像素高、右对齐、保存/确定在前取消在后；主界面操作按钮在表格下方左对齐可换行。
4. 后台线程不要直接访问 UI 控件；退出时必须停止定时器/释放资源/终止相关进程。
5. 新设置必须写入 AppSettings，加载时带默认值并持久化；通知相关遵守现有级别/时间段/常驻规则。
6. 修改后执行构建、自动化测试/截图检查；补充或更新 README 与文档；版本号在 iCmd.csproj 中按 1.5.x 递增。
7. 最后汇总改动文件、验证结果与任何已知限制。
```
