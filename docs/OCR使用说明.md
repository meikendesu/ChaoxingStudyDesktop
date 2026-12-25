# 字体解密与图片文字 OCR

本应用已随发布包完整离线内置字体解密与 OCR 引擎，**无需单独安装本地 Tesseract 5，也不依赖外网 CDN**：

1. **混淆字体解密（优先）**：使用随包携带的 `Typr.min.js`、`Typr.U.min.js` 与 `Table.json` 解析页面混淆字体，将已完全解密的 `.font-cxsecret` 节点文本直接替换为明文并移除 `font-cxsecret` 类。
2. **字体/私用区 OCR 回退**：若存在 `Table.json` 未覆盖的字形或私用区字符，自动向题目帧注入内置 `html2canvas@1.4.1` 按实际字体截图，再交给隔离隐藏 WebView2 中的内置 `Tesseract.js@2.1.0`（WebAssembly + `chi_sim.traineddata.gz`）识别。
3. **图片题与图片选项 OCR**：对可见题目/选项 `<img>` 提取图像（跨域超星图片由原生端在主机白名单和 8 MB 限制内下载，旧版 `http://` 超星图片自动升级 HTTPS，不携带 Cookie 或模型密钥）后交由内置 `Tesseract.js@2.1.0`（`chi_sim`）识别并按原 DOM 位置回填，供已配置的 AI 求解。

## 内置离线资源清单（`Assets/vendor/`）

- `Typr.min.js`、`Typr.U.min.js`、`Table.json`：混淆字体解析与字形映射表。
- `html2canvas.min.js`：`html2canvas@1.4.1`。
- `tesseract.min.js`、`worker.min.js`、`tesseract-core.wasm.js`、`chi_sim.traineddata.gz`、`ocr-worker.html`：`Tesseract.js@2.1.0` 及其内嵌 WASM 核心与简体中文训练数据。

详细来源、许可证与 SHA-256 校验值见 `Assets/vendor/NOTICE.md`。

## 运行约束

- 首次触发 OCR 时会惰性初始化单个隐藏 WebView2 宿主并解压加载简体中文模型（约需数秒），随后常驻复用，不产生磁盘临时图片文件。
- 隔离 OCR 宿主仅允许访问本地离线虚拟主机 `https://study-desktop.local`，禁止任何外网导航。
- 识别结果按图片 SHA-256 缓存在内存中（最多 128 项）；每次自动答题轮次最多处理 16 项，余项下一轮继续。
- 只要识别出非空且不含私用区字符的文字即可交给后续 AI 求解；公式、示意图、复杂图文题仍建议人工核对。
