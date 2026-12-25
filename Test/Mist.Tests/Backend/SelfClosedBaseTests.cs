using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SelfClosedBaseTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly ConcreteType outer;
    private readonly TypeParameter first;
    private readonly TypeParameter second;
    private readonly StructType basis;

    public SelfClosedBaseTests()
    {
        outer = shapes.Type("B");
        first = GenericDefaultShapes.Parameter(outer, "K");
        second = GenericDefaultShapes.Parameter(outer, "V");
        basis = Nested("Basis");
        _ = GenericDefaultShapes.Slot(basis, "One", first);
        _ = GenericDefaultShapes.Slot(basis, "Two", second);
    }

    [Fact]
    public void AbsorbedMembersAndTheAncestor_AreSpelledWithTheParametersSwappedOnce()
    {
        var swap = Nested("Swap", Closed(basis, second, first));

        Assert.Equal(["V", "K"], Fields(swap));
        Assert.Equal(["Probe.B<V, K>.Basis"], Ancestors(swap));
    }

    [Fact]
    public void ABaseClosedOverATypeHoldingItsOwnParameter_IsSpelledOnce()
    {
        var sub = Nested("Sub", Closed(basis, new TupleType([first, second]), second));

        Assert.Equal(["(K, V)", "V"], Fields(sub));
        Assert.Equal(["Probe.B<(K, V), V>.Basis"], Ancestors(sub));
    }

    [Fact]
    public void ASwapOfASwap_NamesEachAncestorByItsWholeClosing()
    {
        var swap = Nested("Swap", Closed(basis, second, first));
        var again = Nested("Again", Closed(swap, second, first));

        Assert.Equal(["K", "V"], Fields(again));
        Assert.Equal(["Basis", "Probe.B<V, K>.Swap"], Ancestors(again));
    }

    [Fact]
    public void AnAbsorbedStaticMethod_ReadsTheDefaultPassedForTheParameterItsClosingFills()
    {
        first.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        second.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        var swap = Nested("Swap", Closed(basis, second, first));
        var build = new Method("Build", shapes.Integer, [], DeclarationFragments.Public) { DeclaringType = basis };

        using var reach = SlotReach.OfAbsorbingHolder(swap, build);

        Assert.Equal("__default_K", BodyEmitter.ReadDefault(second.Settled));
        Assert.Equal("__default_V", BodyEmitter.ReadDefault(first.Settled));
    }

    [Fact]
    public void AConversionToAnAbsorbedStruct_ReadsTheDefaultHeldByItsOperandForAParameterTheClosingLeft()
    {
        first.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        var grown = Nested("Grown", Closed(basis, new TupleType([first, second]), second));

        using var operand = SlotReach.OfConverted(grown, "value");

        Assert.Equal("value.__default_K", BodyEmitter.ReadDefault(first.Settled));
    }

    [Fact]
    public void AClosureOfAnAbsorbedMethod_CapturesTheFactoryAndDefaultOfTheParameterItsClosingFills()
    {
        first.ConstraintsList.AddRange([new KeywordConstraint(TypeParameterConstraintKind.Default), new ConstructorConstraint([])]);
        second.ConstraintsList.AddRange([new KeywordConstraint(TypeParameterConstraintKind.Default), new ConstructorConstraint([])]);
        var swap = Nested("Swap", Closed(basis, second, first));
        var zero = Closure(new DefaultExpression(HandBuiltModel.Node(), first));
        var built = Closure(new NewExpression(HandBuiltModel.Node(), first, [], null, [], null));

        using var inherited = TypeEmitter.Substituting([(ConstructedType)swap.BaseType!]);

        Assert.Equal([second], BodyEmitter.StructDefaultCaptures(zero, swap));
        Assert.Same(second, Assert.Single(BodyEmitter.StructFactoryCaptures(built, swap)).Parameter);
    }

    private static LambdaExpression Closure(Expression body)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], body, null, false, new FunctionType([], body.Type));
    }

    private StructType Nested(string name, MistType? baseType = null)
    {
        var type = new StructType(name, "Probe", new Scope(outer.Scope), outer, null) { Modifiers = DeclarationFragments.Public, BaseType = baseType };
        outer.NestedTypes.Add(type);
        return type;
    }

    private ConstructedType Closed(StructType nested, params IMistType[] arguments)
    {
        return new ConstructedType(nested, [], new ConstructedType(outer, arguments));
    }

    private static List<string> Fields(StructType type)
    {
        return [.. new StructFlattener(new DiagnosticBag()).Flatten(type).Fields.Select(field =>
        {
            using var inherited = TypeEmitter.Substituting(field.Path);
            var spelled = TypeNameEmitter.Emit(field.Type);
            Assert.Equal(spelled, TypeNameEmitter.Emit(field.Field.Type));
            return spelled;
        })];
    }

    private static List<string> Ancestors(StructType type)
    {
        return [.. StructFlattener.CollectAncestors(type).Select(ancestor =>
        {
            using var inherited = TypeEmitter.Substituting(ancestor.Path);
            return TypeNameEmitter.Emit(ancestor.Reference);
        })];
    }
}