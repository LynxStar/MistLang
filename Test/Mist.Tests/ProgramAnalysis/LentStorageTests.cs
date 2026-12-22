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

    private static InvocationExpression Call(HandBuiltRefinements h, Expression argument, IMistType reference, ByRefDirection direction, OwnershipKind ownership)
    {
        var parameter = new Parameter("value", reference, new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, ownership, direction));
        var method = new Method("Write", h.Int, [parameter], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(Node(), h.Literal(0L), [argument], h.Int, method, [reference]);
    }
}