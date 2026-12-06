using NUnit.Framework;
using SpatialTrading.Components;
using SpatialTrading.Domain;

namespace SpatialTrading.Tests
{
    public sealed class MenuStatusTests
    {
        static LinkSnapshot Snap(bool preview = false, bool streaming = true, string link = null,
            string broker = null, bool lost = false, double? age = null) =>
            new LinkSnapshot(preview, streaming, link, broker, lost, age);

        [Test]
        public void PreviewHasNoGateway()
        {
            Assert.That(MenuStatus.Gateway(Snap(preview: true)), Is.EqualTo(("미리보기 · 게이트웨이 없음", StatusDot.Off)));
            Assert.That(MenuStatus.Kiwoom(Snap(preview: true)), Is.EqualTo(("키움 알 수 없음", StatusDot.Off)));
        }

        [Test]
        public void LinkReasonMeansDisconnected() =>
            Assert.That(MenuStatus.Gateway(Snap(link: "closed", age: 1)), Is.EqualTo(("게이트웨이 연결 끊김", StatusDot.Off)));

        [Test]
        public void HeartbeatLostMeansDisconnected() =>
            Assert.That(MenuStatus.Gateway(Snap(lost: true, age: 30)), Is.EqualTo(("게이트웨이 연결 끊김", StatusDot.Off)));

        [Test]
        public void StreamingWithoutHeartbeatIsConnecting() =>
            Assert.That(MenuStatus.Gateway(Snap()), Is.EqualTo(("게이트웨이 연결 중", StatusDot.Pending)));

        [Test]
        public void HeartbeatMeansConnected() =>
            Assert.That(MenuStatus.Gateway(Snap(age: 1)), Is.EqualTo(("게이트웨이 연결됨", StatusDot.Live)));

        [TestCase(null)][TestCase(1.0)][TestCase(300.0)]
        public void NotStreamingIsDisconnected(double? age)
        {
            var s = Snap(streaming: false, age: age);
            Assert.That(MenuStatus.Gateway(s), Is.EqualTo(("게이트웨이 연결 끊김", StatusDot.Off)));
            Assert.That(MenuStatus.Kiwoom(s), Is.EqualTo(("키움 알 수 없음", StatusDot.Off)));
        }

        [Test]
        public void KiwoomUnknownWhenGatewayDown() =>
            Assert.That(MenuStatus.Kiwoom(Snap(link: "closed", age: 1)), Is.EqualTo(("키움 알 수 없음", StatusDot.Off)));

        [Test]
        public void BrokerReasonMeansKiwoomDown() =>
            Assert.That(MenuStatus.Kiwoom(Snap(broker: "down", age: 1)), Is.EqualTo(("키움 연결 끊김", StatusDot.Off)));

        [Test]
        public void KiwoomFloorsTheAge() =>
            Assert.That(MenuStatus.Kiwoom(Snap(age: 2.9)), Is.EqualTo(("키움 연결됨 · 2초 전", StatusDot.Live)));

        [Test]
        public void NegativeAgeCountsAsZero() =>
            Assert.That(MenuStatus.Kiwoom(Snap(age: -3)), Is.EqualTo(("키움 연결됨 · 0초 전", StatusDot.Live)));

        [Test]
        public void BeforeFirstHeartbeat()
        {
            var s = Snap();
            Assert.That(MenuStatus.Gateway(s).text, Is.EqualTo("게이트웨이 연결 중"));
            Assert.That(MenuStatus.Kiwoom(s).text, Is.EqualTo("키움 알 수 없음"));
        }

        [Test]
        public void DockWidthIncludesTheMenuButton()
        {
            Assert.That(SpreadLayout.DockWidthMm(6), Is.EqualTo(678f));
            Assert.That(SpreadLayout.DockWidthMm(0), Is.EqualTo(246f));
        }
    }
}
