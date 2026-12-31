# 验证码桥（CodeBridge）

把 iPhone 收到的短信验证码自动送到 Windows 电脑的剪贴板。手机不用装 App，电脑上按 `Ctrl+V` 就能粘贴。

[下载最新版本](https://github.com/Jayfu3/codebridge/releases/latest) · [在线图文教程](https://jayfu3.github.io/codebridge/) · [教程源码](docs/guide.html) · [MIT License](LICENSE)

<p align="center">
  <img src="docs/app-preview.png" alt="验证码桥界面预览" width="680">
</p>
<p align="center"><sub>界面预览。截图中的地址和令牌是占位符，实际值来自你的电脑。</sub></p>

## 两种模式

| 场景 | 模式 | 前置条件 |
|---|---|---|
| 手机就在电脑旁边 | **本机同步（推荐）** | Windows“手机连接”（Phone Link）已连接 iPhone，保持蓝牙和“手机连接”运行 |
| 手机不在身边、或在不同网络 | **远程模式** | iOS 27；在 iPhone 上配置一次“通知”触发器自动化；手机锁屏且“信息”通知能够到达 |

两条路径可以同时开启。电脑端识别验证码后写入剪贴板、弹出通知，并在窗口“最近验证码”中保留最近几条（仅内存）。

## 下载与运行

从 [Releases](https://github.com/Jayfu3/codebridge/releases/latest) 下载 `CodeBridge-v1.0.0-win-x64.zip`，解压后运行 `验证码桥.exe`。

- Windows 10 / 11 x64，单文件、自包含，不需要安装 .NET。
- 当前构建没有代码签名；首次运行若出现 SmartScreen 提示，选择“更多信息 → 仍要运行”。
- 关闭主窗口只会隐藏到托盘；退出请右键托盘图标。可勾选“登录 Windows 时自动启动”。

## 本机同步（推荐）

1. 打开 Windows 的“手机连接”，把 iPhone 与电脑配对连接。
2. 运行 `验证码桥.exe`。顶部出现 **手机连接已接入 · 本地自动同步** 即已就绪。
3. 保持“手机连接”运行。验证码桥会读取其“短信”页的会话预览；收到新短信后，验证码会自动写入剪贴板并弹出通知。
4. 在任意输入框按 `Ctrl+V` 粘贴，或按 `Ctrl+Alt+O` 直接输入最近一条验证码。

要求 iPhone 在电脑附近、蓝牙连接正常，并且“手机连接”没有被关闭。应用通过 Windows UI Automation 读取“手机连接”窗口文本，不访问手机数据库。

## 远程模式（iOS 27 通知触发器 + 云端中继）

手机不在电脑旁时使用。iPhone 通过“快捷指令”的**通知触发器**把短信通知正文发送到云端中继；电脑主动建立出站连接接收，因此不需要公网 IP 或端口映射。已用 iPhone 18 Pro Max / iOS 27.3 实测，包括手机使用 5G 且 Windows“手机连接”已断开时。

> 不要用旧版教程里的“信息”触发器：它在当前 iOS 27.3 上实测不触发。远程模式必须使用下面的“通知”触发器，并先让“信息”的锁屏/横幅通知能够到达。

### 在 iPhone 上配置（一次性）

**1. 新建“通知”自动化**

打开“快捷指令 → 资料库 → 自动化”，点右下角 **＋**，在 App 分组中选择 **通知** 触发器；把 App 设为 **信息**，添加筛选条件 **信息 包含 验证码**。

| ① 选择“通知”触发器 | ② App 选“信息”，筛选“包含 验证码” |
|---|---|
| [![选择通知触发器](docs/images/guide-remote-01-trigger.jpg)](docs/images/guide-remote-01-trigger.jpg) | [![设置 App 与筛选条件](docs/images/guide-remote-02-filter.jpg)](docs/images/guide-remote-02-filter.jpg) |

**2. 添加“获取 URL 内容”动作**

在快捷指令中添加动作 **获取 URL 内容**：

| 设置 | 值 |
|---|---|
| URL | 电脑窗口“地址”一栏的完整内容（点“复制”粘贴） |
| 方法 | `POST` |
| 请求体 | `JSON`，添加两个文本字段 |
| `text` | 选择变量 **通知 → 正文** |
| `token` | 粘贴电脑窗口“令牌”一栏的完整内容 |

<p align="center">
  <img src="docs/images/guide-remote-03-action.jpg" alt="获取 URL 内容动作：POST、JSON、text 和 token 字段" width="760">
</p>
<p align="center"><sub>示例截图里的中继主题和令牌已打码；请填写你电脑上显示的实际值。</sub></p>

**3. 打开权限与自动化开关**

- 触发器设置中打开 **已启用**。
- 快捷指令详情（ⓘ）→ 隐私：打开 **锁定时允许运行**，并允许连接 `ntfy.sh`。
- 回到编辑器，点右下角 **▶** 手动运行一次，在提示框中允许“获取 URL 内容”连接 `ntfy.sh`。
- 返回“自动化”列表，确认“我收到信息的通知时”的开关是绿色。

| ④ 隐私：锁定时允许运行、允许 ntfy.sh | ⑤ 自动化列表：保持通知自动化开启 |
|---|---|
| [![隐私设置](docs/images/guide-remote-04-privacy.jpg)](docs/images/guide-remote-04-privacy.jpg) | [![自动化列表](docs/images/guide-remote-05-automation.jpg)](docs/images/guide-remote-05-automation.jpg) |

**4. 测试**

把 iPhone 锁屏，用另一台设备发一条内容包含“验证码”的短信（例如 `测试验证码 482913`）。电脑日志应出现“云端中继收到验证码”，剪贴板出现验证码，窗口“最近验证码”同步更新。

完整步骤、原理说明和排错见 **[在线图文教程](https://jayfu3.github.io/codebridge/)** 或 [docs/guide.html](docs/guide.html)（应用内“查看教程”打开的也是它）。应用内教程的图片会释放到数据目录的 `images` 文件夹。

> 远程模式的边界：它依赖“信息”通知到达。手机正打开“信息”会话、通知被关闭、通知预览被隐藏，或被专注模式/通知摘要拦截时，可能不触发。这是 iOS 通知机制的限制。

## 工作原理

```
本机同步
iPhone 短信 → 蓝牙 → Windows“手机连接” → “短信”页会话预览
   → 验证码桥读取并识别 → 写入剪贴板 + 托盘通知

远程模式
iPhone 短信 → “信息”通知到达 → 快捷指令 POST JSON {text: 通知正文, token}
   ├── 云端中继：HTTPS → ntfy → 电脑用 WSS 长连接接收
   └── 局域网直连：HTTP → 电脑内置小服务器 :8765/otp
   → 电脑识别验证码 → 写入剪贴板 + 托盘通知
```

- 中继消息和局域网请求都必须携带正确令牌；令牌在电脑端使用固定时间比较。
- 默认通过 ntfy 的 WebSocket 接口订阅：`<base>/<topic>/ws`。应用运行期间断线重连后会追补最近 5 分钟内的消息；启动时不会拉取旧缓存。
- 同一验证码在 8 秒内跨通道重复到达会被忽略。
- 局域网直连只接受回环、RFC1918 私网、链路本地和 Tailscale（`100.64.0.0/10`）来源；内置服务器有请求体、头部、超时和频率限制。

## 安全与隐私

- **短信内容不落盘**：电脑只把识别出的验证码保留在内存里；“最近验证码”最多显示 3 条（内存保留 20 条），退出即清空。日志只记录状态和长度，不含短信正文、验证码或令牌。
- **默认中继不是端到端加密**：默认使用 `https://ntfy.sh`，中继服务能看到 JSON（通知正文和令牌），并可能按服务规则暂存消息（ntfy.sh 默认最长 12 小时）。主题名相当于密码，请勿公开。
- **电脑校验令牌**：不知道令牌的人即使能向主题发布消息，电脑也会拒绝；但能读取该主题的人仍可能看到中继里暂存的消息。需要更强的隐私保护时，可自建 ntfy 或改用同一网络内的局域网直连。
- **配置保存在本机**：`%LOCALAPPDATA%\CodeBridge\config.json` 保存令牌和中继设置，请勿分享。
- **验证码会进入 Windows 剪贴板**：剪贴板历史或云同步可能留下副本；验证码通常几分钟内失效，请勿长期保存。
- **本机同步使用“手机连接”的界面文本**：验证码桥通过 Windows UI Automation 读取“手机连接”已经同步到电脑的会话预览，不读取手机短信数据库。

## 中继线路与自建

默认 `https://ntfy.sh`。托盘右键 → 云端中继线路可在内置线路间切换；切换服务器会重新生成主题，需要把界面上的新地址填回 iPhone 自动化。

内置线路：`https://ntfy.sh`、`https://ntf-ai.app`、`https://ntfy.envs.net`、`https://ntfy.mzte.de`、`https://ntfy.tedomum.fr`。

当前版本请求不带中继认证头，所以自建 ntfy 需要允许匿名发布/订阅（依靠随机主题 + 电脑端令牌）。部署 HTTPS 后，退出验证码桥，编辑 `%LOCALAPPDATA%\CodeBridge\config.json`，只改 `RelayBaseUrl`（需要的话再改 `RelayTopic`），保留 `Token`、`Port` 等其余字段，然后重启程序并更新 iPhone 自动化中的地址与令牌。

## 已知限制

- **远程模式依赖“信息”通知**：在 iPhone 18 Pro Max / iOS 27.3 上，“信息”触发器不触发，使用“通知”触发器后已实测通过。手机正在显示“信息”会话、通知被关闭或被专注模式/摘要拦截时可能不触发。
- **本机同步依赖“手机连接”**：需要已配对、保持运行且蓝牙连接正常。Windows 的辅助功能接口或“手机连接”界面更新后，预览文本的匹配规则可能需要调整。
- “手机连接”的会话预览可能把发出的消息也显示为最新一条；验证码桥只处理包含验证码关键词的 4–8 位数字，自己发送的含验证码格式内容可能被误判。
- 快捷指令自动化在锁屏、重启后首次解锁、低电量模式或系统更新后可能延迟或失效；这取决于 iOS。
- 公共中继由第三方维护，可达性和速度随地区/时间变化。某个线路不可用时请切换线路、改用自建中继或局域网直连。
- 仅支持 Windows x64；未提供安装器、代码签名或自动更新。
- `Ctrl+Alt+O` 无法向以管理员身份运行的窗口输入内容；`Ctrl+V` 不受影响。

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

嵌入资源包括应用图标、`docs/guide.html`、`docs/images/guide-remote-*.jpg`、旧版导入页 `docs/import.html` + `docs/qrcode.min.js` + `assets/shortcut/codebridge.shortcut`。教程图片在点击“查看教程”时释放到数据目录的 `images` 文件夹。`docs/import.html`、`shortcut/`、`tools/build_shortcut.py` 属于早期快捷指令导入流程的遗留文件，当前界面和教程不再使用。

## 测试

```powershell
# 单元/集成测试（验证码解析、HTTP 服务、relay 协议、URL 构造、手机连接解析）
dotnet run --project src\CodeBridge.Tests\CodeBridge.Tests.csproj

# 额外跑真实中继连接测试（可选）
$env:CODEBRIDGE_TEST_RELAY = 'https://ntfy.sh'
dotnet run --project src\CodeBridge.Tests\CodeBridge.Tests.csproj
```

测试程序不依赖第三方测试框架，包含本地 HTTP 服务认证、JSON/表单/纯文本请求体、重复消息、错误方法/路由、请求体过大、地址白名单，以及“手机连接”会话行解析。

## 项目结构

```
assets/                 应用图标、图标生成脚本和旧版导入资源
docs/guide.html         图文使用教程（应用内“查看教程”）
docs/images/            教程实机截图（使用教程引用）
docs/app-preview.png    README 界面预览（地址和令牌已替换为占位符）
shortcut/, tools/       早期快捷指令导入流程的遗留文件
src/CodeBridge.Core/    验证码识别、局域网 HTTP 服务、ntfy 中继订阅、relay 协议校验
src/CodeBridge.App/     WinForms 托盘程序（自绘界面、托盘菜单、剪贴板、热键、自启动）
                        PhoneLinkWatcher.cs 读取 Windows“手机连接”的短信会话预览
src/CodeBridge.Tests/   控制台测试程序
```

## 许可证与致谢

- 本项目代码采用 [MIT License](LICENSE)。
- 旧版导入页使用 [davidshimjs/qrcodejs](https://github.com/davidshimjs/qrcodejs)（MIT License）；许可声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
- 远程中继基于 [ntfy](https://ntfy.sh/) 的公开协议与服务。
- Windows“手机连接”和 iPhone“快捷指令”是 Microsoft / Apple 各自的产品；本项目与它们没有隶属或背书关系。

---

**状态**：在 Windows 11 x64 + iPhone 18 Pro Max / iOS 27.3 上验证了本机“手机连接”同步和远程通知触发器同步。其他 Windows / iOS 版本可能可用，但未逐一测试。
