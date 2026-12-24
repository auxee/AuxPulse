using AuxPulse.Core;
using AuxPulse.Data;

namespace AuxPulse.Tests;

public class TriggerEngineTests
{
    private static readonly ToyFeature Toy = TestData.Vibe();

    [Fact]
    public void MatchingRuleStartsItsPattern()
    {
        var engine = new TriggerEngine();
        var rule = TestData.ChatRule("pat");
        var fired = engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0);
        Assert.Single(fired);
        Assert.Equal(0.5, engine.LevelFor(Toy, TestData.T0.AddMilliseconds(100)), 3);
    }

    [Fact]
    public void CooldownBlocksRepeatFiring()
    {
        var engine = new TriggerEngine();
        var rule = TestData.ChatRule("pat");
        rule.CooldownMs = 1000;
        Assert.Single(engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0));
        Assert.Empty(engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0.AddMilliseconds(500)));
        Assert.True(engine.IsCoolingDown(rule, TestData.T0.AddMilliseconds(500)));
        Assert.Single(engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0.AddMilliseconds(1000)));
    }

    [Fact]
    public void ResetCooldownsAllowsFiringAgain()
    {
        var engine = new TriggerEngine();
        var rule = TestData.ChatRule("pat");
        rule.CooldownMs = 60000;
        engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0);
        engine.ResetCooldowns();
        Assert.Single(engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0.AddMilliseconds(10)));
    }

    [Fact]
    public void RefiringReplacesTheRulesEffect()
    {
        var engine = new TriggerEngine();
        var rule = TestData.ChatRule("pat");
        engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0);
        engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0.AddMilliseconds(100));
        Assert.Single(engine.Active);
    }

    [Fact]
    public void HigherPriorityWinsEvenIfWeaker()
    {
        var engine = new TriggerEngine();
        var strong = TestData.ChatRule("pat");
        strong.Pattern.Intensity = 0.9;
        var important = TestData.ChatRule("pat");
        important.Pattern.Intensity = 0.2;
        important.Priority = 5;
        engine.Handle(new[] { strong, important }, TestData.Chat("pat"), TestData.T0);
        Assert.Equal(0.2, engine.LevelFor(Toy, TestData.T0.AddMilliseconds(10)), 3);
    }

    [Fact]
    public void EqualPriorityUsesStronger()
    {
        var engine = new TriggerEngine();
        var low = TestData.ChatRule("pat");
        low.Pattern.Intensity = 0.3;
        var high = TestData.ChatRule("pat");
        high.Pattern.Intensity = 0.6;
        engine.Handle(new[] { low, high }, TestData.Chat("pat"), TestData.T0);
        Assert.Equal(0.6, engine.LevelFor(Toy, TestData.T0.AddMilliseconds(10)), 3);
    }

    [Fact]
    public void FinishedEffectsArePruned()
    {
        var engine = new TriggerEngine();
        engine.Handle(new[] { TestData.ChatRule("pat") }, TestData.Chat("pat"), TestData.T0);
        engine.Prune(TestData.T0.AddSeconds(5));
        Assert.Empty(engine.Active);
        Assert.Equal(0.0, engine.LevelFor(Toy, TestData.T0.AddSeconds(5)));
    }

    [Fact]
    public void RoutingLimitsWhichToysMove()
    {
        var engine = new TriggerEngine();
        var rule = TestData.ChatRule("pat");
        rule.Route.AllToys = false;
        rule.Route.DeviceNames.Add("toy b");
        engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0);
        Assert.Equal(0.0, engine.LevelFor(TestData.Vibe(0, "Toy A"), TestData.T0.AddMilliseconds(10)));
        Assert.Equal(0.5, engine.LevelFor(TestData.Vibe(1, "Toy B"), TestData.T0.AddMilliseconds(10)), 3);
    }

    [Fact]
    public void RoutingByOutputKind()
    {
        var route = new ToyRoute();
        route.Kinds.Add(OutputKind.Rotate);
        Assert.False(Routing.Includes(route, TestData.Vibe()));
        Assert.True(Routing.Includes(route, new ToyFeature(0, "Toy A", 1, OutputKind.Rotate, string.Empty, 20)));
    }

    [Fact]
    public void ActiveEffectsAreCapped()
    {
        var engine = new TriggerEngine();
        var rules = Enumerable.Range(0, TriggerEngine.MaxActiveEffects + 4).Select(_ => TestData.ChatRule("pat")).ToArray();
        engine.Handle(rules, TestData.Chat("pat"), TestData.T0);
        Assert.Equal(TriggerEngine.MaxActiveEffects, engine.Active.Count);
    }

    [Fact]
    public void RuleEditsAfterFiringDoNotChangeRunningEffect()
    {
        var engine = new TriggerEngine();
        var rule = TestData.ChatRule("pat");
        engine.Handle(new[] { rule }, TestData.Chat("pat"), TestData.T0);
        rule.Pattern.Intensity = 1.0;
        rule.Route.AllToys = false;
        Assert.Equal(0.5, engine.LevelFor(Toy, TestData.T0.AddMilliseconds(10)), 3);
    }
}
