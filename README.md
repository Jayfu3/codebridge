# 验证码桥（CodeBridge）

**收到 iPhone 短信验证码后，自动放进 Windows 剪贴板。** 手机不用安装 App。推荐使用“中继模式”：手机不在电脑旁边、手机用流量而电脑用别的 Wi-Fi，也能把验证码送到电脑。

[下载最新版本](https://github.com/Jayfu3/codebridge/releases/latest) · [在线图文教程](https://jayfu3.github.io/codebridge/) · [教程源码](docs/guide.html) · [MIT License](LICENSE)

<p align="center">
  <img src="docs/app-preview.png" alt="验证码桥界面：顶部为推荐的中继模式，下面是备用的手机连接方案" width="680">
</p>
<p align="center"><sub>界面预览。截图中的地址和令牌是占位符，实际值来自你的电脑。</sub></p>

## 先看结论

- **手机不在电脑旁边** → 用 **中继模式（推荐）**。手机和电脑各自能上网即可，不需要在同一个 Wi-Fi，也不需要公网 IP。
- **手机就在电脑旁边** → 可以用 **手机连接（备用，更简单）**。不需要在手机上设置自动化，但要求手机靠近电脑、蓝牙和“手机连接”都保持运行。
- 两条路径可以同时开启；同一个验证码在 8 秒内只会处理一次。

## 推荐：中继模式

“中继”就是一个临时中转站。iPhone 弹出“信息”通知后，自动化会把通知正文发到中转站；电脑主动去取回来，识别验证码并复制到剪贴板。**不需要解锁手机，也不需要点开短信。**

- 只转发“信息”通知中包含 **验证码** 三个字的通知正文。
- 默认中继是 `https://ntfy.sh`，不用注册账号。**传输过程有 HTTPS 加密，但中继服务器能看到验证码和令牌，它不是端到端加密。** 详见 [安全与隐私](#安全与隐私)。
- 已用 iPhone 18 Pro Max / iOS 27.3 实测；手机使用 5G、Windows“手机连接”已断开时仍能收到。

### 配置前准备

1. iPhone 是 **iOS 27**（设置 → 通用 → 关于本机）。旧系统请看下面的[备用方案](#备用手机连接手机在电脑旁边)。
2. Windows 10 / 11 电脑能上网，并已打开 `验证码桥.exe`。
3. iPhone 的“信息”通知已开启：设置 → 通知 → 信息 → 允许通知、锁屏显示、显示预览。
4. 大约 10 分钟，期间手机和电脑都在手边。

### 第一步：电脑上打开验证码桥

运行 `验证码桥.exe`，窗口顶部出现 **云端中继在线** 就可以继续。窗口最上面的“远程中继 · 推荐（任意网络）”卡片里有 **地址** 和 **令牌**；它们分别填进 iPhone 自动化里，填到哪项就从电脑复制哪项，避免剪贴板被覆盖。

<p align="center">
  <img src="docs/images/guide-app-ui.jpg" alt="验证码桥窗口：远程中继卡片包含地址和令牌" width="680">
</p>
<p align="center"><sub>电脑窗口示意；截图中的地址和令牌是占位符。</sub></p>

- **地址** = 发到哪里，填进“获取 URL 内容”的 URL 栏。
- **令牌** = 随机暗号，填进同一个动作里名为 `token` 的字段。
- 地址和令牌都相当于密码，不要发给别人。若在电脑上点了“换地址”或“重新生成令牌”，手机上的值也要同步更新。

### 第二步：在 iPhone 上设置通知自动化（只需一次）

下面的截图来自 iOS 27.3 实机；不同小版本可能略有差异，认准关键名称即可。截图中的地址主题和令牌已打码。

**① 新建自动化，选择“通知”触发器**

打开“快捷指令”→“自动化”→ 点 **＋**；在触发器列表的 **App** 分组中点 **通知**（红色铃铛）。**不要选旧教程里的“信息”触发器**，它在 iOS 27.3 上实测不触发。

| ① 选择“通知”触发器 | ② App 选“信息”，筛选“包含 验证码” |
|---|---|
| [![选择通知触发器](docs/images/guide-remote-01-trigger.jpg)](docs/images/guide-remote-01-trigger.jpg) | [![设置 App 与筛选条件](docs/images/guide-remote-02-filter.jpg)](docs/images/guide-remote-02-filter.jpg) |

把 App 设为 **信息**，添加筛选条件 **信息 包含 验证码**。

**② 添加“获取 URL 内容”动作**

在自动化编辑页点“添加操作”，搜索 **获取 URL 内容**，然后按下面填写：

| 位置 | 怎么填 |
|---|---|
| URL | 点输入框；回电脑点“地址”右边的**复制**，回手机粘贴 |
| 方法 | 选 `POST` |
| 请求体 | 选 `JSON` |
| 添加字段 `text` | 点“添加新字段”→“文本”；左边“键”写 `text`，右边值选择变量 **通知 → 正文** |
| 添加字段 `token` | 再添加一个文本字段；键写 `token`，值粘贴电脑上的**令牌** |

<p align="center">
  <img src="docs/images/guide-remote-03-action.jpg" alt="获取 URL 内容动作：POST、JSON，字段 text 和 token" width="760">
</p>
<p align="center"><sub>动作设置示例。图中的中继主题和令牌已打码，请填写电脑上显示的实际值。</sub></p>

**③ 打开权限并启用**

1. 触发器设置中确认 **已启用** 打开，其他开关保持默认。
2. 快捷指令详情（ⓘ）→ 隐私：打开 **锁定时允许运行**，并允许访问 `ntfy.sh`。
3. 在编辑器点右下角 **▶** 手动运行一次；首次会问是否允许“获取 URL 内容”连接 `ntfy.sh`，点**允许**。手动运行只是授权，不会产生验证码。
4. 返回“自动化”列表，确认 **我收到信息的通知时** 的总开关是绿色。

| ④ 隐私：锁定时允许运行、允许 ntfy.sh | ⑤ 自动化列表：通知自动化为开启状态 |
|---|---|
| [![隐私设置](docs/images/guide-remote-04-privacy.jpg)](docs/images/guide-remote-04-privacy.jpg) | [![自动化列表](docs/images/guide-remote-05-automation.jpg)](docs/images/guide-remote-05-automation.jpg) |

### 第三步：锁屏测试

1. 保持电脑上的验证码桥运行。
2. 把 iPhone **锁屏**，不要打开“信息”。
3. 用另一部手机发一条包含“验证码”的短信，例如 `测试验证码 482913`。看到通知后不用点开。
4. 等几秒：电脑右下角应出现 **验证码已复制 · 482913**，窗口“最近验证码”也会出现；在电脑任意输入框按 `Ctrl+V` 可粘贴出 `482913`。

没有反应时，请看下面的[出问题怎么办](#出问题怎么办)。

> 远程模式的边界：它依赖“信息”通知到达。正在打开“信息”会话、通知被关闭、预览被隐藏，或被专注模式/通知摘要拦截时可能不触发。这是 iOS 通知机制的限制。

### 短信只写 code、OTP、校验码，也能收吗？

电脑端能识别 `code`、`verification code`、`OTP`、`passcode`、`2FA`，以及“校验码”“动态码”“安全码”等常见写法。但 iPhone 这边的默认筛选条件只写了“验证码”，所以**只含其他关键词的短信目前不会触发**。

iOS 27 的通知自动化里，多条筛选条件必须**同时满足**，不能写“或”，所以不能直接在同一自动化里再加一条 `信息 包含 code`。需要的话，保留现有自动化，再按第二步新建一条：触发器照旧，筛选条件改为 **信息 包含 code**，动作、地址、令牌、隐私权限都相同，并打开总开关。需要 `OTP` 短信时再加一条筛选“信息 包含 OTP”的自动化。

同一条短信同时包含多个关键词时可能触发两次，电脑会忽略 8 秒内相同的验证码。注意：新筛选会把所有含 `code` 的短信通知发到中继（包括推广短信）；电脑只复制真正的验证码。详细说明见[在线教程的“其他关键词”](https://jayfu3.github.io/codebridge/#other-keywords)。

完整的、更易懂的图文步骤见 **[在线图文教程](https://jayfu3.github.io/codebridge/)** 或 [docs/guide.html](docs/guide.html)。应用内“查看教程”打开的也是它。

## 下载与运行

从 [Releases](https://github.com/Jayfu3/codebridge/releases/latest) 下载 `CodeBridge-v1.0.1-win-x64.zip`，解压后运行 `验证码桥.exe`。

- Windows 10 / 11 x64；单文件、自包含，不需要安装 .NET。
- 当前构建**没有代码签名**；首次运行若出现 SmartScreen 提示，选择“更多信息 → 仍要运行”。
- 当前版本只支持 Windows x64；未提供安装器或自动更新。
- 关闭主窗口只是缩到托盘；右键托盘图标可以退出。可勾选“登录 Windows 时自动启动”。
- 应用内“查看教程”会把教程和图片释放到数据目录；压缩包内也附带了可独立打开的 `使用教程.html` 和 `images` 文件夹。

## 备用：手机连接（手机在电脑旁边）

如果 iPhone 就在电脑旁，或者你暂时不想在手机上设置自动化，可以使用 Windows 自带的 **手机连接（Phone Link）**。它不需要任何 iPhone 侧设置。

1. 在电脑上打开“手机连接”（验证码桥的“手机连接 · 备用”卡片里有“打开手机连接”按钮）。
2. 按提示配对 iPhone，保持手机靠近、蓝牙开启，且“手机连接”保持运行。首次可能需要登录 Microsoft 账户。
3. 保持验证码桥运行。它会自动读取“手机连接”已经同步到电脑的短信会话，自动复制验证码。
4. 发一条新短信测试；电脑剪贴板出现验证码即成功。

这条路径的限制：手机必须在电脑附近、蓝牙不能断、“手机连接”不能退出。**手机不在身边时，请用中继模式。**

## 以后每次怎么用

- 电脑保持开机，验证码桥在托盘运行；手机在哪里都可以，只要能联网并弹出“信息”通知。
- 收到含“验证码”的短信通知后，数字会自动进入剪贴板；按 `Ctrl+V` 粘贴，或按 `Ctrl+Alt+O` 让程序把最近验证码输入当前窗口（管理员权限窗口可能不接受模拟按键）。
- “最近验证码”只存在内存里，最多保留 20 条、显示最近 3 条，退出即清空。
- 程序关闭或电脑关机期间**不会补收旧通知**；下次先确认程序在运行，再用新短信测试。
- 修改了地址或令牌后，必须在 iPhone 的“获取 URL 内容”里同步修改。
- 默认自动化只筛选“验证码”三个字。需要英文 `code` / `OTP` 或“校验码”“动态码”等关键词时，要另建一条筛选对应关键词的自动化，不能直接在同一条件里加“或”；见上文[其他关键词说明](#短信只写-codeotp校验码也能收吗)。

## 安全与隐私

### 中继模式是否安全？

- **传输过程是加密的**：iPhone 到 ntfy 使用 HTTPS，电脑到 ntfy 使用 WSS，普通的 Wi-Fi 监听者或运营商看不到内容。
- **但中继服务器本身能看到明文**：默认的 `https://ntfy.sh` 是第三方公共服务，会收到通知正文和 `token`；ntfy.sh 还可能把消息暂存最长约 12 小时。也就是说，它是 **HTTPS 传输加密，不是端到端加密**。
- **随机地址不是强认证**：地址（中继主题）相当于密码；拿到地址的人虽然不知道令牌时无法让电脑接受伪造消息，但可能读到中继里暂存的内容。请把地址和令牌都当成密码，不要公开。
- **不要用它转发高敏感账户的验证码**（尤其是银行、支付、主账号）。真的在意时，请使用更私密的方式。

### 想更安全，可以怎么做？

- **手机在电脑旁时用备用“手机连接”**：不经过云端中继，内容通过本机同步和蓝牙路径读取。
- **不想让 ntfy 留存消息**：在 iPhone 的“获取 URL 内容”动作里展开 **头部**，添加一行 `Cache` = `no`。ntfy 不会缓存这条消息；但中继服务器在转发当时仍然能看到内容。应用本身不依赖历史缓存。
- **自建 ntfy（HTTPS）**：把中继换成自己控制的服务器；见下面的[中继线路与自建](#中继线路与自建)（这一项目前仍需允许匿名发布/订阅，靠随机主题 + 电脑端令牌）。
- **加密直连（Tailscale，进阶）**：在 Windows 和 iPhone 上安装 Tailscale 并登录同一账号；在验证码桥“地址”处点“换地址”，选择以 `100.` 开头的 Tailscale 地址；把 iPhone 自动化的 URL 改成这个地址，令牌保持不变。Tailscale 使用 WireGuard 加密，手机和电脑之间的内容不经过云端中继。该方案需要额外安装和防火墙设置，本次发布没有单独验证；适合愿意自己配置的人。
- **真正的端到端加密尚未内置**：本版本没有实现。要在公共中继上做到中继服务器也看不到内容，通常需要额外安装提供加密动作的第三方 App、改造 iPhone 自动化，并在电脑端加入解密；这会明显增加配置复杂度。
- 电脑端不会把短信正文写入磁盘；日志只写状态和长度，不写验证码、令牌或正文。验证码会留在 Windows 剪贴板，剪贴板历史/云同步可能保存副本。
- 备用“手机连接”模式通过 Windows UI Automation 读取“手机连接”窗口的短信预览，不读取手机数据库，也不需要给 iPhone 安装 App。

## 出问题怎么办

1. **看电脑**：验证码桥在运行吗？顶部是“云端中继在线”吗？电脑能上网吗？如果网络未连接，重开软件，或右键托盘图标换一个中继线路（换线路后要更新 iPhone 自动化里的地址和令牌）。
2. **看 iPhone 通知**：收到测试短信时手机锁屏了吗？有没有弹出“信息”通知？关闭专注模式；在 设置 → 通知 → 信息 里确认允许通知、锁屏显示和显示预览。
3. **检查自动化**：快捷指令 → 自动化 → “我收到信息的通知时”总开关是否绿色？点进去，触发器是否为“通知”、App 是否为“信息”、筛选是否为“信息 包含 验证码”、“已启用”是否打开。
4. **检查动作**：URL 是否等于电脑“地址”？`token` 是否等于电脑“令牌”？是否选的是 POST + JSON，`text` 是否为“通知 → 正文”？如果电脑上换过地址/令牌，这里必须同步更新。
5. **检查权限**：ⓘ → 隐私 → “锁定时允许运行”和 `ntfy.sh` 访问是否打开；第一次手动运行时要允许联网。
6. **检查系统状态**：手机重启后需要解锁一次；低电量/专注模式可能延迟通知；iOS 更新后可能需要重新确认权限。
7. **检查短信关键词**：测试短信必须包含“验证码”三个字；平台若使用 `code`、`OTP`、“校验码”等其他关键词，请按[其他关键词说明](#短信只写-codeotp校验码也能收吗)另建自动化，而不是在同一筛选里追加条件。
8. **需要日志**：右键托盘图标 → 打开数据文件夹 → `bridge.log`。日志不含正文、验证码和令牌；求助时不要公开发送地址或真实验证码。

更多逐项示例和小问题，见[在线教程的“出问题怎么办”](https://jayfu3.github.io/codebridge/#faq)。

## 工作原理

```
中继模式（推荐）
iPhone 短信 → “信息”通知到达 → 快捷指令 POST JSON {text: 通知正文, token}
   ├── 云端中继：HTTPS → ntfy → 电脑用 WSS 长连接接收
   └── 局域网 / Tailscale 直连：HTTP → 电脑内置服务器 :8765/otp
   → 电脑识别验证码 → 写入剪贴板 + 托盘通知

本机同步（备用）
iPhone 短信 → 蓝牙 → Windows“手机连接” → “短信”页会话预览
   → 验证码桥读取并识别 → 写入剪贴板 + 托盘通知
```

- 本机同步通过 Windows UI Automation 读取“手机连接”窗口里的短信会话列表项；启动时把已有会话作为基线忽略，之后只处理新增或改变的预览。
- 中继消息和局域网请求都必须是 JSON，并携带正确令牌；令牌在电脑端使用固定时间比较。
- 默认通过 ntfy 的 WebSocket 接口订阅：`<base>/<topic>/ws`。程序运行期间断线重连后会追补最近 5 分钟内的消息；启动时不拉取旧缓存；同一验证码在 8 秒内跨通道重复到达会被忽略。
- 局域网直连只接受回环、RFC1918 私网、链路本地和 Tailscale（`100.64.0.0/10`）来源；内置服务器有请求体、头部、超时和频率限制。

## 中继线路与自建

默认：`https://ntfy.sh`。托盘右键 → **云端中继线路** 可在以下内置线路间切换：

| 名称 | 地址 |
|---|---|
| ntfy.sh（官方） | `https://ntfy.sh` |
| ntf-ai.app | `https://ntf-ai.app` |
| ntfy.envs.net | `https://ntfy.envs.net` |
| ntfy.mzte.de | `https://ntfy.mzte.de` |
| ntfy.tedomum.fr | `https://ntfy.tedomum.fr` |

切换服务器会重新生成中继主题，旧地址立即失效；需要把界面上的新地址和令牌填回 iPhone 自动化。也可以只换主题。

当前版本请求不带中继认证头，所以自建 ntfy 需要允许匿名发布/订阅（依靠随机主题 + 电脑端令牌）。步骤：

1. 在手机和电脑都能访问的机器上部署 [ntfy](https://docs.ntfy.sh/install/) 并启用 HTTPS。
2. 退出验证码桥，编辑 `%LOCALAPPDATA%\CodeBridge\config.json`，只改 `RelayBaseUrl`（需要的话再改 `RelayTopic`），**保留 Token、Port 等其余字段**：
   ```json
   {
     "Token": "保留原来的令牌",
     "Port": 8765,
     "RelayBaseUrl": "https://ntfy.example.com",
     "RelayTopic": "cb你的随机主题"
   }
   ```
3. 重新启动程序，用界面上的新地址更新 iPhone 自动化。

## 已知限制

- **中继模式依赖“信息”通知**：手机正在显示“信息”会话、通知被关闭或被专注模式/摘要拦截时可能不触发。已用 iPhone 18 Pro Max / iOS 27.3 的“通知”触发器验证；旧“信息”触发器不工作。
- **中继模式不是端到端加密**：默认中继能读取通知正文和令牌；高敏感场景请使用备用本机模式、自建中继或 Tailscale 直连。
- **本机同步依赖“手机连接”**：需要已配对、保持运行且蓝牙连接正常；Windows UI Automation 界面更新后可能需要调整解析规则。
- “手机连接”的会话预览可能把发出的消息也显示为最新一条；验证码桥只处理包含验证码关键词的 4–8 位数字，自己发送的含验证码格式内容可能被误判。
- 快捷指令自动化在锁屏、重启后首次解锁、低电量模式或系统更新后可能延迟或失效；这取决于 iOS。
- 公共中继由第三方维护，可达性和速度随地区/时间变化；某些网络可能访问不到，请切换线路或自建。
- 仅支持 Windows x64；无代码签名、安装器或自动更新。

## 从源码构建

需要 [.NET 9 SDK](https://dotnet.microsoft.com/download)（Windows）。本机同步需要 WPF 的 UI Automation 引用，因此工程开启 `<UseWPF>true</UseWPF>`；发布产物仍是单文件 exe。

```powershell
# 调试构建
dotnet build src\CodeBridge.App\CodeBridge.App.csproj -c Release

# 单文件发布
dotnet publish src\CodeBridge.App\CodeBridge.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -p:IncludeNativeLibrariesForSelfExtract=true -o dist\publish
# 产物为 CodeBridge.exe，可改名验证码桥.exe
```

嵌入资源包括应用图标、`docs/guide.html`、`docs/images/guide-*.jpg`、旧版导入页 `docs/import.html` + `docs/qrcode.min.js` + `assets/shortcut/codebridge.shortcut`。教程图片在点击“查看教程”时释放到数据目录的 `images` 文件夹。

`docs/import.html`、`shortcut/` 和 `tools/build_shortcut.py` 属于早期快捷指令导入流程的遗留文件；当前界面和教程不再使用它们。

## 测试

```powershell
# 单元/集成测试（验证码解析、HTTP 服务、relay 协议、URL 构造、手机连接解析）
dotnet run --project src\CodeBridge.Tests\CodeBridge.Tests.csproj

# 额外跑真实中继连接测试（可选）
$env:CODEBRIDGE_TEST_RELAY = 'https://ntfy.sh'
dotnet run --project src\CodeBridge.Tests\CodeBridge.Tests.csproj
```

测试程序不依赖第三方测试框架，包含本地 HTTP 服务认证、JSON/表单/纯文本请求体、重复消息、错误方法/路由、请求体过大、地址白名单，以及“手机连接”会话行解析。当前测试数为 104 条（不包含真实中继连接测试）。

## 项目结构

```
assets/                 应用图标、图标生成脚本和旧版导入资源
docs/guide.html         图文使用教程（应用内“查看教程” / GitHub Pages）
docs/images/            教程实机截图
docs/app-preview.png    README 界面预览（地址和令牌已替换为占位符）
shortcut/, tools/       早期快捷指令导入流程的遗留文件
src/CodeBridge.Core/    验证码识别、局域网 HTTP 服务、ntfy 中继订阅、relay 协议校验
src/CodeBridge.App/     WinForms 托盘程序（自绘界面、托盘菜单、剪贴板、热键、自启动）
                        PhoneLinkWatcher.cs 读取 Windows“手机连接”的短信会话预览
src/CodeBridge.Tests/   控制台测试程序
```

## 许可证与致谢

- 本项目代码采用 [MIT License](LICENSE)。
- 旧版导入页使用 [davidshimjs/qrcodejs](https://github.com/davidshimjs/qrcodejs)（MIT License）；声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
- 中继基于 [ntfy](https://ntfy.sh/) 的公开协议与服务；直连方案可选择 [Tailscale](https://tailscale.com/)。
- Windows“手机连接”和 iPhone“快捷指令”是 Microsoft / Apple 各自的产品；本项目与它们没有隶属或背书关系。

---

**状态**：在 Windows 11 x64 + iPhone 18 Pro Max / iOS 27.3 上验证了中继模式和备用“手机连接”同步。Tailscale 加密直连和自建中继需要自行配置，本次发布未单独验证；端到端加密未内置。
