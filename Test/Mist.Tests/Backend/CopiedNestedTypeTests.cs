using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CopiedNestedTypeTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly StructType cell;
    private readonly StructType sibling;
    private readonly ClassType tester;
    private readonly TypeParameter t;
    private readonly TypeParameter passed = new("X", 0, new Scope(null), null);

    public CopiedNestedTypeTests()
    {
        ring = Ring(slots, out capacity);
        cell = Nested("Cell");
        sibling = Nested("Sibling");
        tester = Generic("Tester<>");
        t = tester.TypeParametersList[0];
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("tuple")]
    [InlineData("tuple beside the body's own")]
    public void ACopyStampsTheNestedTypeItsBodyNamesAndNotTheOnePassedToIt(string written)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var copy = TypeEmitter.Specializing(Declared("Fresh", passed), [cell]);
        var element = Written(written);

        Assert.Null(StructStamp.Of(element, new DiagnosticBag()));
        Assert.False(StructStamp.Stamps(element));
        Assert.False(StructStamp.HoldsByValue(element));
        Assert.Contains("__Capacity", StructStamp.Of(cell, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.True(StructStamp.Stamps(cell));
        Assert.True(StructStamp.HoldsByValue(cell));
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("tuple")]
    public void AWitnessOfTheTypePassedToACopyReadsNoSlotOfTheCopy(string written)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var within = BodyEmitter.Within(ring);
        using var copy = TypeEmitter.Specializing(Declared("Fresh", passed), [cell]);

        Assert.EndsWith(".Plain", BodyEmitter.Witness(Written(written), null), StringComparison.Ordinal);
        Assert.Contains("(int)(__Capacity)", BodyEmitter.Witness(cell, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWitnessOfAUnionHoldingThePassedTypeReadsNoSlotOfTheCopy(bool declaredInTheGeneric)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var method = declaredInTheGeneric ? Declared("Fresh", passed) : Undeclared("Fresh", passed);
        using var copy = TypeEmitter.Specializing(method, [cell]);
        var union = slots.Refinements.Built.Interner.GetOrCreateUnionType([passed, slots.Int]);
        var diagnostics = new DiagnosticBag();

        using var emission = EmissionDiagnostics.Enter(diagnostics);

        Assert.DoesNotContain("__Capacity", BodyEmitter.Witness(union, diagnostics), StringComparison.Ordinal);
        Assert.False(diagnostics.HasErrors);
    }

    [Fact]
    public void AGenericClosedWithThePassedTypeIsHandedAPlainWitness()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var within = BodyEmitter.Within(ring);
        using var copy = TypeEmitter.Specializing(Declared("Fresh", passed), [cell]);
        var closing = slots.Closed(tester, passed);

        Assert.DoesNotContain("__Capacity", Emit(new NewExpression(HandBuiltModel.Node(), closing, [], null, [], null)), StringComparison.Ordinal);
        Assert.EndsWith(".Plain", Assert.Single(BodyEmitter.StaticOwnerValues(
            tester, new TypeReferenceExpression(HandBuiltModel.Node(), closing), null)), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyOfAnAnswerLeavesTheTypePassedToTheAnswersOwnParameterUnstamped()
    {
        var answering = new TypeParameter("Y", 0, new Scope(null), null);
        using var routes = SlotRoutes.Enter([capacity]);
        using var copy = TypeEmitter.Copying(Declared("Fresh", passed), Declared("Fresh", answering), [cell]);

        Assert.False(StructStamp.Stamps(answering));
        Assert.True(StructStamp.Stamps(cell));
    }

    [Theory]
    [InlineData("bare", true)]
    [InlineData("bare", false)]
    [InlineData("tuple", true)]
    [InlineData("tuple", false)]
    [InlineData("tuple beside a sibling", true)]
    public void ACopyAndTheBodyOfTheGenericNameOneClosingByTheSameValues(string written, bool declaredInTheGeneric)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(ring);
        var method = declaredInTheGeneric ? Declared("Add", passed) : Undeclared("Add", passed);

        string inCopy;
        using(TypeEmitter.Specializing(method, [cell]))
        {
            inCopy = BodyEmitter.Witness(Written(written), null);
        }

        var inBody = BodyEmitter.Witness(Written(written, cell), null);

        Assert.Equal(Values(inCopy), Values(inBody));
        Assert.Contains(".Keyed(", inBody, StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessOfATypePassedToACopyTestsAndStampsWithTheSlotAndKeysStorageWithoutIt()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(ring);

        var parts = BodyEmitter.Witness(cell, null).Split(".Keyed(");

        Assert.Contains("__w1.__Capacity == __Capacity", parts[0], StringComparison.Ordinal);
        Assert.Contains("__s => ", parts[0], StringComparison.Ordinal);
        Assert.DoesNotContain("__Capacity", parts[1], StringComparison.Ordinal);
        Assert.EndsWith(", null)", parts[1], StringComparison.Ordinal);
        Assert.Equal("__closing_T?.Key", StaticHolders.Key([t]));
    }

    [Fact]
    public void AWitnessBuiltFromAnotherIsKeyedByThatOnesKey()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(tester);

        var parts = BodyEmitter.Witness(new TupleType([t, slots.Int]), null).Split(".Keyed(");

        Assert.Contains("__closing_T.Is(", parts[0], StringComparison.Ordinal);
        Assert.Contains("__closing_T.Key.Is(", parts[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ANestedTypeNoCopyIsHandedIsNamedByItsSlotValue()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(ring);

        Assert.StartsWith("new MistClosing<Sibling>([(int)(__Capacity)], ", BodyEmitter.Witness(sibling, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyABodyThatReadsTheSlotRegistersTheDefaultOfATypePassedToACopy(bool inside)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        var body = new TypeReferenceExpression(HandBuiltModel.Node(), cell);

        Assert.False(StampVisibility.Registrable(cell));
        Assert.True(StampVisibility.Registrable(sibling));
        Assert.True(StampVisibility.Nameable(cell));
        Assert.Equal(inside, StampVisibility.Registers(body, [cell], inside ? ring : tester, cell));
    }

    private static string Values(string witness)
    {
        return witness.EndsWith(".Plain", StringComparison.Ordinal) ? "" : witness.Split("([")[1].Split("], ")[0];
    }

    private IMistType Written(string written, IMistType? argument = null)
    {
        return written switch
        {
            "tuple" => new TupleType([argument ?? passed, slots.Int]),
            "tuple beside the body's own" => new TupleType([argument ?? passed, cell]),
            "tuple beside a sibling" => new TupleType([argument ?? passed, sibling]),
            _ => argument ?? passed,
        };
    }

    private StructType Nested(string name)
    {
        var nested = new StructType(name, "Probe", new Scope(ring.Scope), ring, new BodyTypeTypeDeclarationNode())
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        ring.NestedTypes.Add(nested);
        return nested;
    }

    private Method Declared(string name, TypeParameter parameter)
    {
        var method = new Method(name, slots.Int, [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null), DeclaringType = ring };
        method.TypeParametersList.Add(parameter);
        return method;
    }

    private Method Undeclared(string name, TypeParameter parameter)
    {
        var method = Static(name, slots.Int);
        method.TypeParametersList.Add(parameter);
        return method;
    }
}