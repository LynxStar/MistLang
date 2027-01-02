using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class MemberFailureDecisionTests
{
    private static readonly ClassType Owner = HandBuiltModel.Class("Box<>");
    private static readonly ConstructedType Closed = new(Owner, [Owner]);

    [Fact]
    public void OnlyTheSelectedAssemblySuppliesTheFailureDecisions()
    {
        var target = typeof(MemberFailureDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(PostfixBinder).Assembly;
        foreach(var type in new[] { typeof(MemberFailures), typeof(IHiddenMemberSteps), typeof(IReceiverFailureSteps), typeof(IWithheldBinding) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(false, 1, "bind", "bound")]
    [InlineData(true, 0, "bind commit", "bound")]
    [InlineData(true, 1, "bind discard deferred", "deferred")]
    [InlineData(true, 2, "bind commit", "bound")]
    public void OnlyASingleReportOnAReceiverAwaitingAnalysisIsDeferred(bool isPending, int reports, string events, string result)
    {
        var steps = new Retention(isPending, reports);

        var retained = MemberFailures.Retain(steps.Receiver, steps.Bind, null, steps);

        Assert.Equal(events, string.Join(' ', steps.Events));
        Assert.Same(result == "bound" ? steps.Bound : steps.Error, retained);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(2)]
    public void ADeferredReportKeepsTheReceiverThenTheArgumentsAndFallsBackToTheReceiverAlone(int? count)
    {
        var steps = new Retention(isPending: true, reports: 1);
        var arguments = count is { } size ? Enumerable.Range(0, size).Select(_ => new Value()).ToArray() : null;

        _ = MemberFailures.Retain(steps.Receiver, steps.Bind, arguments, steps);

        Assert.Equal<IFailureValue>([steps.Receiver, .. arguments ?? []], steps.Children!);
        Assert.Same(steps.Receiver, steps.Fallback);
    }

    [Theory]
    [InlineData("field", true, true, true, "unknown hidden report")]
    [InlineData("property", true, true, true, "unknown hidden report")]
    [InlineData("property", true, true, false, "unknown hidden")]
    [InlineData("property", true, false, true, "unknown")]
    [InlineData("property", false, true, true, "")]
    [InlineData("missing", true, true, true, "")]
    public void OnlyStorageOfAnUnknownClosingIsJudgedAndReportedOnce(
        string found, bool isConstructed, bool isUnknown, bool isHidden, string events)
    {
        var steps = new Hiding(isUnknown, isHidden);
        LookupResult member = found switch
        {
            "field" => new FieldResult(new Field("F", Owner, default, default), Owner, []),
            "property" => new PropertyResult(new Property("P", Owner, default), Owner, []),
            _ => new NotFoundResult(),
        };

        Assert.Equal(events.EndsWith("report", StringComparison.Ordinal), MemberFailures.Hides(isConstructed ? Closed : null, member, steps));
        Assert.Equal(events, string.Join(' ', steps.Events));
    }

    private sealed class Value : IFailureValue
    {
        public IMistType Type => Owner;
    }

    private sealed class Retention(bool isPending, int reports) : IReceiverFailureSteps, IWithheldBinding
    {
        public List<string> Events { get; } = [];

        public Value Receiver { get; } = new();

        public Value Bound { get; } = new();

        public Value Error { get; } = new();

        public IReadOnlyList<IFailureValue>? Children { get; private set; }

        public IFailureValue? Fallback { get; private set; }

        public IFailureValue Value => Bound;

        public int Count => reports;

        public IFailureValue Bind()
        {
            Events.Add("bind");
            return Bound;
        }

        public bool NeedsAnalysis(IFailureValue receiver)
        {
            Assert.Same(Receiver, receiver);
            return isPending;
        }

        public IWithheldBinding Withhold(Func<IFailureValue> bind)
        {
            Assert.Same(Bound, bind());
            return this;
        }

        public IFailureValue Deferred(IWithheldBinding withheld, IReadOnlyList<IFailureValue> children, IFailureValue fallback)
        {
            Assert.Same(this, withheld);
            Events.Add("deferred");
            (Children, Fallback) = (children, fallback);
            return Error;
        }

        public void Commit()
        {
            Events.Add("commit");
        }

        public void Discard()
        {
            Events.Add("discard");
        }
    }

    private sealed class Hiding(bool isUnknown, bool isHidden) : IHiddenMemberSteps
    {
        public List<string> Events { get; } = [];

        public bool IsClosedWithUnknown(IConstructedType owner)
        {
            Assert.Same(Closed, owner);
            Events.Add("unknown");
            return isUnknown;
        }

        public HiddenMember? Hidden(LookupResult found, IConstructedType owner)
        {
            Assert.Same(Closed, owner);
            Events.Add("hidden");
            return isHidden ? new HiddenMember("P", "read", new TypeParameter("T", 0, Owner.Scope, Owner)) : null;
        }

        public void ReportHidden(HiddenMember hidden, IConstructedType owner)
        {
            Assert.Equal("P", hidden.Name);
            Assert.Same(Closed, owner);
            Events.Add("report");
        }
    }
}