using System.Reflection;
using Mist.ProgramModel.Construction.Binding;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ExtensionCallDecisionTests
{
    [Fact]
    public void ConsumersUseTheSelectedHelpers()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.All(new[] { typeof(ExtensionCalls), typeof(ExtensionDecision), typeof(ExtensionReuse), typeof(ExtensionWords), typeof(ExtensionMeeting), typeof(ExtensionMeetings), typeof(ExtensionDecisionCache) },
            type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    [Theory]
    [InlineData(0, false, true, false, "bind:True")]
    [InlineData(1, false, false, false, "count:0,spread:0,bind:True")]
    [InlineData(2, true, true, true, "count:0")]
    [InlineData(1, false, true, true, "count:0,spread:0")]
    public void EligibilityKeepsCountAndTrailingSpreadFastPaths(int wider, bool count, bool spread, bool expected, string order)
    {
        var site = new Site { WiderCount = wider, CountFits = count, Spread = spread };
        Assert.Equal(expected, ExtensionCalls.CanWiden(site));
        if(!expected)
        {
            site.Events.Clear();
            Assert.Same(site.Direct, ExtensionCalls.Bind(site));
        }

        Assert.Equal(order, string.Join(',', site.Events));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KnownChoicesBindDirectlyWithoutTrials(bool specific)
    {
        var site = new Site { Answer = specific };
        Assert.Same(site.Direct, ExtensionCalls.Bind(site));
        Assert.Equal($"count:0,known,bind:{specific}", string.Join(',', site.Events));
    }

    [Theory]
    [InlineData(true, true, "count:0,known,withhold,try:True,made:True,apply:True", true)]
    [InlineData(false, true, "count:0,known,withhold,try:True,try:False,made:False,apply:False", false)]
    [InlineData(false, false, "count:0,known,withhold,try:True,try:False,made:True,apply:True", true)]
    public void SpecificPrecedesWidenedAndNeitherKeepsTheFirstFailure(bool first, bool second, string order, bool kept)
    {
        var site = new Site { FirstFits = first, SecondFits = second };
        Assert.Same(kept ? site.First : site.Second, ExtensionCalls.Bind(site));
        Assert.Equal(order, string.Join(',', site.Events));
    }

    [Theory]
    [InlineData(false, false, false, 2)]
    [InlineData(true, true, false, 2)]
    [InlineData(true, false, true, 1)]
    [InlineData(true, false, false, 3)]
    public void EnumsRepeatOnlyAnUnansweredUnwithheldDecision(bool wanted, bool withheld, bool answers, int trials)
    {
        var site = new Site { WantsEnums = wanted, EnumsWithheld = withheld, FirstFits = answers, SecondFits = false, RetryFits = true };
        var result = ExtensionCalls.Bind(site);
        Assert.Equal(trials, site.Trials);
        _ = Assert.Single(site.Events, item => item.StartsWith("apply:", StringComparison.Ordinal));
        _ = Assert.Single(site.Events, item => item.StartsWith("made:", StringComparison.Ordinal));
        Assert.Same(wanted && !withheld && !answers ? site.Retry : site.First, result);
    }

    [Theory]
    [InlineData(true, false, false, false, "failed")]
    [InlineData(false, true, false, false, "failed,prior")]
    [InlineData(false, false, true, false, "failed,prior,error")]
    [InlineData(false, false, false, false, "failed,prior,error,calls")]
    [InlineData(false, false, false, true, "failed,prior,error,calls")]
    public void AnswerJudgmentsShortCircuitInOrder(bool failed, bool prior, bool error, bool fits, string order)
    {
        var seen = new List<string>();
        var trial = new Judgment(failed, prior, error, fits, seen);
        Assert.Equal(!failed && !prior && !error && fits, ExtensionCalls.Answers(trial));
        Assert.Equal(order, string.Join(',', seen));
    }

    [Theory]
    [InlineData("accepted", true)]
    [InlineData("missing-ref", false)]
    [InlineData("stray-ref", false)]
    [InlineData("receiver", false)]
    [InlineData("error", false)]
    [InlineData("conversion", false)]
    [InlineData("nested", false)]
    public void EveryCallAndNestedTargetMustAnswer(string refusal, bool expected)
    {
        var inner = new Part();
        var target = new Part { Nested = inner };
        var call = new Part { Targets = [target] };
        switch(refusal)
        {
            case "missing-ref": call.MissingRef = true; break;
            case "stray-ref": call.StrayRef = true; break;
            case "receiver": call.Admitted = false; break;
            case "error": target.Error = true; break;
            case "conversion": target.Assignable = false; break;
            case "nested": inner.Targets = [new Part { Assignable = false }]; break;
        }

        var trial = new Traversal([new Part(), call]);
        Assert.Equal(expected, ExtensionCalls.Answers(trial));
    }

    private sealed class Part
    {
        public bool MissingRef { get; set; }
        public bool StrayRef { get; set; }
        public bool Admitted { get; set; } = true;
        public bool Error { get; set; }
        public bool Assignable { get; set; } = true;
        public Part? Nested { get; init; }
        public Part[] Targets { get; set; } = [];
    }

    private sealed class Traversal(Part[] calls) : IExtensionTrial
    {
        public bool Failed => false;
        public bool PriorFailed => false;
        public bool IsError => false;
        public IEnumerable<object> Calls() { return calls; }
        public bool MissingRef(object call) { return ((Part)call).MissingRef; }
        public bool StrayRef(object call) { return ((Part)call).StrayRef; }
        public bool ReceiverAdmitted(object call) { return ((Part)call).Admitted; }
        public IEnumerable<object> Targets(object part) { return ((Part)part).Targets; }
        public bool HasError(object target) { return ((Part)target).Error; }
        public bool Assignable(object target) { return ((Part)target).Assignable; }
        public bool HasNested(object target) { return ((Part)target).Nested is not null; }
        public object NestedValue(object target) { return ((Part)target).Nested ?? throw new InvalidOperationException(); }
        public object Apply() { throw new InvalidOperationException(); }
    }

    private sealed class Judgment(bool failed, bool prior, bool error, bool fits, List<string> seen) : IExtensionTrial
    {
        public bool Failed { get { seen.Add("failed"); return failed; } }
        public bool PriorFailed { get { seen.Add("prior"); return prior; } }
        public bool IsError { get { seen.Add("error"); return error; } }
        public IEnumerable<object> Calls()
        {
            seen.Add("calls");
            return fits ? [] : [this];
        }

        public bool MissingRef(object call) { return true; }
        public bool StrayRef(object call) { throw new InvalidOperationException(); }
        public bool ReceiverAdmitted(object call) { throw new InvalidOperationException(); }
        public IEnumerable<object> Targets(object part) { throw new InvalidOperationException(); }
        public bool HasError(object target) { throw new InvalidOperationException(); }
        public bool Assignable(object target) { throw new InvalidOperationException(); }
        public bool HasNested(object target) { throw new InvalidOperationException(); }
        public object NestedValue(object target) { throw new InvalidOperationException(); }
        public object Apply() { throw new InvalidOperationException(); }
    }

    private sealed class Site : IExtensionCallSite
    {
        public List<string> Events { get; } = [];
        public object Direct { get; } = new();
        public object First { get; } = new();
        public object Second { get; } = new();
        public object Retry { get; } = new();
        public int Trials { get; private set; }
        public int WiderCount { get; init; } = 1;
        public int ArgumentCount => 1;
        public bool CountFits { get; init; } = true;
        public bool Spread { get; init; }
        public bool? Answer { get; init; }
        public bool FirstFits { get; init; }
        public bool SecondFits { get; init; }
        public bool RetryFits { get; init; }
        public bool WantsEnums { get; init; }
        public bool EnumsWithheld { get; init; }

        public bool AcceptsCount(int candidate)
        {
            Events.Add($"count:{candidate}");
            return CountFits;
        }

        public bool HoldsSpread(int argument)
        {
            Events.Add($"spread:{argument}");
            return Spread;
        }

        public bool? Known()
        {
            Events.Add("known");
            return Answer;
        }

        public object Bind(bool specific)
        {
            Events.Add($"bind:{specific}");
            return Direct;
        }

        public IExtensionTrial Attempt(bool specific)
        {
            Events.Add($"try:{specific}");
            Trials++;
            return new Trial(this, specific, Trials > 2 ? Retry : specific ? First : Second,
                Trials > 2 ? RetryFits : specific ? FirstFits : SecondFits);
        }

        public ExtensionDecision Withhold(Func<ExtensionDecision> decide)
        {
            Events.Add("withhold");
            return decide();
        }

        public void Made(bool specific)
        {
            Events.Add($"made:{specific}");
        }
    }

    private sealed class Trial(Site site, bool specific, object value, bool fits) : IExtensionTrial
    {
        public bool Failed => false;
        public bool PriorFailed => false;
        public bool IsError => false;
        public IEnumerable<object> Calls() { return fits ? [] : [this]; }
        public bool MissingRef(object call) { return true; }
        public bool StrayRef(object call) { throw new InvalidOperationException(); }
        public bool ReceiverAdmitted(object call) { throw new InvalidOperationException(); }
        public IEnumerable<object> Targets(object part) { throw new InvalidOperationException(); }
        public bool HasError(object target) { throw new InvalidOperationException(); }
        public bool Assignable(object target) { throw new InvalidOperationException(); }
        public bool HasNested(object target) { throw new InvalidOperationException(); }
        public object NestedValue(object target) { throw new InvalidOperationException(); }
        public object Apply()
        {
            site.Events.Add($"apply:{specific}");
            return value;
        }
    }
}