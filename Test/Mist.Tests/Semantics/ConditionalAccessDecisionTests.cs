using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConditionalAccessDecisionTests
{
    private static readonly ClassType Written = HandBuiltModel.Class("Written");
    private static readonly ClassType Dropped = HandBuiltModel.Class("Dropped");
    private static readonly ClassType Projected = HandBuiltModel.Class("Projected<>");
    private static readonly ClassType Error = HandBuiltModel.Class("Error");
    private static readonly ClassType Present = HandBuiltModel.Class("Present");
    private static readonly ClassType Lifted = HandBuiltModel.Class("Lifted");

    [Fact]
    public void OnlyTheSelectedAssemblySuppliesTheAccessDecisions()
    {
        var target = typeof(ConditionalAccessDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(PostfixBinder).Assembly;
        foreach(var type in new[] { typeof(ConditionalAccess), typeof(ConditionalMember), typeof(IConditionalAccessSteps) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("refused", "admits access", "Member Error - unfailed - -")]
    [InlineData("hidden", "admits nonvoid:Written resolve unknown hidden report access", "Member Error found failed - -")]
    [InlineData("", "admits nonvoid:Written resolve unknown hidden close record type lift name access", "stored Lifted found unfailed Projected<> Present")]
    [InlineData("reported", "admits nonvoid:Written resolve unknown hidden close record type lift name access", "stored Lifted found failed Projected<> Present")]
    public void EachOutcomeStatesExactlyWhatTheAccessKeeps(string kind, string events, string member)
    {
        var steps = new Steps(kind);
        var receiver = new Value(Written);

        Assert.Same(steps.Result, ConditionalAccess.Bind(receiver, "Member", steps));

        Assert.Equal(events, string.Join(' ', steps.Events));
        Assert.Same(receiver, steps.Receiver);
        var made = steps.Member;
        Assert.Equal(member, $"{made.Name} {made.Type.Name} {(made.Found is null ? "-" : "found")} {(made.IsFailed ? "failed" : "unfailed")} "
            + $"{made.BoundReceiver?.Name ?? "-"} {made.Present?.Name ?? "-"}");
        Assert.Same(made.Found is null ? null : steps.Found, made.Found);
    }

    [Theory]
    [InlineData("Drop", "group implicit", true)]
    [InlineData("Drop", "group implicit undropped", false)]
    [InlineData("Drop", "group", false)]
    [InlineData("Member", "group implicit", false)]
    public void AWrittenDropReplacesOnlyAnInsertedOne(string name, string kind, bool replaces)
    {
        var steps = new Steps(kind);
        var receiver = new Value(Written);

        Assert.Same(steps.Result, ConditionalAccess.Bind(receiver, name, steps));

        Assert.Same(replaces ? steps.Task : receiver, steps.Receiver);
        Assert.Equal($"admits nonvoid:{(replaces ? "Dropped" : "Written")} resolve group", string.Join(' ', steps.Events));
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type => type;
    }

    private sealed class Closing : IClosingSubstitution
    {
    }

    private sealed class Steps(string kind) : IConditionalAccessSteps
    {
        private readonly Closing closing = new();

        public List<string> Events { get; } = [];

        public Value Result { get; } = new(Lifted);

        public Value Task { get; } = new(Dropped);

        public LookupResult Found { get; } = new PropertyResult(new Property("P", Present, default), Projected, []);

        public IFailureValue? Receiver { get; private set; }

        public ConditionalMember Member { get; private set; }

        IMistType IConditionalAccessSteps.Error => Error;

        public bool Admits(IMistType subject)
        {
            Assert.Same(Written, subject);
            Events.Add("admits");
            return kind != "refused";
        }

        public bool IsImplicitCall(IFailureValue receiver)
        {
            return kind.Contains("implicit");
        }

        IFailureValue? IConditionalAccessSteps.Dropped(IFailureValue receiver)
        {
            return kind.Contains("undropped") ? null : Task;
        }

        public IMistType NonVoid(IMistType subject)
        {
            Events.Add($"nonvoid:{subject.Name}");
            return Projected;
        }

        public MemberAnswer Resolve(IMistType owner, string name)
        {
            Assert.Same(Projected, owner);
            Events.Add("resolve");
            return new MemberAnswer(Found, new ConstructedType(Projected, [Present]), kind == "reported");
        }

        public bool HasMethods(LookupResult found)
        {
            return kind.Contains("group");
        }

        public IFailureValue Group(IFailureValue receiver, string name, MemberAnswer answer, IMistType owner)
        {
            Assert.Same(Projected, owner);
            Assert.Same(Found, answer.Found);
            Receiver = receiver;
            Events.Add("group");
            return Result;
        }

        public bool IsClosedWithUnknown(IConstructedType owner)
        {
            Events.Add("unknown");
            return true;
        }

        public HiddenMember? Hidden(LookupResult found, IConstructedType owner)
        {
            Events.Add("hidden");
            return kind == "hidden" ? new HiddenMember("P", "read", new TypeParameter("T", 0, Projected.Scope, Projected)) : null;
        }

        public void ReportHidden(HiddenMember hidden, IConstructedType owner)
        {
            Events.Add("report");
        }

        public IClosingSubstitution Close(MemberAnswer answer, IMistType owner)
        {
            Assert.Same(Projected, owner);
            Events.Add("close");
            return closing;
        }

        public void RecordStorage(LookupResult found, IClosingSubstitution closed)
        {
            Assert.Same(closing, closed);
            Events.Add("record");
        }

        public IMistType MemberType(MemberAnswer answer, IMistType owner, IClosingSubstitution closed)
        {
            Assert.Same(closing, closed);
            Assert.Same(Projected, owner);
            Events.Add("type");
            return Present;
        }

        public IMistType Lift(IMistType subject)
        {
            Assert.Same(Present, subject);
            Events.Add("lift");
            return Lifted;
        }

        public string StorageName(LookupResult found, string written)
        {
            Events.Add("name");
            return "stored";
        }

        public IFailureValue Access(IFailureValue receiver, ConditionalMember member)
        {
            (Receiver, Member) = (receiver, member);
            Events.Add("access");
            return Result;
        }
    }
}