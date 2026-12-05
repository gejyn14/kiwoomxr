using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using SpatialTrading.Market;
using SpatialTrading.Spread;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SpatialTrading.Tests
{
    /// <summary>
    /// Unity-only (GameObjects, uGUI): run by the Unity test runner, excluded from tests/Domain/Domain.Tests.csproj.
    /// </summary>
    public sealed class ArticleFlowTests
    {
        private const string Id = "0123456789abcdef";
        private readonly List<Object> _made = new List<Object>();
        private string _token, _url;

        [SetUp]
        public void SetUp()
        {
            // No gateway settings for these tests: OpenArticle must go straight to "unavailable", never to the network.
            _token = Environment.GetEnvironmentVariable(MarketDataSession.EditorTokenVariable);
            _url = Environment.GetEnvironmentVariable(MarketDataSession.EditorUrlVariable);
            Environment.SetEnvironmentVariable(MarketDataSession.EditorTokenVariable, "test-only");
            Environment.SetEnvironmentVariable(MarketDataSession.EditorUrlVariable, null);
        }

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(MarketDataSession.EditorTokenVariable, _token);
            Environment.SetEnvironmentVariable(MarketDataSession.EditorUrlVariable, _url);
            foreach (var o in _made) if (o != null) Object.DestroyImmediate(o);
            _made.Clear();
        }

        private T Content<T>(string name) where T : HoloPanel
        {
            // Under a world-space canvas, as in the scene: TMP lays text out (and counts pages) only inside a Canvas.
            var canvas = new GameObject(name + " Canvas", typeof(RectTransform), typeof(Canvas));
            _made.Add(canvas);
            canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            return go.AddComponent<T>();
        }

        private static NewsRowView Row(string id) =>
            new NewsRowView("연합뉴스", false, "헤드라인 " + (id ?? "없음"), "09:30", id, id == null ? null : "https://www.yna.co.kr/view/AKR1", null);

        [Test]
        public void NewsPanel_row_without_id_is_not_interactable()
        {
            var news = Content<NewsPanel>("News");
            news.Render(new[] { Row(null), Row(Id) }, "LIVE", new PanelRect(Domain.Plane.Eye, 0, 0, 5, 11));
            var buttons = news.GetComponentsInChildren<Button>(false).Where(b => b.name == "News row").ToArray();
            Assert.That(buttons.Length, Is.EqualTo(2));
            Assert.That(buttons[0].interactable, Is.False);
            Assert.That(buttons[1].interactable, Is.True);
            Assert.That(news.TryRowAt(buttons[0].transform.position, out _), Is.False);
            Assert.That(news.TryRowAt(buttons[1].transform.position, out var hit), Is.True);
            Assert.That(hit.Id, Is.EqualTo(Id));

            NewsRowView requested = null;
            news.ArticleRequested += r => requested = r;
            buttons[1].onClick.Invoke();
            Assert.That(requested?.Id, Is.EqualTo(Id));
        }

        [Test]
        public void ArticlePanel_show_pages_long_body()
        {
            var article = Content<ArticlePanel>("Article");
            var rect = new PanelRect(Domain.Plane.Eye, 0, 0, 6, 11);
            article.Show(Doc(new[] { "짧은 문단." }), rect);
            Assert.That(article.PageCount, Is.EqualTo(1));
            Assert.That(article.PageButtonsShown, Is.False);

            article.Show(Doc(KoreanBody()), rect);
            var n = article.PageCount;
            Assert.That(n, Is.GreaterThanOrEqualTo(2));
            Assert.That(article.PageLabel, Is.EqualTo("1/" + n));
            Assert.That(article.PageButtonsShown, Is.True);
            article.NextPage();
            Assert.That(article.PageLabel, Is.EqualTo("2/" + n));
            for (var i = 0; i < n + 2; i++) article.NextPage();
            Assert.That(article.PageLabel, Is.EqualTo(n + "/" + n));
            article.PreviousPage();
            Assert.That(article.PageLabel, Is.EqualTo((n - 1) + "/" + n));
        }

        [TestCase(6, 11)]
        [TestCase(5, 6)]
        public void ArticlePanel_pages_cover_the_whole_korean_body(int width, int height)
        {
            // The project's Korean face, as a throwaway in-memory TMP asset (the tracked Generated/NotoSansKR.asset is not
            // touched): the pages must hold real Hangul advances, not the test default font's.
            var source = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/SpatialTrading/Fonts/NotoSansKR-Regular.otf");
            Assert.That(source, Is.Not.Null);
            var font = TMPro.TMP_FontAsset.CreateFontAsset(source);
            _made.Add(font);
            var article = Content<ArticlePanel>("Article");
            article.Configure(font);
            var body = KoreanBody();
            article.Show(Doc(body), new PanelRect(Domain.Plane.Eye, 0, 0, width, height));
            Assert.That(article.PageCount, Is.GreaterThanOrEqualTo(2));
            var shown = string.Concat(Enumerable.Range(0, article.PageCount).Select(article.PageText));
            string Squash(string t) => new string(t.Where(c => !char.IsWhiteSpace(c)).ToArray());
            Assert.That(Squash(shown), Is.EqualTo(Squash(string.Concat(body))), "every character appears on some page, once");
        }

        /// <summary>3,000 '가' in words of five, across six paragraphs.</summary>
        private static string[] KoreanBody() =>
            Enumerable.Range(0, 6).Select(_ => string.Join(" ", Enumerable.Repeat("가가가가가", 100))).ToArray();

        private static ArticleDocument Doc(IReadOnlyList<string> paragraphs) =>
            new ArticleDocument(Id, false, "연합뉴스", "제목", DateTimeOffset.UtcNow, "https://www.yna.co.kr/view/AKR1", null,
                paragraphs, ArticleState.Live);

        private sealed class Spread
        {
            public SpreadWorkspace Workspace;
            public NewsPanel News;
            public ArticlePanel Article;
            public SpreadPanel ArticlePanel;
        }

        private Spread Build()
        {
            var head = new GameObject("Head");
            _made.Add(head);
            head.transform.SetPositionAndRotation(new Vector3(.3f, 1.5f, -.2f), Quaternion.Euler(0f, 20f, 0f));
            var app = new GameObject("Spread");
            _made.Add(app);
            var workspace = app.AddComponent<SpreadWorkspace>();
            var news = Content<NewsPanel>("News content");
            var article = Content<ArticlePanel>("Article content");
            var newsPanel = Panel(PanelId.News, workspace, news);
            var articlePanel = Panel(PanelId.Article, workspace, article);
            articlePanel.gameObject.SetActive(false); // as the scene ships it: default-dismissed
            workspace.Configure(head.transform, null, null, null, new[] { newsPanel, articlePanel });
            Invoke(workspace, "Awake");
            Invoke(workspace, "Start");
            return new Spread { Workspace = workspace, News = news, Article = article, ArticlePanel = articlePanel };
        }

        private SpreadPanel Panel(PanelId id, SpreadWorkspace workspace, HoloPanel content)
        {
            var root = new GameObject("Panel " + id);
            _made.Add(root);
            content.transform.SetParent(root.transform, false);
            var panel = root.AddComponent<SpreadPanel>();
            // Only the id, owner and content: Configure's other parts (SDK grabbables, colliders) are null-safe.
            Set(panel, "_id", id);
            Set(panel, "_workspace", workspace);
            Set(panel, "_content", content);
            return panel;
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private static void Invoke(object target, string method) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);

        [TestCase(false)]
        [TestCase(true)]
        public void Workspace_open_article_floats_it_right_of_news(bool spunNews)
        {
            var s = Build();
            var ws = s.Workspace;
            if (spunNews) ws.SetSpin(PanelId.News, 55f);
            Assert.That(ws.Layout.IsDismissed(PanelId.Article), Is.True);

            ws.OpenArticle(Row(Id));

            Assert.That(ws.Layout.IsDismissed(PanelId.Article), Is.False);
            Assert.That(ws.IsFloating(PanelId.Article), Is.True);
            Assert.That(s.ArticlePanel.gameObject.activeSelf, Is.True);
            var newsRect = ws.Layout[PanelId.News];
            var articleRect = ws.Layout[PanelId.Article];
            Assert.That(articleRect.Plane, Is.EqualTo(newsRect.Plane));
            ws.PoseFor(PanelId.News, out var newsAt, out var newsRot);
            ws.PoseFor(PanelId.Article, out var articleAt, out var articleRot);
            Assert.That((s.ArticlePanel.transform.position - articleAt).magnitude, Is.LessThan(1e-4f));

            var scale = SpreadLayout.ScaleFor(newsRect.Plane);
            var expected = (HoloStyle.SizeFor(newsRect).x + HoloStyle.SizeFor(articleRect).x) * .5f * .001f * scale;
            var d = articleAt - newsAt;
            Assert.That(Vector3.Dot(d, newsRot * Vector3.right), Is.EqualTo(expected).Within(.001f));
            Assert.That(Vector3.Dot(d, newsRot * Vector3.up), Is.EqualTo(0f).Within(.001f));
            Assert.That(Vector3.Dot(d, newsRot * Vector3.forward), Is.EqualTo(0f).Within(.001f));
            Assert.That(Quaternion.Angle(articleRot, newsRot), Is.LessThan(.01f));
            Assert.That(s.News.SelectedId, Is.EqualTo(Id));
            Assert.That(s.Article.ShownState, Is.EqualTo(ArticlePanel.Mode.Unavailable)); // no gateway settings
        }

        [Test]
        public void ArticleClient_request_that_throws_before_sending_fails_at_once()
        {
            // UnityWebRequest.Get throws on a null address, standing in for a send that throws synchronously (Android's
            // "Insecure connection not allowed"): the coroutine must end through failed, never leave the panel loading.
            int done = 0, failed = 0;
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[ArticleClient\] Article request not sent: "));
            var run = ArticleClient.Fetch(null, "test-only", _ => done++, () => failed++);

            Assert.That(run.MoveNext(), Is.False);
            Assert.That(failed, Is.EqualTo(1));
            Assert.That(done, Is.EqualTo(0));
        }

        [Test]
        public void Workspace_reset_hides_article()
        {
            var s = Build();
            var ws = s.Workspace;
            ws.OpenArticle(Row(Id));
            Assert.That(s.ArticlePanel.gameObject.activeSelf, Is.True);

            ws.Reset();

            Assert.That(ws.Layout.IsDismissed(PanelId.Article), Is.True);
            Assert.That(s.ArticlePanel.gameObject.activeSelf, Is.False);
            Assert.That(ws.Layout.IsDismissed(PanelId.News), Is.False);
            Assert.That(s.News.SelectedId, Is.Null);
        }
    }
}
