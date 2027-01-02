using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ValueParameterConstructionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("params T x", "T")]
    [InlineData("T x", null)]
    [InlineData("params T | U x", null)]
    [InlineData("params int x", null)]
    [InlineData("params pure T x", null)]
    [InlineData("params T<U> x", null)]
    [InlineData("params T[] x", null)]
    [InlineData("params T? x", null)]
    [InlineData("params A.T x", null)]
    public void OnlyASimpleParamsNameRequestsPackLookup(string text, string? expected)
    {
        var list = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseParameterList);
        Assert.Equal(expected, ValueParameters.PackName(list.Parameter));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("T x", OwnershipKind.Borrowed, OwnershipKind.Borrowed, false, ByRefDirection.None, false)]
    [InlineData("readonly ref T x", OwnershipKind.Frozen, OwnershipKind.Frozen, true, ByRefDirection.In, true)]
    [InlineData("T x", OwnershipKind.ReadonlyRef, OwnershipKind.Unrestricted, true, ByRefDirection.In, false)]
    [InlineData("ref T x", OwnershipKind.Owned, OwnershipKind.Owned, false, ByRefDirection.Ref, true)]
    [InlineData("borrowed T x", OwnershipKind.Frozen, OwnershipKind.Borrowed, false, ByRefDirection.None, false)]
    public void ProjectionPreservesWrittenFlagsAndYieldsToExplicitOwnership(
        string text, OwnershipKind mode, OwnershipKind ownership, bool isReadonly, ByRefDirection direction, bool refFirst)
    {
        var f = new BindingFragments();
        var scope = new MemberScope(f.Types);
        var type = new TypeParameter("T", 0, scope, null) { ProjectedOwnership = mode };
        scope.DeclareType("T", type);
        var list = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseParameterList);
        var parameter = Assert.Single(new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics).Resolve(list, scope));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var expectedType = list.Parameter.OwnershipSpecifier is null ? type : f.Built.Interner.GetOrCreateQualifiedType(type, mode);
        Assert.Same(expectedType, parameter.Type);
        Assert.Equal(new ParameterModifier(isReadonly, direction != ByRefDirection.None, ownership, direction), parameter.Modifier);
        Assert.Equal(refFirst, parameter.RefPrecedesOwnership);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void MiddlePackRetainsItsSpreadOperandAndPublishesTheOriginalList()
    {
        var f = new BindingFragments();
        var scope = new MemberScope(f.Types);
        var pack = new TypeParameter("T", 0, scope, null) { PackKind = TypePackKind.Unbracketed };
        scope.DeclareType("T", pack);
        var marker = new ClassType("MarkerAttribute", "System", null, null, null)
        {
            BaseType = new ClassType("Attribute", "System", null, null, null),
        };
        f.Register(marker);
        var list = ParsedSyntax.Parse("int a, [Marker] params T b, int c", MistParser.WithPositions.ParseParameterList);
        var builder = new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics);
        var parameters = builder.Resolve(list, scope);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["a", "b", "c"], parameters.Select(p => p.Name));
        Assert.Same(list.Parameters[0], parameters[1].DeclarationNode);
        var attribute = Assert.Single(parameters[1].DeclaredAttributesList);
        Assert.Same(marker, attribute.AttributeType);
        Assert.Same(list.Parameters[0].Attributes[0].Attribute, attribute.Node);
        Assert.True(parameters[1].IsFlattened);
        var tuple = Assert.IsType<TupleType>(parameters[1].Type);
        Assert.Same(pack, Assert.IsType<SpreadType>(Assert.Single(tuple.ElementTypes)).Operand);
        Assert.Empty(builder.Resolve(null, scope));
        Assert.Same(parameters, scope.Parameters);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void MalformedReportsPrecedeSurplusDemotionThenPlacementAtTheOriginalSlots()
    {
        var f = new BindingFragments();
        const string text = "params (int a, int b) xs, params ref int y, params ref (int, int) z";
        var list = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseParameterList);
        var parameters = new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics).Resolve(list, f.Types);

        Assert.Equal([true, false, false], parameters.Select(p => p.IsFlattened));
        var reports = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0414", "MIST0414", "MIST0405", "MIST0405", "MIST0413"], reports.Select(d => d.Number.Value));
        var y = list.Parameters[0].Span.Start + 1;
        var z = list.Parameters[1].Span.Start + 1;
        Assert.Equal([y, z, y, z, 1], reports.Select(d => d.Position().Start.Column));
        Assert.Contains("cannot collect", reports[0].Message);
        Assert.Contains("passed by reference", reports[1].Message);
        Assert.Contains("after 'xs'", reports[3].Message);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ExplicitSpreadAndUnresolvedTypesKeepFailureAndSource()
    {
        var f = new BindingFragments();
        var list = ParsedSyntax.Parse("params T... xs, Missing y", MistParser.WithPositions.ParseParameterList);
        var parameters = new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics).Resolve(list, f.Types);

        Assert.All(parameters, p => Assert.True(p.IsFailed));
        Assert.Same(ErrorType.Instance, parameters[0].Type);
        Assert.Same(list.Parameter, parameters[0].DeclarationNode);
        Assert.Same(list.Parameters[0], parameters[1].DeclarationNode);
        var reports = f.Diagnostics.ToImmutableArray();
        Assert.Equal("MIST0420", reports[0].Number.Value);
        Assert.Equal("MIST0413", reports[^1].Number.Value);
        Assert.DoesNotContain(reports, d => d.Number.Value == "MIST0414");
    }
}