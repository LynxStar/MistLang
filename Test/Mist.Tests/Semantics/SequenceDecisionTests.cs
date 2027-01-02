using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class SequenceDecisionTests
{
    private readonly AbstractType enumerable = new("IEnumerable<>", "Standard", null, null, null);
    private readonly ClassType first = HandBuiltModel.Class("First");
    private readonly ClassType second = HandBuiltModel.Class("Second");
    private readonly ClassType third = HandBuiltModel.Class("Third");

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = typeof(SequenceDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(EnumerableElement).Assembly;

        Assert.All([typeof(SequenceElements), typeof(LoopMembers), typeof(ISequenceClosing), typeof(ISequenceFacts), typeof(ISequenceLifting), typeof(ILoopSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [InlineData(true, true, true, "First")]
    [InlineData(false, true, true, "Second")]
    [InlineData(false, false, true, "Third")]
    [InlineData(false, false, false, null)]
    public void AListedAbstractPrecedesAConformanceWhichPrecedesTheBase(bool listed, bool conformance, bool inherited, string? expected)
    {
        var subject = HandBuiltModel.Class("Subject", inherited ? Listing(HandBuiltModel.Class("Parent"), third) : null);
        if(listed)
        {
            _ = Listing(subject, first);
        }

        if(conformance)
        {
            subject.ConformancesList.Add(Conformance(subject, Sequence(second)));
        }

        Assert.Equal(expected, EnumerableElement.Of(subject)?.Name);
    }

    [Theory]
    [InlineData("listed")]
    [InlineData("conformance")]
    public void TheFirstOfSeveralSequencesInOneListSuppliesTheElement(string list)
    {
        var subject = HandBuiltModel.Class("Subject");
        foreach(var element in new[] { first, second })
        {
            if(list == "listed")
            {
                _ = Listing(subject, element);
            }
            else
            {
                subject.ConformancesList.Add(Conformance(subject, Sequence(element)));
            }
        }

        Assert.Same(first, EnumerableElement.Of(subject));
    }

    [Fact]
    public void AListedAbstractTheClosingDoesNotCopyIsPassedOver()
    {
        var subject = Listing(Listing(HandBuiltModel.Class("Subject"), first), second);
        var closing = new RecordingClosing { Withheld = subject.BaseAbstractTypes[0] };

        Assert.Same(second, SequenceElements.Of(subject, closing, SequenceFacts.Instance));
        Assert.Equal(subject.BaseAbstractTypes, closing.Asked);
    }

    [Fact]
    public void AListedAbstractPastTheAnswerIsNotAsked()
    {
        var subject = Listing(Listing(HandBuiltModel.Class("Subject"), first), second);
        var closing = new RecordingClosing();

        Assert.Same(first, SequenceElements.Of(subject, closing, SequenceFacts.Instance));
        Assert.Same(subject.BaseAbstractTypes[0], Assert.Single(closing.Asked));
    }

    [Theory]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public void TheSearchEndsPastThirtyTwoSteps(int steps, bool found)
    {
        var start = HandBuiltModel.Class("Step");
        var last = start;
        for(var step = 1; step < steps; step++)
        {
            var next = HandBuiltModel.Class("Step");
            last.BaseType = next;
            last = next;
        }

        _ = Listing(last, first);

        Assert.Same(found ? first : null, EnumerableElement.Of(start));
    }

    [Fact]
    public void ACyclicHierarchyHasNoElement()
    {
        var subject = HandBuiltModel.Class("Subject");
        subject.BaseType = subject;

        Assert.Null(EnumerableElement.Of(subject));
    }

    [Theory]
    [InlineData("Standard", "Array<,>", true)]
    [InlineData("Probe", "Array<,>", false)]
    [InlineData("Standard", "IEnumerable<>", true)]
    [InlineData("Probe", "IEnumerable<>", false)]
    public void OnlyTheStandardTypesGiveTheirFirstArgument(string space, string name, bool found)
    {
        var definition = new ClassType(name, space, null, null, null);

        Assert.Same(found ? first : null, EnumerableElement.Of(new ConstructedType(definition, [first, second])));
        Assert.Null(EnumerableElement.Of(new ConstructedType(definition, [])));
    }

    [Theory]
    [InlineData("ambient", true)]
    [InlineData("constructed", true)]
    [InlineData("self", false)]
    [InlineData("array", false)]
    public void OnlyAnAmbientSequenceOtherThanAnArrayLiftsItsElement(string shape, bool lifts)
    {
        var declared = shape == "array" ? new ClassType("Array<,>", "Standard", null, null, null) : Listing(HandBuiltModel.Class("Subject"), first);
        declared.Assembly = shape == "self" ? new MistAssembly("Probe", MistAssemblyKind.Self) : MistAssembly.Ambient;
        IMistType collection = shape is "constructed" or "array" ? new ConstructedType(declared, [first]) : declared;
        var lifting = new Lifting(second);

        Assert.Same(lifts ? second : first, SequenceElements.Bound(collection, SequenceClosing.Unclosed, SequenceFacts.Instance, lifting));
        Assert.Equal(lifts ? [first] : [], lifting.Lifted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEnumIsBoundAsALoopOnlyWhenItIsFlags(bool isFlags)
    {
        var subject = HandBuiltModel.Enum("Access", first);
        subject.IsFlags = isFlags;
        subject.Assembly = MistAssembly.Ambient;
        var lifting = new Lifting(second);

        Assert.Same(isFlags ? subject : null, SequenceElements.Bound(HandBuiltModel.Refined(subject), SequenceClosing.Unclosed, SequenceFacts.Instance, lifting));
        Assert.Empty(lifting.Lifted);
    }

    [Theory]
    [InlineData("alias")]
    [InlineData("refined")]
    [InlineData("constructed")]
    [InlineData("unresolved")]
    public void TheDeclarationIsReadThroughEveryWrapping(string shape)
    {
        var unresolved = new TypeAlias("Named", "Probe", new Scope(null), null, null!);
        IMistType subject = shape switch
        {
            "alias" => new TypeAlias("Named", "Probe", new Scope(null), null, null!) { AliasedType = HandBuiltModel.Refined(first) },
            "refined" => HandBuiltModel.Refined(new ConstructedType(first, [second])),
            "constructed" => new ConstructedType(first, [second]),
            _ => unresolved,
        };

        Assert.Same(shape == "unresolved" ? unresolved : first, SequenceElements.Declaring(subject));
    }

    [Fact]
    public void ALoopTakesItsFirstParameterlessInstanceMembersAndRecordsEachOnce()
    {
        var steps = new Steps(second);
        var start = steps.Method(first, "GetEnumerator", third);
        var advance = steps.Method(second, "MoveNext", third);
        var current = steps.Property(second, "Current");

        var members = LoopMembers.Of(first, steps);

        Assert.NotNull(members);
        Assert.Same(start, members.GetEnumerator);
        Assert.Same(advance, members.MoveNext);
        Assert.Same(current, members.Current);
        Assert.Equal(
            ["find First.GetEnumerator", "close First.GetEnumerator", "record GetEnumerator", "apply Third",
                "find Second.MoveNext", "close Second.MoveNext", "record MoveNext", "find Second.Current", "close Second.Current", "record Current"],
            steps.Log);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AnIncompleteEnumeratorKeepsWhatItHas(bool hasMoveNext, bool hasCurrent)
    {
        var steps = new Steps(second);
        var start = steps.Method(first, "GetEnumerator", second);
        var advance = hasMoveNext ? steps.Method(second, "MoveNext", third) : null;
        var current = hasCurrent ? steps.Property(second, "Current") : null;

        var members = LoopMembers.Of(first, steps);

        Assert.NotNull(members);
        Assert.Same(start, members.GetEnumerator);
        Assert.Same(advance, members.MoveNext);
        Assert.Same(current, members.Current);
        Assert.Equal(1 + (hasMoveNext ? 1 : 0) + (hasCurrent ? 1 : 0), steps.Log.Count(step => step.StartsWith("record", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("static")]
    [InlineData("parameter")]
    [InlineData("property")]
    [InlineData("absent")]
    public void ACollectionWithoutAParameterlessInstanceGetEnumeratorHasNoMembers(string shape)
    {
        var steps = new Steps(second);
        switch(shape)
        {
            case "static" or "parameter":
                steps.Refused(first, "GetEnumerator", isStatic: shape == "static");
                break;

            case "property":
                _ = steps.Property(first, "GetEnumerator");
                break;
        }

        Assert.Null(LoopMembers.Of(first, steps));
        Assert.Equal(["find First.GetEnumerator"], steps.Log);
    }

    [Fact]
    public void AnIntrinsicCollectionIsNotSearched()
    {
        var intrinsic = new ClassType("Intrinsic", "Probe", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var steps = new Steps(second);
        _ = steps.Method(intrinsic, "GetEnumerator", second);

        Assert.Null(LoopMembers.Of(new ConstructedType(intrinsic, [first]), steps));
        Assert.Empty(steps.Log);
    }

    private ConstructedType Sequence(IMistType element)
    {
        return new ConstructedType(enumerable, [element]);
    }

    private ClassType Listing(ClassType subject, IMistType element)
    {
        subject.BaseAbstractTypes.Add(Sequence(element));
        return subject;
    }

    private static ConformanceDeclaration Conformance(ClassType subject, IMistType target)
    {
        return new ConformanceDeclaration(subject, target, "Probe", [], [], new WithDeclarationNode());
    }

    private sealed class RecordingClosing : ISequenceClosing
    {
        public IMistType? Withheld { get; init; }

        public List<IMistType> Asked { get; } = [];

        public IMistType Apply(IMistType written)
        {
            return written;
        }

        public ISequenceClosing Within(IConstructedType enclosing)
        {
            return this;
        }

        public ISequenceClosing Bind(IMemberType definition, IReadOnlyList<IMistType> arguments)
        {
            return this;
        }

        public bool Conforms(IMemberType declaration, IMistType listed)
        {
            Asked.Add(listed);
            return !ReferenceEquals(listed, Withheld);
        }
    }

    private sealed class Lifting(IMistType answer) : ISequenceLifting
    {
        public List<IMistType> Lifted { get; } = [];

        public IMistType Lift(IMistType element)
        {
            Lifted.Add(element);
            return answer;
        }
    }

    private sealed class Steps(IMistType enumerator) : ILoopSteps, ISequenceClosing
    {
        private readonly Dictionary<(IMistType, string), LookupResult> found = [];

        public List<string> Log { get; } = [];

        public Method Method(ClassType owner, string name, IMistType returns)
        {
            var expected = Declared(name, returns, isStatic: false);
            found[(owner, name)] = new MethodGroupResult(
                [Declared(name, returns, isStatic: true), Declared(name, returns, isStatic: false, returns), expected, Declared(name, returns, isStatic: false)]);
            return expected;
        }

        public void Refused(ClassType owner, string name, bool isStatic)
        {
            found[(owner, name)] = new MethodGroupResult([isStatic ? Declared(name, owner, isStatic: true) : Declared(name, owner, isStatic: false, owner)]);
        }

        public Property Property(ClassType owner, string name)
        {
            var property = new Property(name, owner, new MemberModifiers());
            found[(owner, name)] = new PropertyResult(property, owner, []);
            return property;
        }

        public LookupResult Find(IMistType declaring, string name)
        {
            Log.Add($"find {declaring.Name}.{name}");
            return found.GetValueOrDefault((declaring, name)) ?? new NotFoundResult();
        }

        public IReadOnlyList<IMethod>? MethodsOf(LookupResult result)
        {
            return (result as MethodGroupResult)?.Methods;
        }

        public ISequenceClosing ClosingOfMethod(IMistType receiver, LookupResult result, IMethod method)
        {
            Log.Add($"close {receiver.Name}.{method.Name}");
            return this;
        }

        public ISequenceClosing ClosingOfProperty(IMistType receiver, PropertyResult result)
        {
            Log.Add($"close {receiver.Name}.{result.Declared.Name}");
            return this;
        }

        public void RecordMethod(IMethod method, ISequenceClosing closing)
        {
            Log.Add($"record {method.Name}");
        }

        public void RecordProperty(PropertyResult result, ISequenceClosing closing)
        {
            Log.Add($"record {result.Declared.Name}");
        }

        public IMistType Apply(IMistType written)
        {
            Log.Add($"apply {written.Name}");
            return enumerator;
        }

        public ISequenceClosing Within(IConstructedType enclosing)
        {
            return this;
        }

        public ISequenceClosing Bind(IMemberType definition, IReadOnlyList<IMistType> arguments)
        {
            return this;
        }

        public bool Conforms(IMemberType declaration, IMistType listed)
        {
            return true;
        }

        private static Method Declared(string name, IMistType returns, bool isStatic, params IMistType[] parameters)
        {
            return new Method(name, returns, [.. parameters.Select((type, i) => new Parameter($"p{i}", type))], new MemberModifiers { IsStatic = isStatic });
        }
    }
}