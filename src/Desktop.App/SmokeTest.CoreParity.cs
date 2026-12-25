using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Desktop.App.Browser;
using Desktop.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Desktop.App;

internal static partial class SmokeTest
{
    private static async Task VerifyCoreParityFixesAsync(MainWindow window, BrowserHost browser, WebView2 view, string root)
    {
        await VerifyVideoPopupQuizAsync(window, browser, view);
        await VerifyBrokenSourceAndSrcObjectAsync(window, browser, view);
        await VerifyDocumentParityAsync(browser, view);
        await VerifyNonVideoAndPageNextAsync(window, browser, view);
        await VerifyPreAnsweredAndThrottleAsync(window, browser, view);
        await VerifyJudgeNextPaginationAndConfirmAsync(window, browser, view);
        await VerifyFontAndTypeEdgeCasesAsync(browser, view);
        await VerifyLiveAuditOptimizationsAsync(window, browser, view);
        File.AppendAllText(Path.Combine(root, "study-trace.txt"), "core-parity-fixes-done\n");
    }

    // 1. 视频中途弹题：识别非标准 .ans-videoquiz 容器、答完点继续播放并恢复视频；不可答弹窗点击关闭并恢复视频。
    private static async Task VerifyVideoPopupQuizAsync(MainWindow window, BrowserHost browser, WebView2 view)
    {
        await window.StopStudyAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var slider = (Slider)window.FindName("AdvancePercentSlider");
        var previousPercent = slider.Value;
        try
        {
            slider.Value = 100;
            await NavigateAndRead(browser, "https://study-desktop.local/anti-pause-fixture.html?child=1");
            while (await view.ExecuteScriptAsync("document.querySelector('video')?.duration > 0") != "true")
                await Task.Delay(50, deadline.Token);

            ((Button)window.FindName("StartStudyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!((Button)window.FindName("StartStudyButton")).IsEnabled) await Task.Delay(30, deadline.Token);
            while (await view.ExecuteScriptAsync("document.querySelector('video').paused") != "false")
            { await window.RefreshStudyAsync(questionDelay: TimeSpan.Zero); await Task.Delay(30, deadline.Token); }

            // 场景 A：视频播放途中弹出 .ans-videoquiz（不带 .questionLi）并暂停视频。
            await view.ExecuteScriptAsync("""
                document.querySelector('video').pause();
                window.popupSubmits = 0; window.popupContinues = 0;
                const popup = document.createElement('div');
                popup.className = 'ans-videoquiz';
                popup.style.cssText = 'position:fixed;inset:20px;background:#fff;z-index:99';
                popup.innerHTML = `<div class='ans-videoquiz-title'>判断：1+1等于2</div>
                  <label><input type='radio' name='vq'>正确</label><label><input type='radio' name='vq'>错误</label>
                  <button type='button' id='vq-submit'>提交</button>`;
                document.body.append(popup);
                document.querySelector('#vq-submit').onclick = () => {
                  window.popupSubmits++;
                  const cont = document.createElement('button');
                  cont.type = 'button'; cont.textContent = '继续播放';
                  cont.onclick = () => { window.popupContinues++; popup.remove(); };
                  popup.append(cont);
                };
                """);
            using var handler = new AnswerHandler();
            using var http = new System.Net.Http.HttpClient(handler);
            var config = new AiConfiguration { Provider = "fixture", Model = "fixture", ApiKey = "fake-only", Endpoint = "https://example.test/chat/completions" };
            var client = new AiClient(http);
            await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
            Require(handler.Calls == 1 && await view.ExecuteScriptAsync("window.popupSubmits===1 && window.popupContinues===1") == "true",
                "视频中途弹题未识别作答或未点击继续播放");
            // 下一轮应自动恢复被弹题暂停的视频。
            await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
            while (await view.ExecuteScriptAsync("document.querySelector('video').paused") != "false")
                await Task.Delay(30, deadline.Token);

            // 场景 B：无法作答的遮罩弹题（只有关闭按钮）应自动关闭并恢复视频。
            await view.ExecuteScriptAsync("""
                document.querySelector('video').pause();
                window.popupCloses = 0;
                const overlay = document.createElement('div');
                overlay.className = 'ans-videoquiz';
                overlay.style.cssText = 'position:fixed;inset:20px;background:#fff;z-index:99';
                overlay.innerHTML = `<p>提示弹窗</p><button class='ans-videoquiz-close' type='button'>X</button>`;
                overlay.querySelector('.ans-videoquiz-close').onclick = () => { window.popupCloses++; overlay.remove(); };
                document.body.append(overlay);
                """);
            await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
            Require(await view.ExecuteScriptAsync("window.popupCloses") == "1", "不可作答的视频弹题遮罩未关闭");
            await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
            while (await view.ExecuteScriptAsync("document.querySelector('video').paused") != "false")
                await Task.Delay(30, deadline.Token);

            // 场景 C：无弹题时的用户手动暂停仍然不会被强制恢复。
            await view.ExecuteScriptAsync("document.querySelector('video').pause()");
            await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
            Require(await view.ExecuteScriptAsync("document.querySelector('video').paused") == "true",
                "无弹题时的手动暂停被错误恢复播放");
        }
        finally { await window.StopStudyAsync(); slider.Value = previousPercent; }
    }

    // 2. 坏源重试 8 次后标记不可用并跳过至下一个媒体 + srcObject 媒体支持。
    private static async Task VerifyBrokenSourceAndSrcObjectAsync(MainWindow window, BrowserHost browser, WebView2 view)
    {
        await window.StopStudyAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var study = new StudyBrowser(view.CoreWebView2, browser);
        await NavigateAndRead(browser, "https://study-desktop.local/video-tabs-fixture.html");
        await view.ExecuteScriptAsync("""
            document.querySelector('.prev_ul').remove();
            const good = document.querySelector('video');
            const broken = document.createElement('video');
            broken.id = 'broken'; broken.controls = true;
            Object.defineProperty(broken, 'error', { get: () => ({ code: 4 }), configurable: true });
            good.before(broken);
            """);
        var top = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null);
        await study.ConfigureAsync(new AppSettings { AdvanceAtPercent = 100, PlaybackRate = 1 });
        for (var i = 0; i < 8; i++)
            Require(await study.CommandAsync(top, "play", deadline.Token) == "\"waiting-source\"", $"坏源第 {i + 1} 次应等待重试");
        Require(await study.CommandAsync(top, "play", deadline.Token) == "\"source-unavailable\"", "坏源重试耗尽后未标记不可用");
        var afterSkip = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot;
        Require(afterSkip.VideoUnavailable == 1 && afterSkip.MediaDone == 1, "坏源跳过未计入 VideoUnavailable/MediaDone");
        // 下一次 play 应跳过坏源，直接播放第二个正常视频。
        await study.CommandAsync(top, "play", deadline.Token);
        while (await view.ExecuteScriptAsync("document.querySelectorAll('video')[1].paused") != "false")
            await Task.Delay(20, deadline.Token);
        await study.StopAsync();

        // srcObject 兼容：即使 src 与 currentSrc 为空，挂载 srcObject 时也能正常识别与阈值完成。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = '<video id="objv" muted></video>';
            const v = document.querySelector('#objv');
            Object.defineProperties(v, {
              srcObject: { value: { fakeStream: true }, configurable: true },
              readyState: { value: 4, configurable: true },
              duration: { value: 100, configurable: true },
              currentTime: { value: 95, configurable: true },
              paused: { value: false, configurable: true }
            });
            v.pause = () => {};
            """);
        top = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null);
        await study.ConfigureAsync(new AppSettings { AdvanceAtPercent = 90, PlaybackRate = 1 });
        Require(await study.CommandAsync(top, "play", deadline.Token) == "\"ended\"", "srcObject 视频未正常触发阈值完成");
        Require((await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot.VideoFinished == 1, "srcObject 视频完成态未记录");
    }

    // 3. 文档阅读器对齐：PDF.js 分离页码 + #next 图标按钮、旧版 .imglook > .mkeRbtn 禁用末页、平台完成标记、单页文档兜底。
    private static async Task VerifyDocumentParityAsync(BrowserHost browser, WebView2 view)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var study = new StudyBrowser(view.CoreWebView2, browser);
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);

        // PDF.js 分离 #pageNumber(input) + #numPages + 无文字 #next 按钮
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<div class='pdfViewer'>
              <input id='pageNumber' value='1'><span id='numPages'>of 2</span>
              <button id='next' type='button' onclick="document.querySelector('#pageNumber').value='2'"></button>
            </div>`;
            """);
        var top = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null);
        Require(top.Snapshot.DocumentCount == 1 && !top.Snapshot.DocumentComplete, "PDF.js 分离页码未识别");
        Require(await study.CommandAsync(top, "advanceDocument", deadline.Token) == "\"clicked\"", "PDF.js #next 按钮未点击");
        Require((await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot.DocumentComplete, "PDF.js 翻到末页后未判定完成");

        // 旧版 .imglook > .mkeRbtn 图标翻页及禁用末页
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<div class='ans-ppt imglook'>
              <img src='data:image/gif;base64,R0lGODlhAQABAAAAACw=' data-page='1'>
              <span class='mkeRbtn' onclick="this.classList.add('disabled');document.querySelector('.imglook img').setAttribute('data-page','2')"></span>
            </div>`;
            """);
        top = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null);
        Require(await study.CommandAsync(top, "advanceDocument", deadline.Token) == "\"clicked\"", "旧版 .mkeRbtn 未点击");
        Require(await study.CommandAsync(top, "advanceDocument", deadline.Token) == "\"done\"", "旧版 .mkeRbtn 禁用后未判定末页");
        Require((await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot.DocumentComplete, "禁用末页未反映到 documentComplete");

        // 平台 .ans-job-finished 标记直接判定完成
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<div class='ans-attach-ct ans-job-finished'><div class='ans-doc'><span id='pageNumber'>1/5</span></div></div>`;
            """);
        Require((await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot.DocumentComplete, "平台文档完成标记未识别");

        // 单页不可滚动 embed PDF：3 轮无变化后判定完成，避免死卡
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("document.body.innerHTML = `<embed type='application/pdf' style='width:300px;height:200px'>`;");
        top = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null);
        Require(top.Snapshot.DocumentCount == 1 && !top.Snapshot.DocumentComplete, "embed PDF 未识别为文档");
        Require(await study.CommandAsync(top, "advanceDocument", deadline.Token) == "\"none\"", "单页文档第 1 轮过早完成");
        Require(await study.CommandAsync(top, "advanceDocument", deadline.Token) == "\"none\"", "单页文档第 2 轮过早完成");
        Require(await study.CommandAsync(top, "advanceDocument", deadline.Token) == "\"done\"", "单页文档 3 轮无变化后未完成");
    }

    // 4. 学习目标等非视频非文档内容识别 + 优先点击课程页“下一节”按钮。
    private static async Task VerifyNonVideoAndPageNextAsync(MainWindow window, BrowserHost browser, WebView2 view)
    {
        await window.StopStudyAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var auto = (CheckBox)window.FindName("AutoAdvanceBox");
        var previousAuto = auto.IsChecked;
        try
        {
            auto.IsChecked = true;
            await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
            await view.ExecuteScriptAsync("""
                document.body.innerHTML = `
                  <ul id='coursetree'><li class='currents'>1.1 学习目标</li><li onclick='window.treeClicks++'>1.2 下一章</li></ul>
                  <main><h1>1.1 学习目标</h1><p>掌握基本概念。</p></main>
                  <button type='button' id='nextLesson' onclick='window.nextBtnClicks++;document.querySelector("h1").textContent="1.2 下一章"'>下一节</button>`;
                window.nextBtnClicks = 0; window.treeClicks = 0;
                """);
            ((Button)window.FindName("StartStudyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!((Button)window.FindName("StartStudyButton")).IsEnabled) await Task.Delay(30, deadline.Token);
            Require(((TextBlock)window.FindName("CourseTypeText")).Text.Contains("学习目标"), "学习目标页面类型未识别");
            Require(await view.ExecuteScriptAsync("window.nextBtnClicks") == "0", "学习目标未短暂停留就提前推进");
            await Task.Delay(1600, deadline.Token);
            await window.RefreshStudyAsync(questionDelay: TimeSpan.Zero);
            Require(await view.ExecuteScriptAsync("window.nextBtnClicks===1 && window.treeClicks===0") == "true",
                "学习目标停留后未优先点击课程页“下一节”按钮");
        }
        finally { await window.StopStudyAsync(); auto.IsChecked = previousAuto; }
    }

    // 5. 已作答题目跳过 AI 且保留原答案；全已作答不擅自交卷；多题之间保留 1.5s 节流。
    private static async Task VerifyPreAnsweredAndThrottleAsync(MainWindow window, BrowserHost browser, WebView2 view)
    {
        await window.StopStudyAsync();
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        var start = (Button)window.FindName("StartStudyButton");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        while (!start.IsEnabled) await Task.Delay(20, deadline.Token);

        // 场景 A：第 1 题用户已选乙，第 2 题未答 → 仅第 2 题调用 AI，第 1 题保持选乙并共同提交。
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `
              <section class='questionLi' id='pre-1'><h3>单选题：用户已选乙</h3>
                <label><input type='radio' name='p1'>甲</label>
                <label><input type='radio' name='p1' checked>乙</label></section>
              <section class='questionLi' id='pre-2'><h3>单选题：未答题目</h3>
                <label><input type='radio' name='p2'>甲</label>
                <label><input type='radio' name='p2'>乙</label></section>
              <button type='button' onclick='window.preSubmits++'>提交作业</button>`;
            window.preSubmits = 0;
            """);
        using var handler = new AnswerHandler();
        using var http = new System.Net.Http.HttpClient(handler);
        var config = new AiConfiguration { Provider = "fixture", Model = "fixture", ApiKey = "fake-only", Endpoint = "https://example.test/chat/completions" };
        var client = new AiClient(http);
        await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
        Require(handler.Calls == 1, $"已作答题目仍重复调用 AI（调用次数 {handler.Calls}）");
        Require(await view.ExecuteScriptAsync("document.querySelectorAll('[name=p1]')[1].checked && document.querySelectorAll('[name=p2]')[0].checked") == "true",
            "已作答题目被覆盖或未答题目未填写");
        Require(await view.ExecuteScriptAsync("window.preSubmits") == "1", "混合已答/未答页面全部核验后未提交");

        // 场景 B：全部题目都已预先作答 → 0 次 AI 调用，也不擅自交卷。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `
              <section class='questionLi' id='all-1'><h3>单选题：全部已答</h3>
                <label><input type='radio' name='a1' checked>甲</label>
                <label><input type='radio' name='a1'>乙</label></section>
              <button type='button' onclick='window.allDoneSubmits++'>提交作业</button>`;
            window.allDoneSubmits = 0;
            """);
        await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
        Require(handler.Calls == 1 && await view.ExecuteScriptAsync("window.allDoneSubmits") == "0",
            "整页已作答题目被重问 AI 或擅自提交");

        // 场景 C：默认题间节流为 1.5s（2 道未答题之间实际等待 >= 1.3s）。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `
              <section class='questionLi' id='t-1'><h3>第一题</h3><label><input type='radio' name='t1'>甲</label></section>
              <section class='questionLi' id='t-2'><h3>第二题</h3><label><input type='radio' name='t2'>乙</label></section>`;
            """);
        var sw = Stopwatch.StartNew();
        await window.RefreshStudyAsync(config, client);
        sw.Stop();
        Require(handler.Calls == 3 && sw.ElapsedMilliseconds >= 1300,
            $"多题连续请求未遵守 1.5s 题间间隔（耗时 {sw.ElapsedMilliseconds}ms）");
        await window.StopStudyAsync();
    }

    // 6. judge 独立题型、无侧栏“下一题”分页推进、未遍历前页阻止交卷、通用二次确认弹窗兼容。
    private static async Task VerifyJudgeNextPaginationAndConfirmAsync(MainWindow window, BrowserHost browser, WebView2 view)
    {
        await window.StopStudyAsync();
        var start = (Button)window.FindName("StartStudyButton");
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        while (!start.IsEnabled) await Task.Delay(20, deadline.Token);

        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        using var study = new StudyBrowser(view.CoreWebView2, browser);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `
              <div id='area'></div>
              <button id='nextBtn' type='button' onclick='showStep(2)'>下一题</button>
              <button id='submitPaper' type='button' onclick='openConfirm()'>交卷</button>`;
            window.nextSubmits = 0;
            window.openConfirm = () => {
              const d = document.createElement('div'); d.className = 'popDiv';
              d.innerHTML = `<p>确定要继续吗？</p><button type='button' onclick='window.nextSubmits++;this.parentElement.remove()'>确定</button>`;
              document.body.append(d);
            };
            window.showStep = n => {
              const area = document.querySelector('#area');
              if (n === 1) {
                area.innerHTML = `<section class='judgementQuesId' data-id='j-1'><h3>地球是圆的</h3><label><input type='radio' name='jq'>正确</label><label><input type='radio' name='jq'>错误</label></section>`;
              } else {
                area.innerHTML = `<section class='questionLi' data-id='s-2'><h3>单选题：第二页</h3><label><input type='radio' name='sq'>甲</label><label><input type='radio' name='sq'>乙</label></section>`;
                document.querySelector('#nextBtn').disabled = true;
              }
            };
            window.showStep(1);
            """);
        var firstSnap = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot;
        Require(firstSnap.Questions.Single().Kind == "judge", "判断题未识别为独立 judge 类型");

        using var handler = new AnswerHandler();
        using var http = new System.Net.Http.HttpClient(handler);
        var config = new AiConfiguration { Provider = "fixture", Model = "fixture", ApiKey = "fake-only", Endpoint = "https://example.test/chat/completions" };
        var client = new AiClient(http);
        await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
        Require(await view.ExecuteScriptAsync("window.nextSubmits") == "0", "无侧栏分页第 1 页就提前交卷");
        await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
        Require(handler.Calls == 2 && await view.ExecuteScriptAsync("window.nextSubmits") == "1",
            "无侧栏“下一题”分页未完成推进或未确认通用提交弹窗");

        // 直接落在含“上一题”且无“下一题”的末页时，不能误提交未遍历的前置页面。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<section class='questionLi'><h3>末页题目</h3><label><input type='radio' name='last'>甲</label></section>
              <button type='button'>上一题</button><button type='button' onclick='window.badLastSubmit++'>交卷</button>`;
            window.badLastSubmit = 0;
            """);
        await window.RefreshStudyAsync(config, client, TimeSpan.Zero);
        Require(await view.ExecuteScriptAsync("window.badLastSubmit") == "0", "未遍历前置题目时误交卷");
        await window.StopStudyAsync();
    }

    // 7. 外部 nearestMarkName 混淆字体解码、选项私用区 OCR 触发、外部 mark_name 子 aria-label 与前 300 字题型兜底。
    private static async Task VerifyFontAndTypeEdgeCasesAsync(BrowserHost browser, WebView2 view)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var study = new StudyBrowser(view.CoreWebView2, browser);

        // 外部 sibling .mark_name 上的 .font-cxsecret 必须纳入 parseFontBuffer 解码
        await NavigateAndRead(browser, "https://study-desktop.local/font-fixture.html");
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<h3 class='mark_name font-cxsecret'>一二</h3>
              <section class='singleQuesId'><label><input type='radio' name='f'>甲</label><label><input type='radio' name='f'>乙</label></section>`;
            """);
        var fontBytes = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "font-fixture.ttf")));
        await study.PrepareFontsAsync(deadline.Token);
        Require(await view.ExecuteScriptAsync($"window.__studyDesktop.parseFontBytes(window.__studyDesktop.snapshot().documentId,{JsonSerializer.Serialize(fontBytes)})") == "true",
            "外部 mark_name 字体字节解析失败");
        Require(await view.ExecuteScriptAsync("'19968' in (window.__studyDesktop.fontResult().paths || {})") == "true",
            "parseFontBuffer 漏采了外部 nearestMarkName 中的 .font-cxsecret 字符");

        // 选项中含非 .font-cxsecret 私用区字符必须触发 private-use 与 OCR 任务
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<section class='questionLi'><h3>普通题干</h3>
              <label><input type='radio' name='pua'>选项 &#xE000;&#xE001;</label>
              <label><input type='radio' name='pua'>正常选项</label></section>`;
            """);
        var puaSnap = (await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot;
        Require(puaSnap.Questions.Single().Issue == "private-use", "选项私用区字符未触发 private-use 阻断");
        Require(await view.ExecuteScriptAsync("window.__studyDesktop.ocrTasks().length") == "1", "选项私用区字符未生成 OCR 任务");

        // 外部 mark_name 子元素 aria-label 与容器前 300 字兜底判定多选
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<h3 class='mark_name'><span aria-label='多选题'>题目</span></h3>
              <section class='singleQuesId'><div role='radio'>甲</div><div role='radio'>乙</div></section>`;
            """);
        Require((await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot.Questions.Single().Kind == "multiple",
            "外部 mark_name 子元素 aria-label 题型未识别");

        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<section class='singleQuesId'><p>本题为多选题，请选出全部</p>
              <div role='radio'>甲</div><div role='radio'>乙</div></section>`;
            """);
        Require((await study.ReadAsync(deadline.Token)).Single(f => f.Frame is null).Snapshot.Questions.Single().Kind == "multiple",
            "容器前 300 字多选题型兜底未生效");
    }

    // 8. 实机诊断优化回归：非学习 iframe 不重复注入 103KB 脚本且导航后自动恢复、mooc2-ans 课程卡去重、前置文档不被 startVideos 跳过。
    private static async Task VerifyLiveAuditOptimizationsAsync(MainWindow window, BrowserHost browser, WebView2 view)
    {
        await window.StopStudyAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var study = new StudyBrowser(view.CoreWebView2, browser);

        // ① about:blank 子帧只兜底检测一次，后续轮询不再重复注入整份 study-agent.js；该帧导航到学习页后自动恢复识别。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("document.body.innerHTML = `<iframe id='blankf' src='about:blank' style='width:400px;height:200px'></iframe>`;");
        await Task.Delay(150, deadline.Token);
        await study.ReadAsync(deadline.Token);
        var bytesAfterFirst = study.InjectedBytes;
        for (var i = 0; i < 3; i++) await study.ReadAsync(deadline.Token);
        var repeatedDelta = study.InjectedBytes - bytesAfterFirst;
        Require(repeatedDelta < 4096, $"非学习 iframe 仍在轮询中重复注入代理脚本（3 次增量 {repeatedDelta} 字节）");
        await view.ExecuteScriptAsync("document.querySelector('#blankf').src = '/study-frame.html?nested=1';");
        var recovered = false;
        for (var i = 0; i < 80; i++)
        {
            await Task.Delay(100, deadline.Token);
            try
            {
                var list = await study.ReadAsync(deadline.Token);
                if (list.Any(f => f.Frame is not null && f.Snapshot.Questions.Length > 0)) { recovered = true; break; }
            }
            catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }
        }
        Require(recovered, "非学习 iframe 导航至真实学习页后未自动恢复识别");

        // ② 真实 mooc2-ans 课程列表卡片（封面 + 标题双 <a> + 「移动到」按钮）去重为单条且准确提取课程名。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            document.body.innerHTML = `<ul class='course-list' id='courseList'>
              <li class='course clearfix catalog_0 learnCourse stu_1'>
                <div class='course-cover'>
                  <a href='https://mooc1.chaoxing.com/visit/stucoursemiddle?courseid=9&clazzid=8' target='_blank'><img src=''></a>
                  <ul class='hanlde-list'><li class='move-to'>移动到</li></ul>
                </div>
                <div class='course-info'>
                  <h3><a class='color1' href='https://mooc1.chaoxing.com/visit/stucoursemiddle?courseid=9&clazzid=8' target='_blank'><span class='course-name'>Python程序设计</span></a></h3>
                </div>
              </li></ul>`;
            """);
        var overviews = await study.ReadCourseOverviewsAsync(deadline.Token);
        var listPage = overviews.Single(o => o.PageKind == "catalog");
        Require(listPage.CourseLinks.Length == 1 && listPage.CourseLinks[0].Label == "Python程序设计",
            $"mooc2-ans 课程卡片未去重或课程名错误：{listPage.CourseLinks.Length} / {listPage.CourseLinks.FirstOrDefault()?.Label}");

        // ③ 排在视频标签之前的未完成文档任务点（如 1教学内容 PDF + 2预习视频），先翻完前置文档，完成后再切到视频标签。
        await NavigateAndRead(browser, BrowserPolicy.LocalStartUrl);
        await view.ExecuteScriptAsync("""
            window.vidTabClicks = 0;
            document.body.innerHTML = `
              <ul class='prev_ul'><li class='active'>1教学内容</li><li onclick='window.vidTabClicks++'>2预习视频</li></ul>
              <div class='ans-doc'><span id='pageNumber'>1/2</span><button id='next' onclick="document.querySelector('#pageNumber').textContent='2/2'">下一页</button></div>`;
            """);
        var start = (Button)window.FindName("StartStudyButton");
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        while (!start.IsEnabled) await Task.Delay(20, deadline.Token);
        Require(await view.ExecuteScriptAsync("window.vidTabClicks === 0 && document.querySelector('#pageNumber').textContent === '2/2'") == "true",
            "开始自动播放时未优先翻阅前置文档或提前跳到了视频标签");
        await window.RefreshStudyAsync(questionDelay: TimeSpan.Zero);
        Require(await view.ExecuteScriptAsync("window.vidTabClicks") == "1",
            "前置文档完成后未自动切换至后续视频标签");
        await window.StopStudyAsync();
    }
}
