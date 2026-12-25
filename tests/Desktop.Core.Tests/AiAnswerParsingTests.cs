using Desktop.Core;
using Xunit;

namespace Desktop.Core.Tests;

public sealed class AiAnswerParsingTests
{
    private static StudyQuestion Choice => new("q", "single", "题干", ["甲", "乙"], 0);

    [Theory]
    [InlineData("```json\n{\"choices\":[1],\"blanks\":[]}\n```")]
    [InlineData("  ```JSON\r\n{\"choices\":[1]}\r\n```  ")]
    [InlineData("```\n{\"choices\":[1]}\n```")]
    public void A_single_complete_json_code_block_preserves_the_answer(string response)
        => Assert.Equal([1], AiAnswer.Parse(response, Choice).Choices);

    [Theory]
    [InlineData("答案如下：\n```json\n{\"choices\":[1]}\n```")]
    [InlineData("```json\n{\"choices\":[1]}\n```\n这就是答案")]
    [InlineData("```json\n{\"choices\":[1]}")]
    [InlineData("```json\n{\"choices\":[0,1]}\n```")]
    [InlineData("```json\n{\"choices\":[9]}\n```")]
    public void Explanation_partial_blocks_and_invalid_answers_remain_rejected(string response)
        => Assert.ThrowsAny<FormatException>(() => AiAnswer.Parse(response, Choice));

    [Fact]
    public void Judge_question_requires_exactly_one_valid_choice_index()
    {
        var judge = new StudyQuestion("j", "judge", "1 + 1 = 2", ["正确", "错误"], 0);
        Assert.Equal([0], AiAnswer.Parse("{\"choices\":[0],\"blanks\":[]}", judge).Choices);
        Assert.ThrowsAny<FormatException>(() => AiAnswer.Parse("{\"choices\":[0,1],\"blanks\":[]}", judge));
        Assert.ThrowsAny<FormatException>(() => AiAnswer.Parse("{\"choices\":[2],\"blanks\":[]}", judge));
        Assert.ThrowsAny<FormatException>(() => AiAnswer.Parse("{\"choices\":[0],\"blanks\":[\"对\"]}", judge));
    }

    [Fact]
    public void Frame_snapshot_tracks_unavailable_and_done_media_counts()
    {
        var snapshot = new FrameStudySnapshot
        {
            VideoCount = 2, VideoFinished = 1, VideoUnavailable = 1,
            AudioCount = 1, AudioFinished = 0, AudioUnavailable = 1
        };
        Assert.Equal(3, snapshot.MediaCount);
        Assert.Equal(1, snapshot.MediaFinished);
        Assert.Equal(2, snapshot.MediaUnavailable);
        Assert.Equal(3, snapshot.MediaDone);
    }
}
