using NUnit.Framework;
using SpatialTrading.Components;
using SpatialTrading.Domain;

namespace SpatialTrading.Tests
{
    public sealed class ArticleViewTests
    {
        [Test]
        public void CopyConstantsAreExact()
        {
            Assert.That(ArticleView.Loading, Is.EqualTo("본문 불러오는 중"));
            Assert.That(ArticleView.Unavailable, Is.EqualTo("본문을 불러오지 못했습니다 · 원문 열기로 보세요"));
            Assert.That(ArticleView.OpenOriginal, Is.EqualTo("원문 열기"));
        }

        [Test]
        public void FilingLineShowsTheTypeWhenThereIsOne()
        {
            Assert.That(ArticleView.FilingLine("주요사항보고"), Is.EqualTo("공시 · 주요사항보고"));
        }

        [Test]
        public void FilingLineWithoutTypePointsToTheOriginal()
        {
            Assert.That(ArticleView.FilingLine(null), Is.EqualTo("공시 · 원문 열기로 보세요"));
            Assert.That(ArticleView.FilingLine(""), Is.EqualTo("공시 · 원문 열기로 보세요"));
            Assert.That(ArticleView.FilingLine("  "), Is.EqualTo("공시 · 원문 열기로 보세요"));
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
