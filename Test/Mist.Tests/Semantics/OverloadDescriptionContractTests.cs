using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class OverloadDescriptionContractTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void GroupingIsDeferredReenumerableOrdinalAndKeepsFirstKeyAndCandidateOrder()
    {
        var first = Taking("Same");
        var distinctCase = Taking("same");
        var later = Taking("Later");
        var fourth = Taking("Same");
        var fifth = Taking("Later");
        List<Method> candidates = [first, distinctCase, later, fourth, fifth];
        var sequence = OverloadFailure.PrintAlike(candidates);
        using var iterator = sequence.GetEnumerator();
        candidates.Add(Taking("Same"));

        Assert.True(iterator.MoveNext());
        Assert.Equal([first, fourth, candidates[5]], iterator.Current);
        candidates.Clear();
        Assert.True(iterator.MoveNext());
        Assert.Equal([later, fifth], iterator.Current);
        Assert.False(iterator.MoveNext());
        Assert.Empty(sequence);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ResolutionKeepsTheHiddenSpanLengthInStructuralSpelling(bool structural, int groups)
    {
        var first = Taking("Unused");
        var second = Taking("Unused");
        first.ParametersList[0].Type = new ConstructedType(built.Type("Span<,>"), [built.Type("Int32"), new UnknownValueType(built.Type("Int32"))]);
        second.ParametersList[0].Type = new ConstructedType(built.Type("Span<>"), [built.Type("Int32")]);

        Assert.Equal(groups, OverloadFailure.PrintAlike(new[] { first, second }, structural).Count());
        Assert.Equal("(Span<int>), (Span<int>)", OverloadFailure.DescribeSignatures(new[] { first, second }));
    }

    [Theory]
    [InlineData(false, "(T) where T : new(int, string), class where a stored E can be copied")]
    [InlineData(true, "(T)")]
    public void MethodAndEnclosingConditionsKeepTheirWrittenOrderAndCopiedWording(bool omit, string expected)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new ConstructorConstraint([built.Type("Int32"), built.Type("String")]));
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        var enclosing = new TypeParameter("E", 0, new Scope(null), null);
        enclosing.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Copied));
        var method = new Method("Run", built.Type("Void"), [new Parameter("p", parameter)], DeclarationFragments.Public);
        method.TypeParametersList.Add(parameter);
        if(!omit)
        {
            method.EnclosingConditions.Add(enclosing);
        }

        Assert.Equal(!omit, OverloadFailure.SpellsConditions(method));
        Assert.Equal(expected, OverloadFailure.DescribeSignatures(new[] { method }));
    }

    [Fact]
    public void CalleeIdentityPreservesRepeatedCandidatesAndSnapshotsBeforeMutation()
    {
        var first = Taking("One");
        var second = Taking("Two");
        var expected = string.Join('|', new[] { first, second, first }.Select(method => DiagnosticSnapshot.Symbol(method, "").Identity));
        var diagnostics = new DiagnosticBag();

        OverloadFailure.Report(new OverloadChoice<Method> { Selected = null, NoArityMatch = true },
            [first, second, first], [], "method 'Run'", HandBuiltModel.Node(), diagnostics);
        first.ParametersList.Clear();

        var occurrence = Assert.Single(diagnostics.Admitted);
        var callee = Assert.IsType<SymbolValue>(occurrence.Arguments[0]);
        Assert.Equal(expected, callee.Identity);
        Assert.Equal("method 'Run'", callee.Spelling);
    }

    private Method Taking(string name, string space = "Probe")
    {
        var type = new ClassType(name, space, new Scope(null), null, null);
        return new Method("Run", built.Type("Void"), [new Parameter("p", type)], DeclarationFragments.Public);
    }
}