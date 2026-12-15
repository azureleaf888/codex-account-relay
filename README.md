# Codex 账号接力 (Codex Account Relay)

**电脑端 Codex 登录，无需手机验证码；同一台电脑多个账号一键切换，额度用完换号接着跑同一个任务。**

## 主打三点

1. **可以登录电脑端，无需手机验证码** — 走 OpenAI 官方设备码授权：在浏览器登录账号、填一次性码确认，桌面端直接登上，全程不用手机号。
2. **同一台电脑登录多个 Codex 账号，无需重复登录** — 每个账号授权一次永久存档，切换时自动保存最新登录状态，来回切不用再登。
3. **任务被额度不足卡住时，换号接着跑同一个任务** — 一键切到有额度的账号，打开原对话输入「继续」，不用重开对话、不用重新交代上下文。

| 主面板（浅色） | 主面板（深色） | 添加账号向导 | 设置 |
|---|---|---|---|
| ![主面板浅色](docs/screenshots/panel-light.png) | ![主面板深色](docs/screenshots/panel-dark.png) | ![添加账号向导](docs/screenshots/wizard.png) | ![设置](docs/screenshots/settings.png) |

## 它解决什么问题

1. **登录电脑端无需手机验证码** — 添加账号走 OpenAI 官方设备码授权：在任意浏览器登录账号、填一次性码确认，全程不碰手机号。
2. **同一台电脑多个账号，无需重复登录** — 每个账号授权一次永久存档，切换时自动保存最新登录状态，切回来不会失效。
3. **额度卡住换号接着跑** — 任务被额度不足卡住时一键换号，切换后原对话还在，输入「继续」接着干。
4. **插件导出的登录文件失效修复** — 导入已有登录文件时先体检；文件不完整（能登录、一干活就报错）时不直接拒绝，而是引导重新授权修复，坏文件绝不会被换进 Codex。
5. **额度一目了然** — 面板打开自动查每个账号 5 小时窗和周窗的剩余额度与刷新时间，切换前还会把原账号额度存成快照；查不到时显示上次记录，接力到哪个号不用猜。
6. **中文图形界面** — 悬浮球显示当前账号，点开是卡片式操作面板；浏览器里的操作步骤中英文对照标注，中文或英文界面的 ChatGPT 都能照着找。

## 怎么用

1. 下载 Release 里的 `CodexAccountRelay-v1.0.zip`，解压后双击 `CodexAccountSwitcher.exe`，桌面上会出现悬浮球；
2. 点悬浮球打开面板，点「添加账号」；
3. 按向导在浏览器里登录要添加的账号，填入一次性码确认；
   - 首次使用需在 ChatGPT 设置 / Settings → 账户安全与登录 / Security and login → 应用安全 / App security 区域打开「为 Codex、Excel、PowerPoint 和 Word 启用设备代码登录 / Enable device code sign-in for Codex, Excel, PowerPoint, and Word」开关（每个账号只开一次），向导里有直达按钮；
4. 账号自动进入列表。额度用完时，点目标账号的「切换此账号」；
5. Codex 会自动关闭并重新打开，打开原对话输入「继续」。

## 隐私与安全

- 所有登录文件只保存在本机（`%LOCALAPPDATA%\CodexAccountSwitcher`），不联网上传，不显示令牌内容；额度查询只向 `chatgpt.com` 官方接口发送该账号自己的登录状态；
- 只添加你自己的账号；登录文件等同于账号钥匙，不要发给任何人；
- 同一个账号在多台电脑上用，每台单独授权，不要把登录文件拷来拷去共用，令牌轮换会互相顶失效；
- 个别账号授权时可能弹出手机号验证，这是账号层面的验证，本工具无法绕过。

## 系统要求

- Windows 10/11，已安装 Codex 桌面版；
- 界面使用微软 WebView2 运行时，绝大多数 Windows 已内置；若缺少，打开应用时会提示并可一键打开微软官方下载页，安装 Evergreen Bootstrapper 后重新打开即可。

## 常见问题

- **杀毒软件报毒？** 本程序未购买代码签名证书，未签名的程序可能被个别杀毒软件误报。源码全部公开，可自行审阅，或用 `app/build.ps1` 自行编译（需 Windows 自带 csc 与 `app/lib` 里的 WebView2 SDK DLL）。
- **额度查不到？** 额度查询用的是 Codex 官方客户端的内部接口（未公开文档），接口变动时可能查不到，此时面板显示上次记录，切换功能不受影响。
- **切换会打断正在跑的任务吗？** 会。切换需要关闭并重启 Codex，请在任务空闲或额度用完时切换；切换后打开原对话输入「继续」即可。

## 说明

本工具与 OpenAI 无关。设备码登录是 OpenAI 官方功能；请遵守 OpenAI 服务条款，只管理你自己的账号。

---

# Codex Account Relay (English)

**Sign in to Codex on desktop without phone verification; switch between multiple accounts in one click and keep your task running when quota runs out.**

- Add accounts via OpenAI's official device-code sign-in — log in in any browser, enter the one-time code, no phone number needed. Bilingual (Chinese/English) step-by-step guidance matches both Chinese and English ChatGPT UIs.
- One-click relay: saves the current account, restarts Codex on the target account, reopen the same conversation and type "continue".
- Per-account quota display: remaining 5-hour and weekly quota with reset times, snapshotted before every switch.
- Imported login files are health-checked; incomplete files (e.g. plugin exports) are guided through re-authorization instead of failing with cryptic errors.
- All credentials stay on your machine. Nothing is uploaded.

Windows 10/11, Codex desktop app required. Not affiliated with OpenAI.
