using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ConstraintResolutionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Item", true)]
    [InlineData("ITEM", false)]
    public void LookupSelectsTheFirstOrdinalMatch(string name, bool matched)
    {
        var scope = new Scope(null);
        var first = new TypeParameter("Item", 1, scope, null);

        var target = ConstraintClauses.Find(name, [new TypeParameter("item", 0, scope, null), first, new TypeParameter("Item", 2, scope, null)]);

        Assert.Same(matched ? first : null, target);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RemovingDuplicatesAdvancesOnlyWithinTheNewRanges()
    {
        var f = new BindingFragments();
        var target = new TypeParameter("T", 0, f.Scope, null);
        var inherited = new KeywordConstraint(TypeParameterConstraintKind.Struct);
        target.ConstraintsList.Add(inherited);
        var first = ParsedSyntax.Parse("where T: class, class", MistParser.WithPositions.ParseWhereClause);
        var second = ParsedSyntax.Parse("                            where T: readonly, readonly, mutable", MistParser.WithPositions.ParseWhereClause);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).ResolveGeneric([first, second], [target], f.Scope);

        Assert.Same(inherited, target.ConstraintsList[0]);
        Assert.Equal([TypeParameterConstraintKind.Struct, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Readonly,
            TypeParameterConstraintKind.Mutable], target.ConstraintsList.Select(bound => bound.Kind));
        Assert.Equal(["MIST0340", "MIST0673", "MIST0340", "MIST0339"], f.Diagnostics.Admitted.Select(d => d.Number.Value));
        Assert.Equal([0, 28, 28, 28], f.Diagnostics.Admitted.Select(d => Assert.IsType<SourceRange>(d.Location).Offset));
        Assert.True(target.HasInvalidConstraints);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACloneValidatesSharedNamesBeforeAppendingRecoveryBounds()
    {
        var f = new BindingFragments();
        var target = new TypeParameter("K", 0, f.Scope, null);
        var targets = new Dictionary<string, TypeParameter> { ["A"] = target, ["B"] = target };
        var first = ParsedSyntax.Parse("where B: class", MistParser.WithPositions.ParseWhereClause);
        var recovery = ParsedSyntax.Parse("                    where B: struct", MistParser.WithPositions.ParseWhereClause);
        var other = ParsedSyntax.Parse("                                        where A: struct", MistParser.WithPositions.ParseWhereClause);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).ResolveRenamed([first, recovery, other], targets, f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0339", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(first).Location, finding.Location);
        Assert.True(target.HasInvalidConstraints);
        Assert.Equal([TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Struct, TypeParameterConstraintKind.Struct],
            target.ConstraintsList.Select(bound => bound.Kind));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void LookupStopsAtTheSlotThenResumesAndRestoresTheOuterCompleterOnFailure()
    {
        var f = new BindingFragments();
        var scope = new MemberScope(f.Types);
        var producer = new AbstractType("IProducer", "Probe", scope, null, null);
        var slot = new TypeSlot("Output", 0, producer.Scope, producer);
        producer.TypeSlotsList.Add(slot);
        f.Register(producer);
        var receiver = new TypeParameter("T", 0, scope, null);
        var outer = new TypeParameter("X", 0, scope, null);
        scope.DeclareType("T", receiver);
        scope.DeclareType("X", outer);
        var target = new TypeParameter("U", 1, scope, null);
        var clause = ParsedSyntax.Parse("where U: T.Output", MistParser.WithPositions.ParseWhereClause);
        var bounds = ParsedSyntax.Parse("where T: IProducer, X.Output", MistParser.WithPositions.ParseWhereClause);
        var scopes = f.Builder.Resolver;
        var failure = new InvalidOperationException();
        Action<TypeParameter, Func<bool>> previous = (parameter, _) =>
        {
            Assert.Same(outer, parameter);
            var bound = Assert.IsType<TypeConstraint>(Assert.Single(target.ConstraintsList));
            Assert.Same(slot, Assert.IsType<AssociatedType>(bound.ConstraintType).Slot);
            throw failure;
        };
        scopes.ConstraintCompleter = previous;

        var resolver = new ConstraintResolver(f.Builder, scopes);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => resolver.ResolveGeneric([clause, bounds], [target, receiver], scope)));
        Assert.Same(previous, scopes.ConstraintCompleter);
    }
}