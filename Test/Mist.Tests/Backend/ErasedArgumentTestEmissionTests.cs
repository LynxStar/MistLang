using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ErasedArgumentTestEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sequence = new("Sequence<>", "Probe", new(null), null, null);
    private readonly ClassType list = HandBuiltModel.Class("List<>");

    public ErasedArgumentTestEmissionTests()
    {
        _ = DeclarationFragments.Parameter(sequence, sequence.Scope, "T");
        var element = DeclarationFragments.Parameter(list, list.Scope, "T");
        list.BaseAbstractTypes.Add(slots.Closed(sequence, element));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APositionalPatternOverAnUnknownValue_IsRefusedForASlotWhoseArgumentCarriesALength(bool binds)
    {
        var closing = slots.Closed(list, Four());

        Assert.Equal(["MIST0013"], Refusals(UnknownType.Instance, Positional(closing, binds, isTested: true)));
        Assert.Empty(Refusals(UnknownType.Instance, Positional(slots.Closed(list, slots.Int), binds, isTested: true)));
        Assert.Empty(Refusals(new TupleType([closing, slots.Int]), Positional(closing, binds, isTested: false)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANestedPositionalPattern_IsRefusedOnceForItsOutermostTest(bool isUnknown)
    {
        var inner = Positional(slots.Closed(list, Four()), binds: true, isTested: isUnknown);
        var type = new TupleType([inner.NarrowedType, slots.Int]);
        var outer = new TuplePattern(HandBuiltModel.Node(), [inner, Slot(slots.Int, binds: true)], type, isUnknown ? type : null, null);

        Assert.Equal(isUnknown ? ["MIST0013"] : [], Refusals(isUnknown ? UnknownType.Instance : type, outer));
    }

    [Theory]
    [InlineData("is")]
    [InlineData("switch")]
    [InlineData("as")]
    public void AUnionTest_IsRefusedWhereAnotherEntryCouldPassWithoutFixingTheLength(string site)
    {
        var fixing = slots.Closed(sequence, Four());
        var unsized = slots.Closed(list, slots.ArrayOf(new UnknownValueType(slots.Int)));

        Assert.Equal(["MIST0013"], UnionRefusals(site, fixing, new UnionType([fixing, unsized])));
        Assert.Empty(UnionRefusals(site, fixing, new UnionType([fixing, slots.Refinements.String])));
        Assert.Empty(UnionRefusals(site, fixing, new UnionType([fixing, slots.Closed(sequence, slots.Refinements.String)])));
    }

    private IReadOnlyList<string> UnionRefusals(string site, IMistType constituent, UnionType union)
    {
        var tested = slots.Closed(list, Four());

        if(site == "as")
        {
            return Refusals(new AsExpression(HandBuiltModel.Node(), Value(union), tested, AsConversionKind.UnionExtraction, constituent,
                new UnionType([tested, SizedSequenceTypes.VoidType])));
        }

        var test = new TypeTestPattern(HandBuiltModel.Node(), tested, null, constituent) { UnionInput = union };

        return site == "is"
            ? Refusals(union, test)
            : Refusals(new SwitchExpression(HandBuiltModel.Node(), Value(union),
                [new SwitchArm(null!, test, null, PropertyPatternEmissionTests.Number(1))], slots.Int));
    }

    private ConstructedType Four()
    {
        return slots.ArrayOf(slots.Literal(4));
    }

    private TuplePattern Positional(IMistType slot, bool binds, bool isTested)
    {
        var type = new TupleType([slot, slots.Int]);
        return new TuplePattern(HandBuiltModel.Node(), [Slot(slot, binds), Slot(slots.Int, binds)], type, isTested ? type : null, null);
    }

    private static Pattern Slot(IMistType type, bool binds)
    {
        return binds
            ? new CatchAllPattern(HandBuiltModel.Node(), type, new LocalVariable("held", type))
            : new TypeTestPattern(HandBuiltModel.Node(), type, null);
    }

    private IReadOnlyList<string> Refusals(IMistType subject, Pattern pattern)
    {
        return Refusals(new IsPatternExpression(HandBuiltModel.Node(), Value(subject), pattern, slots.Int));
    }

    private static LocalReferenceExpression Value(IMistType type)
    {
        return PropertyPatternEmissionTests.Reference("value", type);
    }

    private static IReadOnlyList<string> Refusals(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(expression, new CSharpWriter(), diagnostics);
        return [.. diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value)];
    }
}