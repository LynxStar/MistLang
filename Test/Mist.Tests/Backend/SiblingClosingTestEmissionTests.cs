using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SiblingClosingTestEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ConstructedType one;
    private readonly UnionType union;

    public SiblingClosingTestEmissionTests()
    {
        var sized = HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        one = slots.Closed(sized, slots.Literal(1));
        union = new UnionType([one, slots.Closed(sized, slots.Literal(2))]);
    }

    [Fact]
    public void IsReadsTheAccessorThatAsksTheObject()
    {
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), one, new LocalVariable("a", one), one);

        Assert.StartsWith($"u.{UnionCarrierNames.NarrowingAccessor(one, union)}ForTest is ", Emit(pattern));
    }

    [Fact]
    public void IsNotNegatesTheAccessorThatAsksTheObject()
    {
        var pattern = new NegatedPattern(HandBuiltModel.Node(), union, new TypeTestPattern(HandBuiltModel.Node(), one, null, one));

        var emitted = Emit(pattern);
        Assert.Contains("&& !((", emitted, StringComparison.Ordinal);
        Assert.Contains($".{UnionCarrierNames.NarrowingAccessor(one, union)}ForTest is ", emitted, StringComparison.Ordinal);
    }

    private string Emit(Pattern pattern)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var test = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(union, "u"), pattern, slots.Refinements.Bool);
        var result = BodyEmitter.Render(test, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return result;
    }
}