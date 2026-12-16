namespace GameGuru.Core.Tests;

[TestClass]
public class Bf6Tests
{
    private static Bf6Setting Toggle() => new() { Key = "GstRender.MotionBlurWorld", Label = "Motion blur", Impact = "", Kind = Bf6Kind.Toggle, Group = Bf6Config.GroupClarity };
    private static Bf6Setting Level() => new() { Key = "GstRender.LightingQuality", Label = "Lighting", Impact = "", Kind = Bf6Kind.Level, Group = Bf6Config.GroupGpu };

    [TestMethod]
    public void TogglesStoredAsFractionsCountAsOn()
    {
        var s = Toggle();
        Assert.AreEqual(1, s.Index("0.350000"));
        Assert.AreEqual(0, s.Index("0.000000"));
        Assert.AreEqual("On (35%)", s.Display("0.350000"));
        Assert.AreEqual("Off", s.Display("0"));
    }

    [TestMethod]
    public void FloatAndIntegerSpellingsMatch()
    {
        var s = Toggle();
        s.Current = "0.000000";
        s.Recommended = "0";
        Assert.IsTrue(s.MatchesRecommended);

        var l = Level();
        l.Current = "2";
        l.Recommended = "3";
        Assert.IsFalse(l.MatchesRecommended);
        Assert.AreEqual("Ultra", l.Display("3"));
        Assert.AreEqual("–", l.Display(null));
    }
}
