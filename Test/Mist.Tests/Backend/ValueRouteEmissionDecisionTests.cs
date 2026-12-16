using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Decisions <see cref="ValueRouteEmitter"/> takes over hand-built declarations (runtime-dependent-values design,
/// <em>The value route</em>): the constructor a value-routed class gets when nothing else would take its slots, the
/// re-encoding constraints a struct's view closes once, and the witness getter each implementing type answers per abstract.
/// </summary>
[Trait("Tier", "1")]
public sealed class ValueRouteEmissionDecisionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void AClassWithNoDefaultAndNoConstructorOfItsOwnIsGivenOneThatTakesAndSetsEverySlotInOrder()
    {
        var grid = Grid(out var rows, out var columns);
        grid.FieldsList.Add(Unanswered(grid));
        using var routes = SlotRoutes.Enter([rows, columns]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        Assert.True(ValueRouteEmitter.NeedsConstructor(grid));
        ValueRouteEmitter.EmitConstructor(grid, writer, diagnostics);

        Assert.Equal(["public Grid(int __Rows, int __Columns)", "{", "this.__Rows = __Rows;", "this.__Columns = __Columns;", "}"], Lines(writer));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("a declared constructor")]
    [InlineData("a default")]
    [InlineData("no value-routed slot")]
    public void AClassIsGivenNoSlotConstructorWhereSomethingElseBuildsIt(string shape)
    {
        var grid = Grid(out var rows, out var columns);

        if(shape != "a default")
        {
            grid.FieldsList.Add(Unanswered(grid));
        }

        if(shape == "a declared constructor")
        {
            grid.ConstructorsList.Add(new Constructor("Grid", grid, [], Public) { DeclaringType = grid });
        }

        using var routes = SlotRoutes.Enter(shape == "no value-routed slot" ? [] : [rows, columns]);

        Assert.False(ValueRouteEmitter.NeedsConstructor(grid));
    }

    [Fact]
    public void AStructViewWithTwoSlotsClosesItsReencodingConstraintsOnceAfterTheLast()
    {
        var pair = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Pair<>"), "A", slots.Int);
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int });
        pair.Modifiers = Public;
        TypeParameterDomainResolver.ProjectValues(pair);
        using var routes = SlotRoutes.Enter(pair.TypeParametersList);
        var writer = new CSharpWriter();

        ValueRouteEmitter.EmitView(pair, "public ", writer);

        var lines = Lines(writer);
        var view = lines.IndexOf("public interface Pairǀ");
        Assert.True(view >= 0, string.Join(Environment.NewLine, lines));
        Assert.Equal(
            [
                "public interface Pairǀ",
                "{",
                "int __A { get; }",
                "int __B { get; }",
                "Pair<TAǀ, TBǀ> ǀAs<TAǀ, TBǀ>()",
                "where TAǀ : IConstIntegral",
                "where TBǀ : IConstIntegral;",
                "}",
            ],
            lines[view..]);
    }

    [Fact]
    public void AnAbstractDeclaresItsWitnessAsAGetterAndATypeImplementingTwoSuchAbstractsAnswersEachUnderItsOwnName()
    {
        var checker = Witnessed("IChecker<>", out var checkerSlot);
        var sorter = Witnessed("ISorter<>", out var sorterSlot);
        var both = HandBuiltModel.Class("Both");
        both.Modifiers = Public;
        both.BaseAbstractTypes.AddRange([slots.Closed(checker, slots.Int), slots.Closed(sorter, slots.Refinements.Bool)]);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([checkerSlot, sorterSlot]);
        var diagnostics = new DiagnosticBag();

        Assert.Contains("MistClosing<T> __closing_T { get; }", Members(checker, diagnostics));
        Assert.Equal(
            [
                "MistClosing<int> Probe.IChecker<int>.__closing_T => MistClosing<int>.Plain;",
                "MistClosing<bool> Probe.ISorter<bool>.__closing_T => MistClosing<bool>.Plain;",
            ],
            Members(both, diagnostics).Where(line => line.Contains("__closing_T", StringComparison.Ordinal)));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private ClassType Grid(out TypeParameter rows, out TypeParameter columns)
    {
        var grid = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Grid<,>"), "Rows", slots.Int);
        grid.TypeParametersList.Add(new TypeParameter("Columns", 1, grid.Scope, grid) { IsDependent = true, Domain = (MistType)slots.Int });
        grid.Modifiers = Public;
        TypeParameterDomainResolver.ProjectValues(grid);
        (rows, columns) = (grid.TypeParametersList[0], grid.TypeParametersList[1]);
        return grid;
    }

    private static Field Unanswered(MemberType owner)
    {
        var shape = new AbstractType("IShape", "Probe", new Scope(null), null, null);
        return new Field("shape", shape, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
    }

    private static AbstractType Witnessed(string name, out TypeParameter parameter)
    {
        var abstractType = new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = Public };
        parameter = new TypeParameter("T", 0, abstractType.Scope, abstractType);
        abstractType.TypeParametersList.Add(parameter);
        return abstractType;
    }

    private static List<string> Members(MemberType type, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        _ = ValueRouteEmitter.EmitMembers(type, [], [], writer, diagnostics);
        return Lines(writer);
    }

    private static List<string> Lines(CSharpWriter writer)
    {
        return [.. writer.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}