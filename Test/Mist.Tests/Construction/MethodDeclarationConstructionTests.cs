using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class MethodDeclarationConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void EnclosingConditionsFollowFirstMentionAndKeepTheirParametersBounds()
    {
        var host = Holder(null, "T", "U");
        var kept = new KeywordConstraint(TypeParameterConstraintKind.Readonly);
        host.TypeParametersList[1].ConstraintsList.Add(kept);

        var method = Declare(host, "void F<V>(V x) where U: class where V: struct where T: class where U: new() { }");

        Assert.Equal("MIST0673", Assert.Single(f.Diagnostics.Admitted).Number.Value);
        Assert.Equal(["U", "T"], method.EnclosingConditions.Select(condition => condition.Name));
        Assert.Same(host.TypeParametersList[1], method.EnclosingConditions[0].EnclosingParameter);
        Assert.Same(host.TypeParametersList[0], method.EnclosingConditions[1].EnclosingParameter);
        Assert.Same(kept, method.EnclosingConditions[0].ConstraintsList[0]);
        Assert.Equal([TypeParameterConstraintKind.Readonly, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Constructor],
            method.EnclosingConditions[0].ConstraintsList.Select(bound => bound.Kind));
        Assert.Equal(method.EnclosingConditions, Assert.IsType<MethodScope>(method.Scope).Conditions);
        var own = Assert.Single(method.TypeParametersList);
        Assert.Same(method, own.DeclaringMethod);
        Assert.Equal(TypeParameterConstraintKind.Struct, Assert.Single(own.ConstraintsList).Kind);
        Assert.Same(kept, Assert.Single(host.TypeParametersList[1].ConstraintsList));
    }

    [Fact]
    public void AMethodParameterShadowsTheProjectedSlotItIsNamedAfter()
    {
        var host = Holder(OwnershipKind.Borrowed, "T");

        var method = Declare(host, "void F<T>(T x) where T: owned { }");

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Empty(method.EnclosingConditions);
        Assert.Equal(TypeParameterConstraintKind.Owned, Assert.Single(Assert.Single(method.TypeParametersList).ConstraintsList).Kind);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Unrestricted)]
    public void AProjectionThatDoesNotOwnItsElementOmitsAnOwnedMethod(OwnershipKind mode)
    {
        var host = Holder(mode, "T");

        Builder().Resolve(Parse("void F(Missing x) where T: owned { }"), host);

        Assert.Empty(host.MethodsList);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData("owned", 0, false)]
    [InlineData("owned, class", 1, true)]
    public void OnlyABareOwnedClauseIsProvenByTheProjection(string bounds, int assumed, bool keeps)
    {
        var host = Holder(OwnershipKind.Owned, "T");
        host.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Mutable));

        var method = Declare(host, $"void F(T x) where T: {bounds} {{ }}");

        var condition = Assert.Single(method.EnclosingConditions);
        Assert.Equal(OwnershipKind.Owned, condition.ProjectedOwnership);
        Assert.Equal(assumed, Assert.IsType<MethodScope>(method.Scope).Conditions.Count);
        Assert.Equal(keeps, condition.ConstraintsList.Exists(bound => bound.Kind == TypeParameterConstraintKind.Mutable));
        Assert.Same(assumed == 0 ? host.TypeParametersList[0] : condition, Assert.Single(method.ParametersList).Type);
    }

    [Theory]
    [InlineData("borrow(input) Page F(borrowed Page input) { }", OwnershipKind.Borrowed, 0)]
    [InlineData("borrow(input) owned Page F(Page first, borrowed Page input) { }", OwnershipKind.Owned, 1)]
    [InlineData("borrow(missing) Page F(borrowed Page input) { }", OwnershipKind.Owned, null)]
    [InlineData("borrow(input) Page F(Page input) { }", OwnershipKind.Borrowed, null)]
    [InlineData("borrow(input) Int32 F(borrowed Page input) { }", OwnershipKind.Owned, null)]
    public void AReturnedLoanIsRecordedOrRefusedAtItsClause(string text, OwnershipKind ownership, int? lender)
    {
        f.Register(HandBuiltModel.OwnedClass("Page"));
        var node = Parse(text);
        var host = Holder(null);

        Builder().Resolve(node, host);

        var method = Assert.Single(host.MethodsList);
        Assert.Equal((ownership, lender), (method.ReturnOwnership, method.ReturnedLoanParameter));
        if(lender is not null)
        {
            Assert.Empty(f.Diagnostics.Admitted);
            return;
        }

        var refused = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0684", refused.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node.Loan!).Location, refused.Location);
        Assert.Equal(new NameValue(node.Loan!.Source.Lexeme), Assert.Single(refused.Arguments));
    }

    [Fact]
    public void AnUnresolvedReturnStaysFailedWithoutAnOwnershipClaim()
    {
        var method = Declare(Holder(null), "Missing F() { }");

        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.Admitted).Number.Value);
        Assert.True(method.ReturnTypeIsFailed);
        Assert.Equal((OwnershipKind.Unrestricted, null), (method.ReturnOwnership, method.ReturnedLoanParameter));
    }

    [Fact]
    public void ConstraintDistinctOverloadsAreRenumberedWithinTheirSignatureGroup()
    {
        var host = Holder(null);

        _ = Declare(host, "void F<T>(T x) where T: class { }");
        _ = Declare(host, "void F(Int32 x) { }");
        _ = Declare(host, "void F<U>(U y) where U: class { }");
        Assert.All(host.MethodsList, method => Assert.Null(method.ConstraintOverloadName));

        _ = Declare(host, "void G<T>(T x) where T: struct { }");
        _ = Declare(host, "void F<V>(V x) where V: struct { }");

        Assert.Equal(["F\u02B90", null, "F\u02B91", null, "F\u02B92"], host.MethodsList.Select(method => method.ConstraintOverloadName));
    }

    [Fact]
    public void OverloadsWithUnresolvedSignaturesShareOneGroup()
    {
        var host = Holder(null);

        _ = Declare(host, "void F<T>(Missing x) where T: class { }");
        _ = Declare(host, "void F<T>(Absent x, T y) where T: struct { }");

        Assert.Equal(["F\u02B90", "F\u02B91"], host.MethodsList.Select(method => method.ConstraintOverloadName));
    }

    private static MethodDeclarationNode Parse(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
    }

    private Method Declare(ClassType host, string text)
    {
        Builder().Resolve(Parse(text), host);
        return host.MethodsList[^1];
    }

    private MethodBuilder Builder()
    {
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        return new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver));
    }

    private ClassType Holder(OwnershipKind? mode, params string[] slots)
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, null);
        foreach(var slot in slots)
        {
            var parameter = new TypeParameter(slot, holder.TypeParametersList.Count, holder.Scope, holder) { ProjectedOwnership = mode };
            holder.TypeParametersList.Add(parameter);
        }

        return holder;
    }
}