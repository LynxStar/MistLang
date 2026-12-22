using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class LentStorageTests
{
    // Flow-sensitive-refinement-inference Requirements 2.4.1 and 3.6: a holder's declared type governs every write, and
    // a writable reference is a write of whatever the reference's own type admits.
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("positive", "int", false)]
    [InlineData("positive", "positive", true)]
    [InlineData("positive", "digit", true)]
    [InlineData("digit", "positive", false)]
    [InlineData("where", "int", false)]
    [InlineData("where", "positive", true)]
    [InlineData("int", "positive", true)]
    [InlineData("int", "int", true)]
    [InlineData("unit", "double", false)]
    [InlineData("unit", "unit", true)]
    [InlineData("unit", "half", true)]
    [InlineData("half", "unit", false)]
    public void AHolderKeepsItsRefinementOnlyUnderAReferenceThatCannotWritePastIt(string holder, string reference, bool kept)
    {
        var h = new HandBuiltRefinements();
        var types = new Dictionary<string, IMistType>
        {
            ["int"] = h.Int,
            ["double"] = h.Double,
            ["positive"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"),
            ["digit"] = h.Between(h.Int, 1L, 9L, "Digit"),
            ["where"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, null),
            ["unit"] = h.Between(h.Double, 0.0, 1.0, "Unit"),
            ["half"] = h.Between(h.Double, 0.0, 0.5, "Half"),
        };

        Assert.Equal(kept, LentStorage.Keeps(types[holder], types[reference]));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("below", "int", true)]
    [InlineData("below", "below", true)]
    [InlineData("below", "positive", true)]
    [InlineData("positive", "below", true)]
    [InlineData("under", "under", true)]
    [InlineData("positive", "int", false)]
    [InlineData("positive", "positive", false)]
    [InlineData("int", "below", false)]
    [InlineData("unit", "half", false)]
    public void ACallsOwnValuesDecideWheneverEitherTypeNamesAVariable(string holder, string reference, bool decides)
    {
        var h = new HandBuiltRefinements();
        var types = new Dictionary<string, IMistType>
        {
            ["int"] = h.Int,
            ["positive"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"),
            ["below"] = h.Refine(h.Int, ComparisonKind.LessThan, Local(h.Int, "limit"), null),
            ["under"] = h.Refine(h.Double, ComparisonKind.LessThan, Local(h.Double, "limit"), null),
            ["unit"] = h.Between(h.Double, 0.0, 1.0, "Unit"),
            ["half"] = h.Between(h.Double, 0.0, 0.5, "Half"),
        };

        Assert.Equal(decides, LentStorage.ReadsCall(types[holder], types[reference]));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(ByRefDirection.Ref, OwnershipKind.Unrestricted, true)]
    [InlineData(ByRefDirection.Out, OwnershipKind.Unrestricted, true)]
    [InlineData(ByRefDirection.In, OwnershipKind.Unrestricted, false)]
    [InlineData(ByRefDirection.None, OwnershipKind.Unrestricted, false)]
    [InlineData(ByRefDirection.Ref, OwnershipKind.Borrowed, false)]
    public void OnlyAWritableReferenceThatIsNoSlotBorrowLendsItsArgument(ByRefDirection direction, OwnershipKind ownership, bool lends)
    {
        var h = new HandBuiltRefinements();
        var held = Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"), "held");

        var lent = LentStorage.Of(Call(h, held, h.Int, direction, ownership));

        Assert.Equal(lends ? [(held, h.Int)] : [], lent);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void OnlyAWritableRefLocalLendsItsInitializer(bool isRef, bool isReadonly, bool lends)
    {
        var h = new HandBuiltRefinements();
        var held = Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"), "held");
        var alias = new LocalVariable("alias", h.Int) { IsRef = isRef, IsReadonly = isReadonly };

        var lent = LentStorage.Of(new LocalDeclarationStatement(alias, held));

        Assert.Equal(lends ? [(held, h.Int)] : [], lent);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("positive", "int", ByRefDirection.Ref, "MIST0272")]
    [InlineData("where", "int", ByRefDirection.Ref, "MIST0277")]
    [InlineData("digit", "positive", ByRefDirection.Ref, "MIST0273")]
    [InlineData("positive", "positive", ByRefDirection.Ref, null)]
    [InlineData("positive", "digit", ByRefDirection.Ref, null)]
    [InlineData("positive", "int", ByRefDirection.In, null)]
    [InlineData("int", "int", ByRefDirection.Ref, null)]
    public void ACallIsRefusedWhereItsReferenceCouldWritePastTheHoldersRefinement(string holder, string reference, ByRefDirection direction, string? expected)
    {
        var h = new HandBuiltRefinements();
        var types = new Dictionary<string, IMistType>
        {
            ["int"] = h.Int,
            ["positive"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"),
            ["digit"] = h.Between(h.Int, 1L, 9L, "Digit"),
            ["where"] = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, null),
        };
        var held = Local(types[holder], "held");

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Block(
            Give(held, h.Literal(5L)), Evaluate(Call(h, Read(held.Local), types[reference], direction, OwnershipKind.Unrestricted))));

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Number.Value);
    }

    // Pass(int n, int w, ref int x) where x < n lends x to Put(int m, ref int y) where y < m, to Wash(ref int y), or to
    // itself. A bound that names a variable is read with the call's own values (Requirements 1.2 and 6.2): the callee's
    // with m as the value passed, and what that admits must give back x < n.
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("put", "n", null, null)]
    [InlineData("put", "w", "above", "MIST0277")]
    [InlineData("put", "w", "below", null)]
    [InlineData("wash", "n", null, "MIST0277")]
    [InlineData("itself", "n", null, null)]
    [InlineData("itself", "w", "above", "MIST0277")]
    public void ACallIsJudgedWithItsBoundsReadAsTheCallBindsThem(string callee, string passed, string? guard, string? expected)
    {
        var h = new HandBuiltRefinements();
        var limit = new Parameter("n", h.Int);
        var other = new Parameter("w", h.Int);
        var n = Read(new LocalVariable("n", h.Int) { Parameter = limit });
        var w = Read(new LocalVariable("w", h.Int) { Parameter = other });
        var held = h.Refine(h.Int, ComparisonKind.LessThan, n, null);
        var holder = new Parameter("x", held, Lending);
        var x = Read(new LocalVariable("x", held) { Parameter = holder, IsRef = true });
        var pass = new Method("Pass", h.Int, [limit, other, holder], new MemberModifiers { IsStatic = true });
        var m = new Parameter("m", h.Int);
        var lent = h.Refine(h.Int, ComparisonKind.LessThan, Read(new LocalVariable("m", h.Int) { Parameter = m }), null);
        var put = new Method("Put", h.Int, [m, new Parameter("y", lent, Lending)], new MemberModifiers { IsStatic = true });
        var wash = new Method("Wash", h.Int, [new Parameter("y", h.Int, Lending)], new MemberModifiers { IsStatic = true });
        var value = passed == "n" ? n : w;
        var call = callee switch
        {
            "put" => new InvocationExpression(Node(), h.Literal(0L), [value, x], h.Int, put, [h.Int, lent]),
            "wash" => new InvocationExpression(Node(), h.Literal(0L), [x], h.Int, wash, [h.Int]),
            _ => new InvocationExpression(Node(), h.Literal(0L), [value, w, x], h.Int, pass, [h.Int, h.Int, held]),
        };
        var body = guard switch
        {
            "above" => Block(If(h.Binary(n, BinaryOperatorKind.LessThan, w), Evaluate(call))),
            "below" => Block(If(h.And(h.Binary(w, BinaryOperatorKind.LessThan, n), h.Binary(x, BinaryOperatorKind.LessThan, w)), Evaluate(call))),
            _ => Block(Evaluate(call)),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, member: pass);

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(5L, null)]
    [InlineData(0L, null)]
    [InlineData(-5L, "MIST0273")]
    public void AHolderOfANamedTypeIsKeptByABoundTheCallsValueProves(long passed, string? expected)
    {
        var h = new HandBuiltRefinements();
        var held = Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"), "held");
        var m = new Parameter("m", h.Int);
        var lent = h.Refine(h.Int, ComparisonKind.GreaterThan, Read(new LocalVariable("m", h.Int) { Parameter = m }), null);
        var sink = new Method("Sink", h.Int, [m, new Parameter("y", lent, Lending)], new MemberModifiers { IsStatic = true });

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Block(
            Give(held, h.Literal(7L)), Evaluate(new InvocationExpression(Node(), h.Literal(0L), [h.Literal(passed), Read(held.Local)], h.Int, sink, [h.Int, lent]))));

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "MIST0272")]
    [InlineData(true, null)]
    public void ARefLocalIsRefusedWhereItCouldWritePastTheHoldersRefinement(bool isReadonly, string? expected)
    {
        var h = new HandBuiltRefinements();
        var held = Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"), "held");
        var alias = new LocalVariable("alias", h.Int) { IsRef = true, IsReadonly = isReadonly };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Block(
            Give(held, h.Literal(5L)), new LocalDeclarationStatement(alias, Read(held.Local))));

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "MIST0272")]
    [InlineData(true, null)]
    public void ARefReturnIsRefusedWhereItsCallerCouldWritePastTheHoldersRefinement(bool isReadonly, string? expected)
    {
        var h = new HandBuiltRefinements();
        var held = Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"), "held");
        var slot = new Method("Slot", h.Int, [], new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = isReadonly });

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Block(
            Give(held, h.Literal(5L)), new ReturnStatement(Read(held.Local), h.Int, isRef: true)), member: slot);

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Number.Value);
    }

    private static ParameterModifier Lending => new(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);

    private static InvocationExpression Call(HandBuiltRefinements h, Expression argument, IMistType reference, ByRefDirection direction, OwnershipKind ownership)
    {
        var parameter = new Parameter("value", reference, new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, ownership, direction));
        var method = new Method("Write", h.Int, [parameter], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(Node(), h.Literal(0L), [argument], h.Int, method, [reference]);
    }
}