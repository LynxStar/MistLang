using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class IndexTrialsTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, true, true, true)]
    [InlineData(false, false, false, true, false)]
    public void OnlyContextualPartsOweAConversion(bool arm, bool result, bool element, bool targeted, bool expected)
    {
        Assert.Equal(expected, IndexTrials.ChecksDestination(arm, result, element, targeted));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AbsorptionAlwaysCollectsButOnlyReplayTransfersTheCursor(bool replay)
    {
        var root = new IndexReadings();
        var target = HandBuiltModel.Class("Key");
        var index = ParsedSyntax.Expression("key");
        var trial = root.Fork(false);
        trial.Made(index, target, true);
        trial.Made(index, target, false);
        var parent = root.Replaying(trial);
        var child = parent.Fork(replay);
        Assert.Equal(replay ? true : null, child.Known(index, target));
        child.Made(index, target, false);
        parent.Absorb(child, replay);

        Assert.Equal(!replay, parent.Known(index, target));
        Assert.False(trial.Replaying(root).Known(index, target));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DisabledCollectionStillConsumesAndAbsorbsReplay()
    {
        var root = new IndexReadings(collecting: false);
        var target = HandBuiltModel.Class("Key");
        var index = ParsedSyntax.Expression("key");
        var trial = root.Fork(false);
        trial.Made(index, target, false);
        var parent = root.Replaying(trial);
        trial.Made(index, target, true);
        var child = parent.Fork(true);
        Assert.False(child.Known(index, target));
        child.Made(index, target, false);
        parent.Absorb(child, true);
        parent.Made(index, target, true);

        Assert.Null(parent.Known(index, target));
        Assert.Null(trial.Replaying(root).Known(index, target));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOuterTrialSuppliesTheInnerAnswerWithoutAnotherProbe(bool stands)
    {
        var outer = new Site(ParsedSyntax.Expression("a[key]"), new IndexReadings());
        var inner = ParsedSyntax.Expression("key");
        var probe = new Probe(outer.Enclosing);
        var speculative = new Site(inner, probe.Readings) { Answer = stands ? new Probe(outer.Enclosing) : null };
        IndexTrials.Bind(speculative);
        outer.Answer = probe;

        IndexTrials.Bind(outer);
        var nested = new Site(inner, Assert.IsType<IndexReadings>(outer.Binding));
        IndexTrials.Bind(nested);

        Assert.Equal(1, outer.Trials);
        Assert.Equal(1, speculative.Trials);
        Assert.Equal(0, nested.Trials);
        Assert.Same(stands ? nested.Enclosing : nested.Sole, nested.Target);
    }

    private sealed class Site(ExpressionNode syntax, IndexReadings readings) : IIndexSite
    {
        private static readonly IMistType Position = HandBuiltModel.Class("Position");
        public ExpressionNode Syntax => syntax;
        public IndexReadings Readings => readings;
        public IMistType Enclosing => Position;
        public IMistType Sole { get; } = HandBuiltModel.Class("Position");
        public bool HasIndexers => true;
        public bool IsTuple => false;
        public bool IsLiteral => false;
        public bool FlagsTarget => false;
        public bool TargetFailed => false;
        public bool Withheld => false;
        public IMistType? Chosen => null;
        internal int Trials { get; private set; }
        internal IIndexProbe? Answer { get; set; }
        internal IndexReadings? Binding { get; private set; }
        internal IMistType? Target { get; private set; }

        public IIndexProbe? Trial(bool targeted)
        {
            Trials++;
            return Answer;
        }

        public void BindEnclosing(IndexReadings? replay)
        {
            Binding = replay is null ? readings : readings.Replaying(replay);
            Target = Enclosing;
        }

        public void BindAgainst(IMistType? parameter)
        {
            Target = parameter;
        }

        public void BindTuple()
        {
            throw new NotSupportedException();
        }

        public void WithoutFlagsTarget()
        {
            throw new NotSupportedException();
        }

        public IIndexProbe? Against(IMistType parameter)
        {
            throw new NotSupportedException();
        }

        public bool Defer()
        {
            throw new NotSupportedException();
        }

        public IMistType? SelectReachable()
        {
            throw new NotSupportedException();
        }

        public void Keep(IMistType parameter)
        {
            throw new NotSupportedException();
        }

        public bool Withhold()
        {
            throw new NotSupportedException();
        }

        public bool MisfitsLambda()
        {
            throw new NotSupportedException();
        }

        public bool BindFlags()
        {
            throw new NotSupportedException();
        }

        public void RequestFlags()
        {
            throw new NotSupportedException();
        }

        public void Retry()
        {
            throw new NotSupportedException();
        }
    }

    private sealed class Probe(IMistType parameter) : IIndexProbe
    {
        public IndexReadings Readings { get; } = new();
        public bool Selected => true;
        public bool Ambiguous => false;
        public IMistType Parameter => parameter;
        public bool IsIndex => false;
        public bool IsRange => false;
        public bool MissingConstructor => false;
        public bool HasArguments => false;

        public bool ConvertsTo(IMistType target)
        {
            return ReferenceEquals(parameter, target);
        }

        public bool HoldsPartToMore()
        {
            return false;
        }
    }
}