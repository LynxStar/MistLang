using System.Reflection;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;
using SourceSpan = Storm.Runtime.SourceSpan;
using SourceText = Mist.Common.Source.SourceText;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// What one selection attempt keeps per candidate: the captures its dependent parameters bound, in order, and the
/// first slot it could not read.
/// </summary>
[Trait("Tier", "1")]
public sealed class DependentSlotsDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly SlotFacts facts;
    private readonly MemberType ring;
    private readonly TypeParameter n;
    private readonly Method first;
    private readonly Method second;

    public DependentSlotsDecisionTests()
    {
        facts = new SlotFacts(slots.Refinements.Built.Interner);
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        n = slots.Dependent("N");
        first = new Method("Same", slots.Int, [], default);
        second = new Method("Same", slots.Int, [], default);
    }

    private sealed class Argument(HandBuiltSlots slots, IMistType held) : ISlotArgument
    {
        public SyntaxNode Node { get; init; } = HandBuiltModel.Node(20);
        public IMistType Held => held;
        public bool HasContract { get; init; } = true;
        public bool CanCapture { get; init; } = true;
        public IReadOnlyList<IConstructedType> Ancestors { get; init; } = [];
        public List<string> Asked { get; } = [];
        public TypeResult? Read { get; private set; }

        public IMistType? Contract(ITypeParameter slot)
        {
            return HasContract ? slots.ZeroOrPositive : null;
        }

        public IReadOnlyList<IConstructedType>? PathTo(IMistType from, IMemberType ancestor)
        {
            Asked.Add($"path {from.Name} {ancestor.Name}");
            return Ancestors;
        }

        public string Text(SyntaxNode node)
        {
            return $"at{node.Span.Start}";
        }

        public ITrialCapture? Capture(TypeResult read, IMistType contract, ITypeParameter parameter, string writtenName)
        {
            Asked.Add($"capture {writtenName} {contract.Name} {parameter.Name}");
            Read = read;
            return CanCapture ? slots.Capture(new LocalVariable(writtenName, slots.Int)) : null;
        }
    }

    private static SyntaxNode Written(int start, int length)
    {
        return new TrueLiteralExpressionPrimaryNode { Span = new SourceSpan(start, length), Origin = new ParsedOrigin(new SourceText("hand-built.mist", new string(' ', start + length))) };
    }

    private static ConstructedType Unknowing(HandBuiltSlots slots, IMistType definition)
    {
        return slots.Closed(definition, UnknownType.Instance);
    }

    [Theory]
    [InlineData("no slots")]
    [InlineData("no such ordinal")]
    [InlineData("negative ordinal")]
    [InlineData("ordinary slot")]
    [InlineData("no argument")]
    [InlineData("no contract")]
    [InlineData("no capture")]
    public void ASlotThatCannotBeReadRecordsNothing(string reason)
    {
        var definition = reason == "no slots" ? HandBuiltModel.Enum("Kind", slots.Int) : (IMistType)ring;
        ring.TypeParametersList.Add(new TypeParameter("T", 1, ring.Scope, ring));
        ring.TypeParametersList.Add(new TypeParameter("M", 2, ring.Scope, ring) { IsDependent = true, Domain = (MistType)slots.Int });
        var ordinal = reason switch { "no such ordinal" => 3, "negative ordinal" => -1, "ordinary slot" => 1, "no argument" => 2, _ => 0 };
        var closing = new ConstructedType(definition, [UnknownType.Instance, UnknownType.Instance]);
        var argument = new Argument(slots, closing) { HasContract = reason != "no contract", CanCapture = reason != "no capture" };
        var kept = new DependentSlots(facts, []);

        Assert.Null(kept.Capture(first, n, argument, closing, ordinal));
        Assert.Empty(kept.CapturesOf(first));
        Assert.Equal(reason == "no capture" ? 1 : 0, argument.Asked.Count);
    }

    [Fact]
    public void ASlotIsFoundByItsOrdinalWhateverItsPosition()
    {
        ring.TypeParametersList.Insert(0, new TypeParameter("M", 1, ring.Scope, ring) { IsDependent = true, Domain = (MistType)slots.Int });
        var closing = new ConstructedType(ring, [UnknownType.Instance, UnknownType.Instance]);
        var argument = new Argument(slots, closing);

        Assert.NotNull(new DependentSlots(facts, []).Capture(first, n, argument, closing, 0));

        Assert.Same(ring.TypeParametersList[1], argument.Read?.Type);
        Assert.Null(argument.Read?.Path);
        Assert.Equal(["capture at20.Capacity ZeroOrPositiveInt N"], argument.Asked);
    }

    [Fact]
    public void AnInheritedSlotIsReadAlongTheOnePathToItsAncestor()
    {
        var derived = HandBuiltModel.Class("Derived<>");
        var path = new[] { Unknowing(slots, ring) };
        var closed = new Argument(slots, slots.Closed(derived, slots.Int)) { Ancestors = path };
        var plain = new Argument(slots, derived) { Ancestors = path };
        var kept = new DependentSlots(facts, []);

        foreach(var argument in new[] { closed, plain })
        {
            Assert.NotNull(kept.Capture(first, n, argument, path[0], 0));
            Assert.Same(path, argument.Read?.Path);
            Assert.Equal(["path Derived<> Ring<>", "capture at20.Capacity ZeroOrPositiveInt N"], argument.Asked);
        }
    }

    [Theory]
    [InlineData("20,1;20,1", 20)]
    [InlineData("5,10;18,9;10,30", 18)]
    [InlineData("21,4;10,10", 20)]
    [InlineData("10,11", 10)]
    public void ACaptureIsNamedFromTheFirstWrittenArgumentThatSpansTheBoundOne(string written, int start)
    {
        var nodes = written.Split(';').Select(span => span.Split(',').Select(int.Parse).ToArray()).Select(span => Written(span[0], span[1])).ToArray();
        var closing = Unknowing(slots, ring);
        var argument = new Argument(slots, closing);

        _ = new DependentSlots(facts, nodes).Capture(first, n, argument, closing, 0);

        Assert.StartsWith($"capture at{start}.Capacity", Assert.Single(argument.Asked), StringComparison.Ordinal);
    }

    [Fact]
    public void EachCandidateOwnsItsCapturesInTheOrderTheyWereMade()
    {
        var closing = Unknowing(slots, ring);
        var argument = new Argument(slots, closing);
        var kept = new DependentSlots(facts, []);

        var a = kept.Capture(first, n, argument, closing, 0);
        var b = kept.Capture(second, n, argument, closing, 0);
        var c = kept.Capture(first, n, argument, closing, 0);

        Assert.Equal([a!, c!], kept.CapturesOf(first));
        Assert.Equal([b!], kept.CapturesOf(second));
        Assert.Empty(new DependentSlots(facts, []).CapturesOf(first));
    }

    [Fact]
    public void OnlyTheFirstUninferredCandidatesFirstRefusalIsReportedAndNoneOfThemAfterASelection()
    {
        var m = slots.Dependent("M");
        var kept = new DependentSlots(facts, []);
        kept.Nested(first, n, slots.Closed(ring, new UnknownValueType(slots.Int)));
        kept.Nested(first, m, slots.Int);
        kept.Nested(second, m, slots.Int);

        var refusal = kept.Refuse(null, [first, second]);

        Assert.Same(n, refusal?.Parameter);
        Assert.Same(Unknowing(slots, ring), refusal?.Shown);
        Assert.Same(m, kept.Refuse(null, [second, first])?.Parameter);
        Assert.Null(kept.Refuse(null, [new Method("Same", slots.Int, [], default), first]));
        Assert.Null(kept.Refuse(null, []));
        Assert.Null(kept.Refuse(new SlotUse(first, TypeSubstitution.Empty, null, slots.Refinements.Built.Interner), [first]));
    }

    [Fact]
    public void ASelectedCallDoesNotReadAnUnknownSlotFromTheArgumentThatCarriesIt()
    {
        var count = new Method("Count", slots.Int, [new Parameter("r", slots.Closed(ring, n))], default);
        count.TypeParametersList.Add(n);
        var use = new SlotUse(count, TypeSubstitution.ForParameters([n], [UnknownType.Instance]), null, slots.Refinements.Built.Interner);

        Assert.Same(n, new DependentSlots(facts, []).Refuse(use, [])?.Parameter);
        Assert.Null(SlotCarriers.FirstUncarried(use, readsArguments: true, facts));
    }

    [Theory]
    [InlineData(typeof(DependentSlots))]
    [InlineData(typeof(SlotCarriers))]
    [InlineData(typeof(SlotRefusal))]
    public void EachDecisionComesFromTheSelectedAssemblyAlone(Type helper)
    {
        var expected = typeof(DependentSlotsDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(expected, helper.Assembly.GetName().Name);
        Assert.Same(helper, typeof(TypeInterner).Assembly.GetType(helper.FullName!) ?? helper);
    }
}