using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ReceiverClauseConstructionTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("borrowed Config c", "frozen(c)", OwnershipKind.Frozen)]
    [InlineData("frozen Config c", "frozen(c)", OwnershipKind.Frozen)]
    [InlineData("readonly ref Config c", "readonly ref(c)", OwnershipKind.ReadonlyRef)]
    [InlineData("T c", "@discipline(c)", OwnershipKind.Owned)]
    public void ACaptureIsRecordedOnTheParameterTheMethodKeeps(string parameter, string clause, OwnershipKind expected)
    {
        var method = Build($"public void Keep({parameter}) with {clause} {{ }}");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var input = Assert.Single(method.ParametersList);
        Assert.Equal(expected, input.RetainedOwnership);
        Assert.Same(input, Assert.Single(Assert.IsType<MethodScope>(method.Scope).Parameters));
    }

    [Fact]
    public void RefusedClausesAreReportedInOrderAtThemselvesAndContextsAreStillBound()
    {
        var method = Build("public void Keep(Config c) with frozen(c) with Missing m with @discipline(c) with Config d with ref { }");

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0684", "MIST0298", "MIST0685", "MIST0561"], refusals.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal([28, 48, 58, 92], refusals.Select(diagnostic => diagnostic.Position().Start.Column));
        Assert.Equal(["m", "d"], method.ContextBindingsList.Select(binding => binding.Identifier));
        Assert.Equal(OwnershipKind.Unrestricted, Assert.Single(method.ParametersList).RetainedOwnership);
    }

    private Method Build(string declaration)
    {
        f.Register(HandBuiltModel.Class("Config"));
        var host = new ClassType("Holder", "Probe", f.Types, null, null);
        var slot = new TypeParameter("T", 0, host.Scope, host) { ProjectedOwnership = OwnershipKind.Owned };
        host.TypeParametersList.Add(slot);
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver))
            .Resolve(ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseMethodDeclaration), host);
        return Assert.Single(host.MethodsList);
    }
}