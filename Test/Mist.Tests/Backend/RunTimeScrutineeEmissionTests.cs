using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RunTimeScrutineeEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box = HandBuiltModel.Class("Box<>");

    public RunTimeScrutineeEmissionTests()
    {
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
    }

    [Fact]
    public void AMemberPatternReadsAValueTheRuntimeBinderAnswersAtItsDeclaredType()
    {
        var point = HandBuiltModel.Struct("Point");
        var x = new Field("X", slots.Int, default, default) { DeclaringType = point };
        var one = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 1L));
        var members = new PropertyPattern(HandBuiltModel.Node(), point,
            [new PropertySubpattern(HandBuiltModel.Node(), x.Name, one, x.Type, new FieldResult(x, point, []))]);

        Assert.Equal("(Point)b.Part is { X: 1 }", Test(Read(point), members));
        Assert.Equal("(Point)b.Part is not { X: 1 }", Test(Read(point), new NegatedPattern(HandBuiltModel.Node(), point, members)));
        Assert.Equal("b.Part is Point p", Test(Read(point), new TypeTestPattern(HandBuiltModel.Node(), point, new LocalVariable("p", point))));
    }

    [Fact]
    public void AListPatternReadsTheElementsOfAnArrayWhoseElementTypeIsUnknown()
    {
        var array = slots.Closed(slots.Array, UnknownType.Instance, UnknownType.Instance);
        var list = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), UnknownType.Instance, null), IsSlice: false, UnknownType.Instance)], array);

        Assert.Equal(
            "MistUnknown.Enter<System.Array, object[]>((object)b.Part, __part0 => [.. (System.Linq.Enumerable.Cast<object>(__part0))]) is [var _]",
            Test(Read(array), list));
    }

    [Fact]
    public void ASwitchOverAUnionReadsTheCarrierTheMemberDeclares()
    {
        var union = new UnionType([slots.Int, slots.Refinements.String]);
        SwitchArm arm(IMistType type)
        {
            return new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), type, null, type), null, HandBuiltModel.Literal(slots.Int, 1L));
        }

        var choice = new SwitchExpression(HandBuiltModel.Node(), Read(union), [arm(slots.Int), arm(slots.Refinements.String)], slots.Int);

        Assert.StartsWith($"({TypeNameEmitter.Emit(union)})b.Part switch {{", PropertyPatternEmissionTests.Emit(choice), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADeconstructionReadsATupleTheRuntimeBinderAnswersAtItsDeclaredType(bool isBound)
    {
        var tuple = new TupleType([slots.Int, slots.Int]);
        var deconstruction = new TupleDeconstructionStatement([new LocalVariable("x", slots.Int), new LocalVariable("y", slots.Int)],
            isBound ? Read(tuple) : HandBuiltRefinements.Local(tuple, "t"));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitBlock(HandBuiltModel.Block(deconstruction), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"(int x, int y) = {(isBound ? "((int, int))b.Part" : "t")};", writer.ToString(), StringComparison.Ordinal);
    }

    private MemberAccessExpression Read(IMistType type)
    {
        var closing = slots.Closed(box, UnknownType.Instance);
        var part = new Field("Part", type, default, default) { DeclaringType = box };
        return new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing, "b"), part.Name, type, member: new FieldResult(part, closing, []));
    }

    private string Test(Expression value, Pattern pattern)
    {
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), value, pattern, slots.Refinements.Bool));
    }
}