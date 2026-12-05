using System.Linq;
using NUnit.Framework;
using SpatialTrading.Components;
using SpatialTrading.Domain;

namespace SpatialTrading.Tests
{
    public sealed class ArticleViewTests
    {
        [Test]
        public void PagesSplitsLongParagraphAtSpacesAndKeepsText()
        {
            var pages = ArticleView.Pages(new[] { "a b c d e f" }, 5);
            Assert.That(pages.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(string.Join(" ", pages.SelectMany(p => p)), Is.EqualTo("a b c d e f"));
            Assert.That(pages.SelectMany(p => p).All(t => t.Length <= 5), Is.True);
        }

        [Test]
        public void PagesPacksWholeParagraphs()
        {
            var pages = ArticleView.Pages(new[] { "aaaa", "bbbb", "cccc" }, 8);
            Assert.That(pages.Count, Is.EqualTo(3).Or.EqualTo(2));
            Assert.That(pages.SelectMany(p => p).ToArray(), Is.EqualTo(new[] { "aaaa", "bbbb", "cccc" }));
            Assert.That(pages.All(p => p.Sum(t => t.Length) <= 8), Is.True);
        }

        [Test]
        public void PagesHardSplitsWordWithoutSpacesAndHandlesEmpty()
        {
            var pages = ArticleView.Pages(new[] { "abcdefghij" }, 4);
            Assert.That(string.Concat(pages.SelectMany(p => p)), Is.EqualTo("abcdefghij"));
            Assert.That(pages.SelectMany(p => p).All(t => t.Length <= 4), Is.True);
            Assert.That(ArticleView.Pages(new string[0], 100), Is.Empty);
        }

        [Test]
        public void CopyConstantsAreExact()
        {
            Assert.That(ArticleView.Loading, Is.EqualTo("본문 불러오는 중"));
            Assert.That(ArticleView.Unavailable, Is.EqualTo("본문을 불러오지 못했습니다 · 원문 열기로 보세요"));
            Assert.That(ArticleView.OpenOriginal, Is.EqualTo("원문 열기"));
            Assert.That(ArticleView.FilingLine("주요사항보고"), Is.EqualTo("공시 · 주요사항보고"));
        }

        [Test]
        public void LatestRequestOnlyLastTicketIsCurrent()
        {
            var r = new LatestRequest();
            var t1 = r.Next(); var t2 = r.Next();
            Assert.That(r.IsCurrent(t1), Is.False); Assert.That(r.IsCurrent(t2), Is.True);
        }
    }
}
