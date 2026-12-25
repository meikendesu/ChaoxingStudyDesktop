using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Desktop.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Desktop.App.Browser;

/// <summary>
/// 与原脚本一致的内置离线 OCR 引擎：在隔离的隐藏 WebView2 中运行随包携带的
/// Tesseract.js@2.1.0（WebAssembly + chi_sim.traineddata.gz），不依赖本地 Tesseract 5，
/// 不发起外网 CDN 请求，也不把图片写入临时磁盘文件。
/// </summary>
public sealed class BrowserOcrEngine(Panel stage, Func<CoreWebView2Environment?> getEnvironment) : IOcrEngine, IDisposable
{
    private const string WorkerUrl = "https://study-desktop.local/vendor/ocr-worker.html";
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, OcrResult> cache = [];
    private WebView2? view;
    private bool pageReady;
    private bool workerWarmed;
    private bool disposed;

    public async Task<OcrResult> RecognizeAsync(byte[] image, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (disposed) throw new ObjectDisposedException(nameof(BrowserOcrEngine));
        if (image.Length is 0 or > 8 * 1024 * 1024)
            throw new InvalidOperationException("OCR 图片大小不支持。");
        var hash = Convert.ToHexString(SHA256.HashData(image));
        if (cache.TryGetValue(hash, out var cached)) return cached;

        await gate.WaitAsync(cancellation);
        try
        {
            if (disposed) throw new ObjectDisposedException(nameof(BrowserOcrEngine));
            if (cache.TryGetValue(hash, out cached)) return cached;

            await EnsureReadyAsync(cancellation);
            var core = view!.CoreWebView2;
            var jobId = Guid.NewGuid().ToString("N");
            var mime = OcrTextEvaluator.DetectImageMime(image);
            var dataUrl = $"data:{mime};base64,{Convert.ToBase64String(image)}";
            var startArgs = $"{JsonSerializer.Serialize(jobId)},{JsonSerializer.Serialize(dataUrl)}";
            var started = await core.ExecuteScriptAsync($"window.__studyOcr?.start({startArgs}) ?? 'missing'")
                .WaitAsync(TimeSpan.FromSeconds(10), cancellation);
            if (started != "\"started\"")
                throw new InvalidOperationException("内置 Tesseract.js OCR 宿主尚未就绪。");

            // 首次调用需要解压并加载约 20 MB 的 chi_sim 模型与 WASM，放宽超时至 60 秒；热身完成后缩短至 25 秒。
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(workerWarmed ? TimeSpan.FromSeconds(25) : TimeSpan.FromSeconds(60));
            var pollExpr = $"window.__studyOcr?.poll({JsonSerializer.Serialize(jobId)}) ?? {{status:'missing'}}";
            while (true)
            {
                await Task.Delay(100, deadline.Token);
                var raw = await core.ExecuteScriptAsync(pollExpr).WaitAsync(TimeSpan.FromSeconds(5), deadline.Token);
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                var status = root.TryGetProperty("status", out var st) ? st.GetString() : "missing";
                if (status == "running") continue;
                if (status == "done")
                {
                    workerWarmed = true;
                    var text = root.TryGetProperty("text", out var t) ? t.GetString() : "";
                    var confidence = root.TryGetProperty("confidence", out var c) && c.TryGetDouble(out var val) ? val : 0;
                    var result = OcrTextEvaluator.Evaluate(text, confidence);
                    if (result.Usable)
                    {
                        if (cache.Count >= 128) cache.Clear();
                        cache[hash] = result;
                    }
                    return result;
                }
                if (status == "error")
                {
                    var message = root.TryGetProperty("error", out var err) ? err.GetString() : "未知错误";
                    throw new InvalidOperationException($"内置 Tesseract.js OCR 运行失败：{message}");
                }
                throw new InvalidOperationException("内置 Tesseract.js OCR 任务状态异常。");
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task EnsureReadyAsync(CancellationToken cancellation)
    {
        if (pageReady && view?.CoreWebView2 is not null) return;
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var requiredVendor = new[] { "tesseract.min.js", "worker.min.js", "tesseract-core.wasm.js", "chi_sim.traineddata.gz", "ocr-worker.html" };
        foreach (var file in requiredVendor)
        {
            if (!File.Exists(Path.Combine(assets, "vendor", file)))
                throw new InvalidOperationException($"内置 OCR 资源缺失：Assets/vendor/{file}");
        }

        var environment = getEnvironment() ?? throw new InvalidOperationException("浏览器环境尚未就绪，无法启动内置 OCR 引擎。");
        if (view is null)
        {
            view = new WebView2
            {
                Visibility = Visibility.Hidden,
                IsHitTestVisible = false,
                Width = 1,
                Height = 1,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            Panel.SetZIndex(view, -1);
            stage.Children.Add(view);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(TimeSpan.FromSeconds(20), cancellation);
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.IsMuted = true;
            core.SetVirtualHostNameToFolderMapping(BrowserPolicy.LocalHost, assets, CoreWebView2HostResourceAccessKind.DenyCors);
            // 仅允许访问本地离线虚拟主机，防止 OCR 宿主发起任何外网导航。
            core.NavigationStarting += (_, args) =>
            {
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
                    !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                    !uri.Host.Equals(BrowserPolicy.LocalHost, StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
            };
        }

        var coreView = view.CoreWebView2;
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e)
        {
            coreView.NavigationCompleted -= OnCompleted;
            tcs.TrySetResult(e.IsSuccess);
        }
        coreView.NavigationCompleted += OnCompleted;
        coreView.Navigate(WorkerUrl);
        try
        {
            var ok = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellation);
            if (!ok) throw new InvalidOperationException("内置 OCR 宿主页面加载失败。");
        }
        finally
        {
            coreView.NavigationCompleted -= OnCompleted;
        }

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        wait.CancelAfter(TimeSpan.FromSeconds(10));
        while (await coreView.ExecuteScriptAsync("window.__studyOcr?.ready() ?? 'loading'").WaitAsync(TimeSpan.FromSeconds(3), wait.Token) != "\"ready\"")
            await Task.Delay(50, wait.Token);
        pageReady = true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (view is not null)
        {
            try
            {
                if (pageReady && view.CoreWebView2 is not null)
                    _ = view.CoreWebView2.ExecuteScriptAsync("window.__studyOcr?.terminate()");
            }
            catch (Exception) { }
            try { stage.Children.Remove(view); } catch (Exception) { }
            try { view.Dispose(); } catch (Exception) { }
            view = null;
        }
        pageReady = false;
        gate.Dispose();
    }
}
