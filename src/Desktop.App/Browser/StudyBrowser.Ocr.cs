using System.IO;
using System.Net.Http;
using System.Text.Json;
using Desktop.Core;

namespace Desktop.App.Browser;

public sealed partial class StudyBrowser
{
    private static readonly Lazy<string> Html2CanvasScript = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "vendor", "html2canvas.min.js");
        if (!File.Exists(path)) return "";
        var source = File.ReadAllText(path);
        // 隔离 AMD/CommonJS 导出并保护页面原有的 window.html2canvas。
        return "if (!window.__studyHtml2Canvas) { (() => { const __prev = window.html2canvas; const module = undefined, exports = undefined, define = undefined;\n"
            + source
            + "\nwindow.__studyHtml2Canvas = window.html2canvas || globalThis.html2canvas; if (__prev !== undefined) window.html2canvas = __prev; })(); }\n";
    });
    public string OcrDiagnostic { get; private set; } = "尚未识别";
    private sealed record OcrTask(string Id, string Source, string Data, string Url);

    private static string Html2CanvasInjector() => Html2CanvasScript.Value;

    private static bool TryDecodeDataImage(string dataUrl, out byte[] bytes)
    {
        bytes = [];
        if (!dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return false;
        var marker = dataUrl.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return false;
        bytes = Convert.FromBase64String(dataUrl[(marker + 8)..]);
        return bytes.Length > 0;
    }

    public async Task PrepareOcrAsync(IOcrEngine engine, CancellationToken cancellation)
    {
        var candidates = await ReadAsync(cancellation);
        var version = revision;
        var injector = Html2CanvasInjector();
        // 原脚本在题干仍为混淆字形/私用区字符或图片题时走 html2canvas + Tesseract.js OCR 回退。
        foreach (var frame in candidates.Where(frame => frame.Snapshot.Questions.Any(q => q.Issue is "font" or "image" or "private-use")))
        {
            var document = JsonSerializer.Serialize(frame.Snapshot.DocumentId);
            // 与原脚本一致：先用 html2canvas 按页面实际渲染字体截取混淆字体/私用区文本区域，再交给内置 Tesseract.js 识别。
            if (injector.Length > 0 && frame.Snapshot.Questions.Any(q => q.Issue is "font" or "private-use"))
            {
                cancellation.ThrowIfCancellationRequested();
                if (revision != version) throw new OperationCanceledException();
                capturingOcrSnapshots++;
                try
                {
                    var startStatus = await Execute(frame.Frame,
                        injector + $"window.__studyDesktop?.startOcrSnapshots({document}, 16, []) ?? 'none'")
                        .WaitAsync(TimeSpan.FromSeconds(10), cancellation);
                    if (startStatus == "\"loading\"")
                    {
                        for (var wait = 0; wait < 100; wait++)
                        {
                            await Task.Delay(100, cancellation);
                            if (revision != version) throw new OperationCanceledException($"OCR 截图期间页面变更({lastRevisionSource})");
                            var stateRaw = await Execute(frame.Frame, "window.__studyDesktop?.ocrCaptureResult() ?? null")
                                .WaitAsync(TimeSpan.FromSeconds(5), cancellation);
                            using var stateDoc = JsonDocument.Parse(stateRaw);
                            if (stateDoc.RootElement.ValueKind != JsonValueKind.Object) break;
                            var status = stateDoc.RootElement.TryGetProperty("status", out var s) ? s.GetString() : "";
                            if (status != "loading") break;
                        }
                    }
                }
                finally { capturingOcrSnapshots--; }
            }

            var attempted = new HashSet<string>();
            // 每轮限制工作量，未识别的图片继续保持阻塞，下次轮询补齐。
            for (var count = 0; count < 16; count++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (revision != version) throw new OperationCanceledException();
                var skip = JsonSerializer.Serialize(attempted);
                var raw = await Execute(frame.Frame, $"window.__studyDesktop?.snapshot().documentId === {document} ? window.__studyDesktop.ocrTasks(1,{skip}) : []")
                    .WaitAsync(TimeSpan.FromSeconds(5), cancellation);
                if (raw.Length > 12 * 1024 * 1024) { OcrDiagnostic = "图片过大，暂不识别"; break; }
                var task = JsonSerializer.Deserialize<OcrTask[]>(raw, json)?.FirstOrDefault();
                if (task is null) break;
                attempted.Add(task.Id);
                try
                {
                    byte[] bytes;
                    if (TryDecodeDataImage(task.Data, out var decoded))
                        bytes = decoded;
                    else if (FontFileClient.TryNormalizeAllowed(task.Url, out var url))
                        bytes = await new FontFileClient(fontHttp).DownloadAsync(url, cancellation);
                    else { OcrDiagnostic = "图片不可读取，已保留待处理状态"; continue; }

                    var result = await engine.RecognizeAsync(bytes, cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    if (revision != version) throw new OperationCanceledException();
                    if (!result.Usable) { OcrDiagnostic = "OCR 未识别出有效文字，已保留待处理状态"; continue; }
                    var args = string.Join(',', document, JsonSerializer.Serialize(task.Id), JsonSerializer.Serialize(task.Source), JsonSerializer.Serialize(result.Text));
                    var applied = await Execute(frame.Frame, $"window.__studyDesktop?.applyOcr({args}) === true")
                        .WaitAsync(TimeSpan.FromSeconds(5), cancellation);
                    OcrDiagnostic = applied == "true"
                        ? $"内置 Tesseract.js OCR 已绑定（置信度 {result.Confidence:0.#}%）"
                        : "题目图片已经变化，已丢弃旧 OCR 结果";
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && revision == version)
                { OcrDiagnostic = "OCR 超时，已保留待处理状态"; }
                catch (Exception error) when (error is InvalidOperationException or System.IO.IOException or HttpRequestException or FormatException)
                {
                    OcrDiagnostic = error is InvalidOperationException ? error.Message : "内置 OCR 引擎或图片不可用";
                    if (error is InvalidOperationException && error.Message.Contains("资源缺失", StringComparison.Ordinal)) break;
                }
            }
        }
    }
}
