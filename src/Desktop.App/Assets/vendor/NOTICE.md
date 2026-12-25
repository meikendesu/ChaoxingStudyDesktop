# 字体解密与内置离线 OCR 资源

仅在自动答题遇到混淆字体或图片题目时按需加载。所有脚本与简体中文识别模型均随应用离线打包，不依赖第三方在线 CDN，也无需单独安装本地 Tesseract 5。

| 文件 | 固定来源 | SHA-256 |
| --- | --- | --- |
| Typr.min.js | photopea/Typr.js 提交 `15aa12ffa6cf39e8788562ea4af65b42317375fb`，jsDelivr minified | `9F697390B0C605B227974FAD85DC5C66833EBCFBAC72DFFBC776F5888F73334A` |
| Typr.U.min.js | photopea/Typr.js 提交 `f4fcdeb8014edc75ab7296bd85ac9cde8cb30489`，jsDelivr minified | `5D33C1C0A81D69A635806A3650871E6C6EAA34E9BF5DD5EA9828ACD7F47B15D6` |
| Table.json | `https://chizhu-dl.github.io/font-decrypt/Table.json`，2026-10-21 固定快照 | `A7F0D85F12BC21094A976381E3E10C06C06AF4C97BB26CA70DFEFB8C0E10891F` |
| html2canvas.min.js | `html2canvas@1.4.1`，jsDelivr 官方发布包 | `E87E550794322E574A1FDA0C1549A3C70DAE5A93D9113417A429016838EAB8CB` |
| tesseract.min.js | `tesseract.js@2.1.0`，jsDelivr 官方发布包 | `FA8DACBDF152F01D1B9E5A5BA832D61672DD3A8F3C62431009779EED42B070A4` |
| worker.min.js | `tesseract.js@2.1.0/dist/worker.min.js`，jsDelivr 官方发布包 | `16CA360FCA793DA4DB99C89DC4DA1BB147490F8C8EC19EAEC862F822EA12E9B0` |
| tesseract-core.wasm.js | `tesseract.js-core@2.1.0/tesseract-core.wasm.js`（内嵌 WASM），jsDelivr 官方发布包 | `E8FEA05F0E64681A3F6CA5EAA86499211F74AF05B0B62C5E6CFBBEF5CF8CCE43` |
| chi_sim.traineddata.gz | `https://tessdata.projectnaptha.com/4.0.0/chi_sim.traineddata.gz` | `59388039851E4D1293D729C183FD8C1FA9BBBB959EED996E945024671E68C1D6` |
| ocr-worker.html | 本项目离线 OCR 隔离宿主页，加载上述本地 Tesseract.js 资源 | 随源码维护 |

许可证说明：
- 本项目主代码采用 [MIT License](../../../../LICENSE)。
- `Typr`、`html2canvas` 使用 MIT 许可（保留 `Typr-LICENSE.txt`）。
- `tesseract.js`、`tesseract.js-core` 与 `tessdata`（`chi_sim.traineddata.gz`）使用 Apache-2.0 许可。
- `Table.json` 上游未声明独立许可证，当前仅用于字形指纹兼容；对外再分发前请自行核对其使用条件。

资源已纳入源码，无须 npm/NuGet 安装。更新时须重新核验来源、哈希与版本兼容性。
