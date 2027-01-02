using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConstructionTrialDecisionTests
{
    [Fact]
    public void OnlyTheSelectedAssemblyProvidesTheDecisionsAndTheirContracts()
    {
        var target = typeof(ConstructionTrialDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        foreach(var type in new[]
        {
            typeof(ConstructorConstraintRules), typeof(ConstructionTrials), typeof(ConstructionResult), typeof(ConstructionOutcome),
            typeof(IConstructorInputs), typeof(IConstructorFit), typeof(IConstructionChoice), typeof(ITargetedTrial), typeof(IConstructionCall),
        })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == "Mist.Core", typeof(TypeParameterConstruction).Assembly.GetType(type.FullName!) is not null);
        }
    }

    /// In an argument list <c>!</c> marks a failed argument, <c>*</c> a spread, <c>^</c> one written ref and <c>&</c> a method group.
    [Theory]
    [InlineData("x", "x:A", "first", "choose:1", "Settled")]
    [InlineData("x", "x:A x:B", "second", "choose:2", "Settled")]
    [InlineData("x", "x:A x:B", "tie", "choose:2", "Ambiguous")]
    [InlineData("x", "x:A x:B", "none first", "choose:2 rank:2", "Settled")]
    [InlineData("x", "x:A x:B", "none tie", "choose:2 rank:2", "Ambiguous")]
    [InlineData("x", "x:A x:B", "none none", "choose:2 rank:2", "Refused")]
    [InlineData("x^", "x:A", "first", "", "Unchosen")]
    [InlineData("x*", "x:A", "first", "", "Unchosen")]
    [InlineData("x!", "x:A", "first", "", "Unchosen")]
    [InlineData("x!", "", "first", "", "Refused")]
    [InlineData("x", "", "first", "retry try:x:A try:x:B", "Refused")]
    [InlineData("x^", "", "first", "retry", "Refused")]
    [InlineData("x*", "", "first", "retry try:x:A try:x:B", "Refused")]
    public void ASignatureThatFitsAsWrittenIsChosenWithoutATrial(string arguments, string fits, string answers, string events, string outcome)
    {
        var call = new Call(arguments, fits, "", answers);

        var result = ConstructionTrials.Decide(false, Offers("A|B|A,B"), call);

        Assert.Equal(outcome, result.Outcome.ToString());
        Assert.Equal(events, string.Join(" ", call.Events));
        Assert.Same(call.Arguments, result.Arguments);
        Assert.Equal(events.StartsWith("choose", StringComparison.Ordinal), result.Choice is not null);
    }

    [Fact]
    public void AClauseAlreadyRefusedAsksNothing()
    {
        var call = new Call("x", "x:A", "", "first");

        var result = ConstructionTrials.Decide(true, Offers("A"), call);

        Assert.Equal(ConstructionOutcome.Unchosen, result.Outcome);
        Assert.Null(result.Choice);
        Assert.Empty(call.Events);
    }

    [Theory]
    [InlineData("x y", "A,B|A,C", "x:A", "y:C=proven", "first", "try:y:B try:y:C rank:1 apply:y:C:False", "x y>C")]
    [InlineData("x y", "A,B|C,B", "", "x:A=proven x:C=proven y:B=proven", "second", "try:x:A try:y:B try:x:C rank:2 apply:x:C:False apply:y:B:False", "x>C y>B")]
    [InlineData("x y", "A,B|A,C", "", "y:B=proven y:C=proven", "first", "try:x:A", null)]
    [InlineData("x", "A", "", "x:A=possible", "first", "try:x:A", null)]
    [InlineData("x", "A", "", "x:A=error", "first", "try:x:A", null)]
    [InlineData("x", "A", "", "x:A=failed", "first", "try:x:A", null)]
    [InlineData("x^", "A", "", "x:A=proven", "first", "", null)]
    [InlineData("x&", "A", "", "x:A=proven", "first", "", null)]
    [InlineData("x& y", "A,B", "x:A", "y:B=proven", "first", "try:y:B rank:1 apply:y:B:False", "x y>B")]
    [InlineData("x", "A|B", "", "x:A=proven x:B=proven", "tie", "try:x:A try:x:B rank:2", "x")]
    [InlineData("x", "A|B", "", "x:A=proven x:B=proven", "none", "try:x:A try:x:B rank:2", "x")]
    public void AnArgumentIsTriedOncePerTargetAndOnlyTheWinnersTrialsAreApplied(
        string arguments, string signatures, string fits, string trials, string answers, string events, string? bound)
    {
        var call = new Call(arguments, fits, trials, answers);

        var result = ConstructionTrials.Retarget(Offers(signatures), call);

        Assert.Equal(events, string.Join(" ", call.Events));
        Assert.Equal(bound, result is null ? null : string.Join(" ", result.Arguments.Select(argument => ((Value)argument).Name)));
        Assert.Equal(answers == "tie", result?.Outcome == ConstructionOutcome.Ambiguous);
    }

    [Fact]
    public void TargetsOfOneNameAreTriedApart()
    {
        var call = new Call("x", "", "x:A=proven", "first");
        Constructor[] offers = [Offer([HandBuiltModel.Class("A")]), Offer([HandBuiltModel.Class("A")])];

        _ = ConstructionTrials.Retarget(offers, call);

        Assert.Equal("try:x:A try:x:A rank:2 apply:x:A:False", string.Join(" ", call.Events));
    }

    [Fact]
    public void ARetryTriesItsArgumentsAgain()
    {
        var call = new Call("x", "", "x:A=error", "first");
        var offers = Offers("A");

        _ = ConstructionTrials.Retarget(offers, call);
        _ = ConstructionTrials.Retarget(offers, call);

        Assert.Equal("try:x:A try:x:A", string.Join(" ", call.Events));
    }

    private static List<Constructor> Offers(string signatures)
    {
        var types = new Dictionary<string, ClassType>(StringComparer.Ordinal);
        return [.. signatures.Split('|').Select(signature => Offer([.. signature.Split(',').Select(named)]))];

        IMistType named(string name)
        {
            return types.TryGetValue(name, out var known) ? known : types[name] = HandBuiltModel.Class(name);
        }
    }

    private static Constructor Offer(IReadOnlyList<IMistType> signature)
    {
        return new Constructor("T", HandBuiltModel.Class("T"), [.. signature.Select(type => new Parameter("p", type))], DeclarationFragments.Public);
    }

    private sealed record Value(string Name, string Marks = "") : IFailureValue
    {
        public IMistType Type => ErrorType.Instance;
    }

    private sealed record Choice(IConstructor? Selected, bool IsAmbiguous) : IConstructionChoice;

    private sealed class Call(string arguments, string fits, string trials, string answers) : IConstructionCall, IConstructorFit
    {
        private readonly Queue<string> answers = new(answers.Split(' '));

        private readonly List<Value> values =
            [.. arguments.Split(' ').Select(argument => new Value(argument.TrimEnd('!', '*', '^', '&'), argument))];

        public List<string> Events { get; } = [];

        public IReadOnlyList<IFailureValue> Arguments => values;

        public IEqualityComparer<IMistType> Identity => ReferenceEqualityComparer.Instance;

        public IConstructorFit Fit => this;

        public bool HasWrittenRef => arguments.Contains('^');

        public bool IsWrittenRef(int argument)
        {
            return values[argument].Marks.EndsWith('^');
        }

        public bool IsSpread(IFailureValue argument)
        {
            return ((Value)argument).Marks.EndsWith('*');
        }

        public bool IsMethodGroup(IFailureValue value)
        {
            return ((Value)value).Marks.EndsWith('&');
        }

        public bool IsFailed(IFailureValue value)
        {
            return ((Value)value).Marks.EndsWith('!');
        }

        public bool AcceptsGroup(IFailureValue group, IMistType target)
        {
            return IsAssignable(group, target);
        }

        public bool IsAssignable(IFailureValue value, IMistType target)
        {
            return fits.Split(' ').Contains($"{((Value)value).Name}:{Name(target)}");
        }

        public IConstructionChoice Choose(IReadOnlyList<IConstructor> fitting)
        {
            Events.Add($"choose:{fitting.Count}");
            return Answer(fitting);
        }

        public IConstructionChoice Rank(IReadOnlyList<IConstructor> fitting)
        {
            Events.Add($"rank:{fitting.Count}");
            return Answer(fitting);
        }

        public ConstructionResult? Retry(IReadOnlyList<IConstructor> candidates)
        {
            Events.Add("retry");
            return ConstructionTrials.Retarget(candidates, this);
        }

        public ITargetedTrial Try(int argument, IMistType target)
        {
            var key = $"{values[argument].Name}:{Name(target)}";
            Events.Add($"try:{key}");
            var result = trials.Split(' ').FirstOrDefault(trial => trial.StartsWith($"{key}=", StringComparison.Ordinal));
            return new Trial(key, result?[(key.Length + 1)..] ?? "error", Events);
        }

        private Choice Answer(IReadOnlyList<IConstructor> fitting)
        {
            return answers.Dequeue() switch
            {
                "first" => new Choice(fitting[0], false),
                "second" => new Choice(fitting[1], false),
                "tie" => new Choice(null, true),
                _ => new Choice(null, false),
            };
        }

        private static string Name(IMistType type)
        {
            return ((ClassType)type).Name;
        }
    }

    private sealed class Trial(string key, string result, List<string> events) : ITargetedTrial
    {
        public IFailureValue Bound { get; } = new Value(key.Replace(':', '>'), result == "failed" ? "!" : "");

        public bool HasErrors => result == "error";

        public bool Proves(IMistType target)
        {
            return result != "possible";
        }

        public IFailureValue Apply(bool report)
        {
            events.Add($"apply:{key}:{report}");
            return Bound;
        }
    }
}