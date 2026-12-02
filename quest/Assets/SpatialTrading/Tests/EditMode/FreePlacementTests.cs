using NUnit.Framework;
using SpatialTrading.Domain;

namespace SpatialTrading.Tests
{
    public sealed class FreePlacementTests
    {
        [Test] public void ClampPullsTooCloseOutToMin()   { var p = FreePlacement.ClampDistance(0,0, 0,0.2f, 0); Assert.That(p.x, Is.EqualTo(0f).Within(1e-4)); Assert.That(p.z, Is.EqualTo(0.4f).Within(1e-4)); }
        [Test] public void ClampPullsTooFarInToMax()      { var p = FreePlacement.ClampDistance(1,1, 1,6, 0);   Assert.That(p.z, Is.EqualTo(4f).Within(1e-4)); Assert.That(p.x, Is.EqualTo(1f).Within(1e-4)); }
        [Test] public void ClampLeavesInRangeAlone()      { var p = FreePlacement.ClampDistance(0,0, -1.2f,0.5f, 0); Assert.That(p.x, Is.EqualTo(-1.2f).Within(1e-4)); Assert.That(p.z, Is.EqualTo(0.5f).Within(1e-4)); }
        [Test] public void ClampAtHeadUsesFallbackYaw()   { var p = FreePlacement.ClampDistance(0,0, 0,0, 90); Assert.That(p.x, Is.EqualTo(0.4f).Within(1e-4)); Assert.That(p.z, Is.EqualTo(0f).Within(1e-4)); }
        [Test] public void FacingPointsAwayFromHead()     { Assert.That(FreePlacement.FacingYawDeg(0,0, 1,0, 0), Is.EqualTo(90f).Within(1e-3)); Assert.That(FreePlacement.FacingYawDeg(0,0, 0,-1, 0), Is.EqualTo(180f).Within(1e-3)); Assert.That(FreePlacement.FacingYawDeg(0,0, 0,2, 45), Is.EqualTo(0f).Within(1e-3)); }
        [Test] public void FacingAtHeadUsesFallback()     { Assert.That(FreePlacement.FacingYawDeg(0,0, 0,0, 30), Is.EqualTo(30f).Within(1e-3)); }
        [Test] public void PlaneByHorizontalDistance()    { Assert.That(FreePlacement.PlaneFor(0,0, 0,0.5f), Is.EqualTo(Plane.Hand)); Assert.That(FreePlacement.PlaneFor(0,0, 0,0.775f), Is.EqualTo(Plane.Eye)); Assert.That(FreePlacement.PlaneFor(0,0, -1.1f,0), Is.EqualTo(Plane.Eye)); }
    }
}
