using Desktop.Core;
using Xunit;

namespace Desktop.Core.Tests;

public sealed class OcrTests
{
    [Fact]
    public void Evaluator_normalizes_lines_and_follows_original_script_policy_without_confidence_gate()
    {
        var normal = OcrTextEvaluator.Evaluate("  学习\r\n助手  ", 88.5);
        Assert.True(normal.Usable);
        Assert.Equal("学习\n助手", normal.Text);
        Assert.Equal(88.5, normal.Confidence);

        // 对齐原脚本：不因置信度低于 75%/35% 拦截非空识别文本。
        var lowConfidence = OcrTextEvaluator.Evaluate("单选题 答案", 28);
        Assert.True(lowConfidence.Usable);
        Assert.Equal("单选题 答案", lowConfidence.Text);
    }

    [Fact]
    public void Evaluator_rejects_empty_private_use_or_oversized_text()
    {
        Assert.False(OcrTextEvaluator.Evaluate("", 95).Usable);
        Assert.False(OcrTextEvaluator.Evaluate("   \r\n\t ", 95).Usable);
        Assert.False(OcrTextEvaluator.Evaluate("包含私用区\uE001字符", 95).Usable);
        Assert.False(OcrTextEvaluator.Evaluate(new string('甲', 12001), 95).Usable);
        Assert.Equal(0, OcrTextEvaluator.Evaluate("正常", double.NaN).Confidence);
    }

    [Fact]
    public void Mime_detector_identifies_common_image_headers()
    {
        Assert.Equal("image/png", OcrTextEvaluator.DetectImageMime([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal("image/jpeg", OcrTextEvaluator.DetectImageMime([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/gif", OcrTextEvaluator.DetectImageMime([0x47, 0x49, 0x46, 0x38, 0x39, 0x61]));
        Assert.Equal("image/webp", OcrTextEvaluator.DetectImageMime([0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50]));
        Assert.Equal("image/bmp", OcrTextEvaluator.DetectImageMime([0x42, 0x4D, 0, 0]));
        Assert.Equal("image/png", OcrTextEvaluator.DetectImageMime([1, 2, 3]));
    }
}
