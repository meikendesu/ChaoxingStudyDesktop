namespace Desktop.Core;

public sealed record OcrResult(string Text, double Confidence, bool Usable);

// OCR 引擎抽象：默认由桌面端内置的 html2canvas + Tesseract.js（WebView2 离线宿主）实现，
// 与原脚本保持一致，不依赖外部 tesseract.exe 或系统安装。
public interface IOcrEngine
{
    Task<OcrResult> RecognizeAsync(byte[] image, CancellationToken cancellation);
}

public static class OcrTextEvaluator
{
    // 对齐原脚本 Solver.recognize / _ocrImage：
    // 只要识别出非空文本且不包含未解混淆私用区字符，即可交给后续题目解析与 AI 求解，
    // 不额外设置 75% / 35% 的置信度拦截门槛。
    public static OcrResult Evaluate(string? rawText, double confidence)
    {
        var normalized = (rawText ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var safeConfidence = double.IsFinite(confidence) ? Math.Clamp(confidence, 0, 100) : 0;
        var usable = normalized.Length > 0 &&
            normalized.Length <= 12000 &&
            !normalized.Any(c => c is >= '\uE000' and <= '\uF8FF');
        return new OcrResult(usable ? normalized : "", safeConfidence, usable);
    }

    public static string DetectImageMime(ReadOnlySpan<byte> image)
    {
        if (image.Length >= 8 && image[0] == 0x89 && image[1] == 0x50 && image[2] == 0x4E && image[3] == 0x47)
            return "image/png";
        if (image.Length >= 3 && image[0] == 0xFF && image[1] == 0xD8 && image[2] == 0xFF)
            return "image/jpeg";
        if (image.Length >= 6 && image[0] == 0x47 && image[1] == 0x49 && image[2] == 0x46 && image[3] == 0x38)
            return "image/gif";
        if (image.Length >= 12 && image[0] == 0x52 && image[1] == 0x49 && image[2] == 0x46 && image[3] == 0x46 &&
            image[8] == 0x57 && image[9] == 0x45 && image[10] == 0x42 && image[11] == 0x50)
            return "image/webp";
        if (image.Length >= 2 && image[0] == 0x42 && image[1] == 0x4D)
            return "image/bmp";
        return "image/png";
    }
}
