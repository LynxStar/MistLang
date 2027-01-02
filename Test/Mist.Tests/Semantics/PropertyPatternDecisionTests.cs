using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PropertyPatternDecisionTests
{
    private static readonly ClassType Receiver = HandBuiltModel.Class("Receiver");
    private static readonly ClassType Stored = HandBuiltModel.Class("Stored");
    private static readonly ClassType Expanded = HandBuiltModel.Class("Expanded");
    private static readonly TypeAlias Alias = new("Named", "Probe", new Scope(null), null, new TypeAliasDeclarationNode());

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = typeof(PropertyPatternDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(PatternBinder).Assembly;

        Assert.All([typeof(PropertyReceiver), typeof(PropertySubpatterns), typeof(IPropertyReceiverSteps), typeof(IPropertySubpatternSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [InlineData("none", false, "present:Scrutinee name", "Scrutinee", false)]
    [InlineData("none", true, "present:Scrutinee name", "Scrutinee", true)]
    [InlineData("type", false, "present:Scrutinee name single tested:Receiver present:Receiver test:Receiver:False", "Receiver", false)]
    [InlineData("type", true, "present:Scrutinee name single tested:Receiver present:Receiver test:Receiver:True", "Receiver", true)]
    [InlineData("failed type", false, "present:Scrutinee name single tested:Receiver present:Receiver test:Receiver:True", "Receiver", true)]
    [InlineData("failed test", false, "present:Scrutinee name single tested:Receiver present:Receiver test:Receiver:False", "Receiver", true)]
    [InlineData("pack", false, "present:Scrutinee name single tested:<error> present:<error> test:<error>:True", "<error>", true)]
    [InlineData("alias", false, "present:Scrutinee name single expand alias tested:Expanded present:Expanded test:Expanded:False", "Expanded", false)]
    [InlineData("failed alias", false, "present:Scrutinee name single expand alias tested:Expanded present:Expanded test:Expanded:True", "Expanded", true)]
    public void TheLeadingTypeNarrowsTheReceiverBeforeMembersAreFound(string prefix, bool failed, string events, string type, bool expectedFailure)
    {
        var steps = new ReceiverSteps(prefix);

        var receiver = PropertyReceiver.Of(HandBuiltModel.Class("Scrutinee"), failed, ErrorType.Instance, steps);

        Assert.Equal(events, string.Join(" ", steps.Events));
        Assert.Equal(type, receiver.Type.Name);
        Assert.Equal(expectedFailure, receiver.IsFailed);
    }

    [Theory]
    [InlineData("", "declare:False", false, false)]
    [InlineData("stored stored", "find0 bind0:Stored:False:False find1 bind1:Stored:False:False declare:False", false, false)]
    [InlineData("failing stored", "find0 bind0:Stored:False:False find1 bind1:Stored:False:False declare:False", false, true)]
    [InlineData("static stored", "find0 answers refuse0:Static bind0:<error>:True:True find1 bind1:Stored:False:False declare:False", true, true)]
    [InlineData("missing stored", "find0 answers bind0:<error>:True:True find1 bind1:Stored:False:False declare:False", true, true)]
    [InlineData("silent stored", "find0 answers bind0:<error>:False:False find1 bind1:Stored:False:False declare:False", true, false)]
    [InlineData("absent stored", "find0 bind0:Stored:False:False", null, null)]
    [InlineData("stored absent", "find0 bind0:Stored:False:False find1 bind1:Stored:False:False", null, null)]
    public void SubpatternsBindInOrderAndOnlyARefusedNameLosesTheNarrowedType(string members, string events, bool? lost, bool? failed)
    {
        var steps = new MemberSteps(members);

        var bound = PropertySubpatterns.Bind(new TypeResolution(Receiver), steps.Count, ErrorType.Instance, steps, TypeReading.Instance);

        Assert.Equal(events, string.Join(" ", steps.Events));
        Assert.Equal(failed, bound?.IsFailed);
        Assert.Same(lost switch { null => null, true => ErrorType.Instance, false => Receiver }, bound?.NarrowedType);
    }

    [Fact]
    public void AFailedReceiverFailsEveryBindingWithoutRefusingAMember()
    {
        var steps = new MemberSteps("stored");

        var bound = PropertySubpatterns.Bind(new TypeResolution(Receiver, true), 1, ErrorType.Instance, steps, TypeReading.Instance);

        Assert.Equal("find0 bind0:Stored:False:True declare:True", string.Join(" ", steps.Events));
        Assert.Same(Receiver, bound?.NarrowedType);
        Assert.True(bound?.IsFailed);
    }

    [Fact]
    public void AReceiverThatAnswersNoMembersFormsNoPattern()
    {
        var steps = new MemberSteps("silent stored") { Answers = false };

        Assert.Null(PropertySubpatterns.Bind(new TypeResolution(Receiver), 2, ErrorType.Instance, steps, TypeReading.Instance));
        Assert.Equal("find0 answers", string.Join(" ", steps.Events));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownOrErrorReceiverAnswersWithItself(bool error)
    {
        IMistType receiver = error ? ErrorType.Instance : UnknownType.Instance;
        var steps = new MemberSteps("silent");

        var bound = PropertySubpatterns.Bind(new TypeResolution(receiver), 1, ErrorType.Instance, steps, TypeReading.Instance);

        Assert.Equal($"find0 bind0:{receiver.Name}:False:False declare:False", string.Join(" ", steps.Events));
        Assert.Same(receiver, bound?.NarrowedType);
        Assert.False(bound?.IsFailed);
    }

    [Fact]
    public void ASlotIsReadThroughTheReceiverBeforeItsDomain()
    {
        var steps = new MemberSteps("slot");

        _ = PropertySubpatterns.Bind(new TypeResolution(Receiver), 1, ErrorType.Instance, steps, TypeReading.Instance);

        Assert.Equal("find0 through expand bind0:Expanded:False:False declare:False", string.Join(" ", steps.Events));
    }

    [Theory]
    [InlineData("static field", SubpatternRefusal.Static)]
    [InlineData("static property", SubpatternRefusal.Static)]
    [InlineData("method", SubpatternRefusal.NotStorage)]
    [InlineData("type", SubpatternRefusal.NotStorage)]
    [InlineData("variant", SubpatternRefusal.NotStorage)]
    [InlineData("field", SubpatternRefusal.None)]
    [InlineData("property", SubpatternRefusal.None)]
    [InlineData("missing", SubpatternRefusal.None)]
    [InlineData("ambiguous", SubpatternRefusal.None)]
    public void ANameIsRefusedByWhatItNames(string named, object expected)
    {
        LookupResult found = named switch
        {
            "static field" or "field" => new FieldResult(
                new Field("Value", Stored, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = named == "static field" }), Receiver, []),
            "static property" or "property" => new PropertyResult(
                new Property("Value", Stored, new MemberModifiers { IsStatic = named == "static property" }), Receiver, []),
            "method" => new MethodGroupResult([]),
            "type" => new TypeResult(Stored),
            "variant" => new EnumMemberResult(new EnumMember("Value", false, null), Receiver),
            "ambiguous" => new AmbiguousResult([], 0),
            _ => new NotFoundResult(),
        };

        Assert.Equal(expected, PropertySubpatterns.RefusalOf(found, new MemberSteps("")));
    }

    private sealed class ReceiverSteps(string prefix) : IPropertyReceiverSteps
    {
        public List<string> Events { get; } = [];

        public IMistType Present(IMistType subject)
        {
            Events.Add($"present:{subject.Name}");
            return subject;
        }

        public TypeResolution? NamedType()
        {
            Events.Add("name");
            return prefix == "none" ? null : new TypeResolution(prefix.EndsWith("alias") ? Alias : Receiver, prefix == "failed type");
        }

        public IMistType? SingleType(IMistType named)
        {
            Events.Add("single");
            return prefix == "pack" ? null : named;
        }

        public IMistType Expand(ITypeAlias alias)
        {
            Assert.Same(Alias, alias);
            Events.Add("expand");
            return Expanded;
        }

        public bool IsFailed(ITypeAlias alias)
        {
            Events.Add("alias");
            return prefix == "failed alias";
        }

        public IMistType Tested(IMistType named)
        {
            Events.Add($"tested:{named.Name}");
            return named;
        }

        public TypeResolution Test(IMistType tested, bool isFailed)
        {
            Events.Add($"test:{tested.Name}:{isFailed}");
            return new TypeResolution(tested, prefix == "failed test");
        }
    }

    private sealed class MemberSteps(string members) : IPropertySubpatternSteps
    {
        private readonly string[] members = members.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        public int Count => members.Length;

        public bool Answers { get; init; } = true;

        public List<string> Events { get; } = [];

        public SubpatternStorage Storage(int index, IMistType receiver)
        {
            Events.Add($"find{index}");
            return members[index] switch
            {
                "static" => new SubpatternStorage(
                    null, new FieldResult(new Field("Value", Stored, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }), Receiver, []), false),
                "slot" => new SubpatternStorage(null, new TypeResult(Stored), false),
                "missing" => new SubpatternStorage(null, new NotFoundResult(), true),
                "silent" => new SubpatternStorage(null, new NotFoundResult(), false),
                _ => new SubpatternStorage(Stored, new NotFoundResult(), false),
            };
        }

        public TypeResult ThroughReceiver(TypeResult slot, IMistType receiver)
        {
            Assert.Same(Receiver, receiver);
            Events.Add("through");
            return new TypeResult(new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = Alias });
        }

        public IMistType Expand(ITypeAlias alias)
        {
            Assert.Same(Alias, alias);
            Events.Add("expand");
            return Expanded;
        }

        public bool AnswersMembers(IMistType receiver)
        {
            Events.Add("answers");
            return Answers;
        }

        public bool IsMethodGroup(LookupResult found)
        {
            return found is MethodGroupResult;
        }

        public bool IsEnumMember(LookupResult found)
        {
            return found is EnumMemberResult;
        }

        public void Refuse(int index, IMistType receiver, SubpatternRefusal refusal)
        {
            Assert.Same(Receiver, receiver);
            Events.Add($"refuse{index}:{refusal}");
        }

        public bool? BindMember(int index, LookupResult found, IMistType stored, bool isMemberFailed, bool isFailed)
        {
            Events.Add($"bind{index}:{stored.Name}:{isMemberFailed}:{isFailed}");
            return members[index] == "absent" ? null : members[index] == "failing";
        }

        public void Declare(IMistType receiver, bool isFailed)
        {
            Events.Add($"declare:{isFailed}");
        }
    }
}