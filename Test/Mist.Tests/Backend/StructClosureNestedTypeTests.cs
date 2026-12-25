using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructClosureNestedTypeTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;
    private readonly TypeParameter n;
    private readonly StructType part;
    private readonly TypeParameter asked = new("X", 0, new Scope(null), null);

    public StructClosureNestedTypeTests()
    {
        cell = Cell(slots, out n);
        part = new StructType("Part", "Probe", new Scope(cell.Scope), cell, null);
    }

    [Theory]
    [InlineData("array", "bare")]
    [InlineData("array", "tuple")]
    [InlineData("array", "generic")]
    [InlineData("array", "written")]
    [InlineData("stackalloc", "bare")]
    [InlineData("call", "bare")]
    [InlineData("call", "tuple")]
    [InlineData("call", "written")]
    [InlineData("instance call", "bare")]
    public void AStructsClosureCopiesTheSlotOfATypeNestedInTheStruct(string form, string named)
    {
        using var routes = SlotRoutes.Enter([n]);
        var used = Use(form, Named(named));

        Assert.Equal([n], SlotReach.StructClosureSlots(cell, Returned(Lambda(used))));
        Assert.Equal([n], SlotReach.StructClosureSlots(cell, new LocalFunctionStatement(
            new Method("Local", used.Type, [], new MemberModifiers()) { Body = HandBuiltModel.Block(Returned(used)) }, [])));
        Assert.Empty(SlotReach.StructClosureSlots(cell, Returned(used)));
    }

    [Theory]
    [InlineData("array")]
    [InlineData("call")]
    public void AStructNestedInAGenericCopiesTheSlotOfTheOuterType(string form)
    {
        var ring = Ring(slots, out var capacity);
        var inner = new StructType("Inner", "Probe", new Scope(ring.Scope), ring, null);
        var node = new StructType("Node", "Probe", new Scope(inner.Scope), inner, null);
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.Equal([capacity], SlotReach.StructClosureSlots(inner, Returned(Lambda(Use(form, node)))));
    }

    [Fact]
    public void AnAbsorbedClosureCopiesBothValuesOfAParameterTheTwoStructsCarry()
    {
        var ring = Ring(slots, out var capacity);
        var basis = new StructType("Basis", "Probe", new Scope(ring.Scope), ring, null);
        var derived = new StructType("Derived", "Probe", new Scope(ring.Scope), ring, null) { BaseType = new ConstructedType(basis, [], slots.Closed(ring, slots.Literal(7))) };
        var body = Returned(Lambda(Use("call", slots.Closed(ring, capacity))));
        using var routes = SlotRoutes.Enter([capacity]);
        using var inherited = SlotReach.OfInherited(InheritedSlots.Of(derived, new DiagnosticBag()));

        Assert.Equal([capacity, capacity.Settled], SlotReach.StructClosureSlots(basis, body, derived));
        Assert.Equal([capacity], SlotReach.StructClosureSlots(derived, body, derived));
    }

    [Fact]
    public void AClosureOverAPlainTypeCopiesNothing()
    {
        using var routes = SlotRoutes.Enter([n]);

        Assert.Empty(SlotReach.StructClosureSlots(cell, Returned(Lambda(Use("call", slots.Int)))));
        Assert.Empty(SlotReach.StructClosureSlots(cell, Returned(Lambda(Use("array", HandBuiltModel.Struct("Plain"))))));
    }

    [Theory]
    [InlineData("call", true)]
    [InlineData("construction", true)]
    [InlineData("array in a closure", true)]
    [InlineData("array", false)]
    public void AStampWrittenInsideALambdaReadsACopyOfTheStructsStoredDefault(string form, bool copied)
    {
        var t = Defaulted(cell);
        part.FieldsList.Add(new Field("Held", t, default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = part });
        var tester = Generic("Tester<>");
        var x = tester.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([n]);
        using var witnesses = ClosingWitnesses.Enter([asked, x]);

        var body = Returned(form switch
        {
            "construction" => new NewExpression(HandBuiltModel.Node(), slots.Closed(tester, part), [], null, [], []),
            "array in a closure" => Lambda(Use("array", part)),
            _ => Use(form, part),
        });

        Assert.Equal(copied ? [t] : [], BodyEmitter.StructDefaultCaptures(body, cell));
    }

    [Fact]
    public void ACopyEmittedPerInstantiationLeavesANestedTypeItIsClosedWithUnstamped()
    {
        using var routes = SlotRoutes.Enter([n]);
        var method = Static("Ask", slots.Int);
        method.TypeParametersList.Add(asked);

        Assert.True(StructStamp.Stamps(part));
        Assert.True(ClosingWitnesses.Carries(part, new HashSet<TypeParameter>()));

        using var copy = SlotReach.OfSpecialized(method, [part]).Reach;

        Assert.False(StructStamp.Stamps(part));
        Assert.False(ClosingWitnesses.Carries(part, new HashSet<TypeParameter>()));
    }

    private static TypeParameter Defaulted(StructType declaring)
    {
        var parameter = new TypeParameter("T", 1, declaring.Scope, declaring);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        declaring.TypeParametersList.Add(parameter);
        return parameter;
    }

    private IMistType Named(string named)
    {
        switch(named)
        {
            case "tuple":
                return new TupleType([part, slots.Int]);
            case "generic":
                part.TypeParametersList.Add(new TypeParameter("U", 0, part.Scope, part));
                return slots.Closed(part, slots.Int);
            case "written":
                return slots.Closed(cell, n);
            default:
                return part;
        }
    }

    private Expression Use(string form, IMistType type)
    {
        var size = HandBuiltModel.Literal(slots.Int, 2L);
        var storage = slots.Closed(slots.Array, type, slots.Literal(2));

        if(form is "array" or "stackalloc")
        {
            return form == "array"
                ? new ArrayCreationExpression(HandBuiltModel.Node(), type, size, storage)
                : new StackallocExpression(HandBuiltModel.Node(), type, size, storage);
        }

        var method = Static("Ask", slots.Int);
        method.TypeParametersList.Add(asked);
        Expression callee = form == "call"
            ? new MethodReferenceExpression(HandBuiltModel.Node(), method, [type])
            : new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(slots.Int, 1L), method.Name, slots.Int, [type]);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], slots.Int, method, null);
    }

    private static ReturnStatement Returned(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private static LambdaExpression Lambda(Expression body)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], body, null, isStatic: false, new FunctionType([], body.Type));
    }
}