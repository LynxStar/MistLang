using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// What <see cref="AbstractClosingEmitter"/> writes for an abstract with two value-routed slots (runtime-dependent-values
/// Requirements 9.7 and 11): the predicate a test or a read passes, where <c>unknown</c> admits every value and a literal
/// is compared, and the hidden answers a type implementing several closings gives for each slot.
/// </summary>
[Trait("Tier", "1")]
public sealed class AbstractClosingEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType pair;
    private readonly TypeParameter first;
    private readonly TypeParameter second;

    public AbstractClosingEmissionTests()
    {
        pair = new AbstractType("IPair<,>", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        first = new TypeParameter("A", 0, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int };
        second = new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int };
        pair.TypeParametersList.AddRange([first, second]);
        TypeParameterDomainResolver.ProjectValues(pair);
    }

    [Fact]
    public void ATestComparesEachLiteralSlotAndAnUnknownSlotAdmitsEveryValue()
    {
        using var routes = SlotRoutes.Enter([first, second]);
        var diagnostics = new DiagnosticBag();

        Assert.Equal("x.__Fits((__vA, __vB) => (__vA == 1) && (__vB == 3)) == 1", AbstractClosingEmitter.Test(Closed(slots.Literal(1), slots.Literal(3)), "x", diagnostics));
        Assert.Equal("x.__Fits((__vA, __vB) => (__vB == 3)) == 1", AbstractClosingEmitter.Test(Closed(UnknownType.Instance, slots.Literal(3)), "x", diagnostics));
        Assert.Equal("x.__Fits((__vA, __vB) => true) == 1", AbstractClosingEmitter.Test(Closed(new UnknownValueType(slots.Int), UnknownType.Instance), "x", diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AReadOfAnUnknownSlotAsksTheObjectWithTheOtherSlotsValueAndALiteralSlotIsItsValue()
    {
        using var routes = SlotRoutes.Enter([first, second]);
        var held = Closed(slots.Literal(1), UnknownType.Instance);

        Assert.Equal("1", AbstractClosingEmitter.Read(held, first, "p", diagnostics: null));
        Assert.Equal("p.__B((__vA, __vB) => (__vA == 1))", AbstractClosingEmitter.Read(held, second, "p", diagnostics: null));
    }

    [Fact]
    public void ATypeAtThreeClosingsCountsEveryClosingThePredicateAdmitsAndAnswersEachSlotFromTheFirstItAdmits()
    {
        using var routes = SlotRoutes.Enter([first, second]);
        var three = HandBuiltModel.Class("Three");
        three.BaseAbstractTypes.AddRange([Closed(slots.Literal(1), slots.Literal(10)), Closed(slots.Literal(2), slots.Literal(20)), Closed(slots.Literal(3), slots.Literal(30))]);
        var diagnostics = new DiagnosticBag();
        var declarations = new CSharpWriter();
        var answers = new CSharpWriter();

        Assert.True(AbstractClosingEmitter.EmitDeclarations(pair, declarations));
        Assert.True(AbstractClosingEmitter.EmitAnswers(three, answers, diagnostics));

        Assert.Equal(
            [
                "int __Fits(System.Func<int, int, bool> __admits);",
                "int __A(System.Func<int, int, bool> __admits);",
                "int __B(System.Func<int, int, bool> __admits);",
            ],
            Lines(declarations));
        Assert.Equal(
            [
                "int Probe.IPair.__Fits(System.Func<int, int, bool> __admits) => (__admits(1, 10) ? 1 : 0) + (__admits(2, 20) ? 1 : 0) + (__admits(3, 30) ? 1 : 0);",
                "int Probe.IPair.__A(System.Func<int, int, bool> __admits) => __admits(1, 10) ? 1 : __admits(2, 20) ? 2 : 3;",
                "int Probe.IPair.__B(System.Func<int, int, bool> __admits) => __admits(1, 10) ? 10 : __admits(2, 20) ? 20 : 30;",
            ],
            Lines(answers));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AClosingWhoseSlotHoldsNoValueIsRefusedRatherThanAnsweredWithAGuess()
    {
        using var routes = SlotRoutes.Enter([first, second]);
        var unsure = HandBuiltModel.Class("Unsure");
        unsure.BaseAbstractTypes.Add(Closed(slots.Literal(1), UnknownType.Instance));
        var diagnostics = new DiagnosticBag();

        using(EmissionDiagnostics.Enter(diagnostics))
        {
            _ = AbstractClosingEmitter.EmitAnswers(unsure, new CSharpWriter(), diagnostics);
        }

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.EmissionFallback.Number, refusal.Number);
    }

    private ConstructedType Closed(IMistType a, IMistType b)
    {
        return slots.Closed(pair, a, b);
    }

    private static string[] Lines(CSharpWriter writer)
    {
        return [.. writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim())];
    }
}