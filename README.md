# 学习通助手（ChaoxingStudyDesktop）

[![Version](https://img.shields.io/badge/version-0.4.0-blue.svg)](#版本与发布)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6.svg)](#运行环境与快速开始)
[![Stack](https://img.shields.io/badge/.NET%2010-WPF%20%2B%20WebView2-512BD4.svg)](#从源码构建与验证)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

基于 **C# / .NET 10 / WPF / Microsoft Edge WebView2** 构建的学习通 Windows 原生桌面客户端（当前正式版 **v0.4.0**）。本软件定位于个人学习与复习辅助工具，所有登录会话、模型配置与离线识别资源均在本地运行。

> **使用声明**：本软件仅供个人已学课程复习、自测与学习研究使用，不得用于商业代刷、代考或任何违反所在学校与平台规范的场景；详见随附 [用户协议](src/Desktop.App/Assets/用户协议.txt) 与 [MIT License](LICENSE)。

---

## 核心特性

### 1. 多账号独立实例池（浏览器标签栏风格）
- **一账号一 WebView2 实例**（`AccountWebViewPool`）：共享单个 `CoreWebView2Environment`，默认配置沿用原有默认 Profile，新建配置使用独立命名 Profile（`cx-<id>`；不支持时自动降级独立 `userDataFolder`），Cookie、localStorage 与缓存完全隔离。
- **零重载瞬时切换**：新建配置在后台隐藏预热（`Visibility.Hidden`），切换账号仅切换显隐与前台焦点，不导航、不重载、不丢播放进度或 DOM 状态；同时按账户隔离自动答题缓存、完成追踪与进度计数。
- **资源边界与会话持久**：默认最多同时常驻 `AccountViewPolicy.MaxInstances = 6` 个实例，超出时按 LRU 释放最久未激活的后台实例并保存 Cookie 快照；超星/学习通会话 Cookie 采用 Windows DPAPI 加密保存（最长 7 天），重启自动恢复。
- **独立与共享配置**：每个配置拥有独立目录（`configurations/<id>/`）保存 `settings.json`、`task.json` 与加密 Cookie；AI 模型配置 `.env` 默认全局共享，也可在某配置下单独保存生成配置级 `.env`。

### 2. 音视频、文档与非视频任务点学习
- **音视频自动播放与容错**：
  - 统一支持 `<video>` 与 `<audio>`（含 Video.js 隐藏 `audio.vjs-tech` 容器与 `srcObject` 流），支持 **1x / 1.25x / 1.5x / 2x / 3x** 倍速（默认 2x）及可调完成阈值（默认 **91%**）。
  - 遇浏览器自动播放策略拦截时，自动定位并点击当前播放器可见播放按钮；坏媒体源最多重试 8 次、单次重载视频帧并在持续不可用时自动跳过继续后续任务。
  - 启动自动播放期间在顶层与嵌套 iframe 启用防暂停保护（捕获阶段拦截离屏 `mouseout`/`mouseleave`、窗口 `blur` 与 `visibilitychange`），同时尊重播放器手动暂停；点击「停止自动流程与播放」立即解除保护。
- **文档与非视频内容**：
  - 支持 PDF.js（分离 `#pageNumber`/`#numPages` 与 `#next` 图标按钮）、PPT 缩略图、旧版 `.imglook > .mkeRbtn` 禁用末页判定、平台 `.ans-job-finished` 标记、超星网盘 `/screen/v2/` 整页滚动（含 `/mooc-ans/screen/file` 重定向外层排除与延迟加载等待）以及单页不可滚动文档兜底。
  - 自动识别「学习目标 / 教学要求 / 阅读资料」等非视频任务点，短暂停留后推进。
- **任务点与章节调度**：
  - 当前标签页存在排在视频前的未完成文档或测验（如「1教学内容」PDF +「2预习视频」）时，先完成当前任务点再自动切换后续视频与其他任务点，不漏任务。
  - 达到音视频阈值且右侧目录确认整章完成、开启「章节完成后自动进入下一节」时优先跨章推进；跨章时优先尝试课程页「下一节」按钮，无变化时自动回退至 `#coursetree` 目录树推进。

### 3. 按课程执行自动流程
- 在概览页提供「按课程执行自动流程」，仅以**当前窗口已打开的、带章节任务点目录的课程页面**为起点，绝不擅自跳转页面。
- 网页代理基于页面结构严格区分 `course`（课程页面）、`study`（学习页面）、`catalog`（课程列表，适配新版 `mooc2-ans` 卡片去重）与 `other` 四类状态。
- 首次全量检查若已全部完成则直接弹窗提示；存在未完成任务点时自动打开首个未完成项并接续自动流程，连续两次确认全部完成后弹窗提示（含课程名与 `courseid`/`clazzid` 标识）并停止。

### 4. 题目识别、混淆字体解密与内置离线 OCR
- **混淆字体直接解密**：随包内置 `Typr.min.js`、`Typr.U.min.js` 与 `Table.json`（进程级缓存），自动跨文档查找 `.font-cxsecret` 字体源（支持原生 HTTPS 下载回退与旧版 `http://` 超星资源自动升级 HTTPS），还原字形后直接将完全解密的 `.font-cxsecret` 节点改写为明文并移除混淆类。
- **开箱即用内置离线 OCR**：随包离线打包 **`html2canvas@1.4.1` + `Tesseract.js@2.1.0`（内嵌 WASM 核心 + `chi_sim.traineddata.gz`）**，**无需另行安装本地 Tesseract 5，也不依赖外网 CDN**：
  - 未映射的 `.font-cxsecret` 与私用区字符通过 `html2canvas` 按页面实际字体截图后，送入隔离隐藏 WebView2 中的 `Tesseract.js` Worker 识别；
  - 题目与选项 `<img>` 按原 DOM 位置分别识别绑定（跨域超星图片由原生端在白名单与 8 MB 限制内下载，不携带 Cookie 或 API Key），不向磁盘写入临时图片文件。
  - 详见 [docs/OCR使用说明.md](docs/OCR使用说明.md) 与 [src/Desktop.App/Assets/vendor/NOTICE.md](src/Desktop.App/Assets/vendor/NOTICE.md)。
- **AI 辅助答题与提交核验**：
  - 内置 **15 个 OpenAI 兼容 Provider 预设**（智谱、DeepSeek、DeepSeek V4、通义千问、豆包、讯飞星火、Kimi、OpenAI、Google Gemini、Groq、硅基流动、零一万物、MiniMax、阶跃星辰、百川智能），接口地址与模型均可自定义。
  - 独立支持单选（`single`）、多选（`multiple`）、判断（`judge`）与普通/UEditor 富文本多空填空（`blank`），严格校验结构化 JSON 响应（格式错误每题最多自动纠正一次，无法确定返回空数组不编造）。
  - 保留用户已预先作答的题目，多题连续调用保持 **1.5 秒** 间隔；支持视频中途弹题（自动作答/关闭遮罩并恢复播放）、整卷浏览切换、题号栏与无侧栏「下一题」分页遍历、逐题保存与二次提交确认弹窗（兼容跨 iframe 父页弹窗及未答题提示阻断）。

### 5. 性能与稳定性（v0.4.0 实机优化）
- **启动提速约 40%**：内置 WebView2 运行时校验（`BrowserRuntime.Prepare`）改为多核并行加密级 SHA-256 校验与 128 KB 顺序扫描，冷/热校验提速 6×–10×。
- **消除子帧重复注入**：`StudyBrowser` 按值类型 `uint CoreWebView2Frame.FrameId` 追踪全部子帧，自动跳过空白/非学习子帧的重复脚本注入（常规轮询脚本注入字节减少约 67%），并在子帧 `NavigationCompleted` 后自动恢复识别；常规轮询默认关闭全 DOM 诊断扫描。

---

## 运行环境与快速开始

- **系统要求**：Windows 10 / 11 x64（不支持 32 位 Windows 或 Windows 7/8）。
- **便携版开箱即用**：完整发布包已自包含 **.NET 10 Desktop 运行时**、**微软固定版 WebView2 运行时（156.0.4314.58 x64）** 与 **离线字体/OCR 资源**，无需额外安装运行环境。

### 使用步骤
1. 从 Release 下载 `学习通助手-完整运行时-win-x64.zip`，完整解压到普通用户目录（请勿直接从 ZIP 内运行，保留同目录所有 DLL、`Assets/` 与 `WebView2Runtime/`）。
2. 双击 `学习通助手.exe` 启动，阅读并确认首次使用协议后，在左侧窗口登录 `https://i.chaoxing.com`。
3. 切换到右侧「设置」页，选择模型提供商并填写 HTTPS `chat/completions` 地址、模型标识与 API Key，点击「保存设置」即可生成本地 `.env`（也可参考 [.env.example](.env.example) 手动配置）。
4. 打开目标课程页面，在右侧「概览」页按需调整倍速与完成阈值，点击「开始自动播放」或「按课程执行自动流程」。

> **说明**：程序默认静音启动并禁用 WebView2 默认右键菜单，可在右侧顶部工具栏随时切换静音、后退、刷新或返回主页。

---

## 从源码构建与验证

### 开发环境
- Windows 10/11 x64
- .NET 10 SDK（未安装时可执行 `scripts/setup-sdk.ps1` 自动下载官方 SDK 并验证 SHA-512 至本地 `.tools/dotnet`，不修改系统 PATH）
- WebView2 Runtime（开发调试可用系统版，打包发布由 `scripts/setup-webview2.ps1` 自动准备固定版运行时）

### 常用命令

```powershell
# 1. 还原依赖（支持 --locked-mode 锁定传递依赖）
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 restore

# 2. 编译 Release 版本（开启 TreatWarningsAsErrors）
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 build

# 3. 运行核心单元测试（Desktop.Core.Tests，103 项用例）
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 test

# 4. 启动调试运行
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 run

# 5. 发布自包含便携目录至 artifacts/portable/current
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 publish

# 6. 发布并打包干净分发压缩包 artifacts/publish/学习通助手-完整运行时-win-x64.zip
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 package

# 7. 校验便携包完整性（运行时签名、逐文件 SHA-256、无敏感或测试残留）
powershell -ExecutionPolicy Bypass -File .\scripts\verify-portable.ps1 -Path artifacts/portable/current -AllowUserData
```

### 诊断与验收参数
- `学习通助手.exe --check-ai <结果文件绝对路径>`：读取 `.env` 向已配置模型发送一道公开算术题，仅输出 `{ Success, Model, Choices }`，不记录密钥。
- `学习通助手.exe --dump-page <数据目录> <目标URL> <输出文件>`：只读页面结构诊断，不触发播放、答题或提交。
- `学习通助手.exe --acceptance <结果文件绝对路径>`：启动正常窗口并持续输出脱敏的进度与操作计数。
- `scripts/dev.ps1 smoke` / `smoke -Published`：离线两阶段（`seed` / `verify`）WebView2 端到端回归，覆盖 59 组场景与内置 `html2canvas + Tesseract.js` OCR 实机测试。

### 主要依赖

| 依赖 | 版本 | 用途 |
| --- | --- | --- |
| `Microsoft.Web.WebView2` | `1.0.4258.31` | 嵌入式 Chromium 浏览器与跨帧控制 |
| `System.Security.Cryptography.ProtectedData` | `10.0.0` | Windows DPAPI 本地会话加密保护 |
| `Microsoft.NET.Test.Sdk` / `xunit` | `17.14.1` / `2.9.3` | 单元测试框架与执行器 |
| `Typr.js` / `html2canvas` / `Tesseract.js` | 内置离线 | 混淆字体解析与离线图片/字体 OCR（详见 [NOTICE.md](src/Desktop.App/Assets/vendor/NOTICE.md)） |

---

## 项目结构

```text
ChaoxingStudyDesktop/
├── LICENSE                         # MIT 开源许可证
├── README.md                       # 项目说明
├── .env.example                    # AI 模型配置模板
├── ChaoxingStudyDesktop.slnx       # .NET 10 解决方案
├── src/
│   ├── Desktop.Core/               # 纯业务逻辑：配置、AI 客户端、课程状态机、字体/OCR 评估、DPAPI 存储与运行时校验
│   └── Desktop.App/                # WPF 界面、AccountWebViewPool、BrowserHost、StudyBrowser、BrowserOcrEngine
│       └── Assets/
│           ├── study-agent.js      # 注入学习帧的轻量 DOM/媒体/题目代理
│           ├── 用户协议.txt         # 首次启动提示文本
│           └── vendor/             # 离线内置 Typr / Table.json / html2canvas / Tesseract.js / chi_sim
├── tests/
│   └── Desktop.Core.Tests/         # 103 项核心单元测试
├── scripts/                        # SDK 准备、构建、打包、校验与部署脚本
└── docs/                           # OCR 说明、便携版说明与历史阶段验收记录
```

---

## 数据目录与隐私安全

- **默认数据目录**：`%LOCALAPPDATA%/ChaoxingStudyDesktop/`（在项目工作区内运行便携版且存在已迁移资料时自动复用 `artifacts/client-data/`；独立目录且系统目录不可写时回退至程序旁 `data/`）。
- **本地文件清单**：
  - `.env`（优先读取 EXE 同目录，其次项目根目录）：AI 接口配置与明文 API Key。**切勿公开分享或提交至 Git**，分发压缩包严格排除 `.env`。
  - `BrowserProfile/`：WebView2 登录 Cookie、缓存与站点存储。
  - `session-cookies.bin` / `profile-cookies.bin`：仅针对超星/学习通域名的 DPAPI 加密会话快照（与当前 Windows 用户绑定）。
  - `profiles.json` / `settings.json` / `task.json` / `agreement.json`：多账号清单、播放设置、上次课程与协议确认状态（均不含密钥）。
- **安全边界**：
  - API Key 仅用于原生端发起 HTTPS AI 请求，不注入网页、不写入运行日志（日志自动脱敏已注册密钥与 `Bearer` 凭据）。
  - 内置 OCR 隔离 WebView2 仅允许访问本地虚拟主机 `https://study-desktop.local`，禁止任何外网导航。
  - 已取消顶层浏览域名白名单，仅限制为 `http://` / `https://`（拒绝 `javascript:` / `file:` 等协议），兼容各类高校 SSO 登录。

---

## 版本与发布

- **v0.4.0**（当前版本）：
  - 全面对齐核心学习与答题逻辑（视频中途弹题、坏源重试/重载/跳过、`srcObject`、PDF.js / 旧版 `.mkeRbtn` / 单页文档、学习目标与课程页「下一节」、已作答保留与 1.5s 节流、`judge` 独立题型与无侧栏分页）；
  - 切换为直接改写 `.font-cxsecret` DOM 解密与内置离线 `html2canvas@1.4.1 + Tesseract.js@2.1.0 (chi_sim)` OCR（不再需要外部安装 Tesseract 5）；
  - 完成实机只读诊断优化（多核并行运行时 SHA-256 校验、按 `FrameId` 追踪与非学习子帧去重注入、前置文档优先顺序、新版课程列表去重与旧版 `http://` 资源升级）；
  - 开源协议统一改为 **MIT License**。
- **v0.3.0**：多账号 WebView2 实例池、按课程执行自动流程、自包含 .NET 10 + 固定版 WebView2 便携发布。

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。第三方内置依赖的许可证与来源哈希详见 [src/Desktop.App/Assets/vendor/NOTICE.md](src/Desktop.App/Assets/vendor/NOTICE.md)。
