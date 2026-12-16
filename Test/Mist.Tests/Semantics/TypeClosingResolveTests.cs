using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TypeClosingResolveTests
{
    private readonly ClassType integer = new("Int32", "Standard", new Scope(null), null, null);
    private readonly ClassType text = new("String", "Standard", new Scope(null), null, null);
    private readonly ClassType outer = new("Outer<>", "Probe", new Scope(null), null, null);
    private readonly TypeParameter outerParameter;

    public TypeClosingResolveTests()
    {
        outerParameter = new TypeParameter("T", 0, outer.Scope, outer);
        outer.TypeParametersList.Add(outerParameter);
    }

    [Fact]
    public void AliasExpandsThroughTheReceiverAndItsOwnArguments()
    {
        var map = new ClassType("Map<,>", "Probe", new Scope(null), null, null);
        map.TypeParametersList.Add(new TypeParameter("K", 0, map.Scope, map));
        map.TypeParametersList.Add(new TypeParameter("V", 1, map.Scope, map));

        var alias = new TypeAlias("Pair<>", "Probe", outer.Scope, outer, new TypeAliasDeclarationNode());
        var aliasParameter = new TypeParameter("U", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(aliasParameter);
        alias.AliasedType = new ConstructedType(map, [outerParameter, aliasParameter]);

        var interner = new TypeInterner();
        var closing = Closing(alias, [text], interner.GetOrCreateConstructedType(outer, [integer]));

        var resolved = Assert.IsType<ConstructedType>(closing.Resolve(interner));

        Assert.Same(map, resolved.Definition);
        Assert.Collection(resolved.TypeArguments, first => Assert.Same(integer, first), second => Assert.Same(text, second));
        Assert.Same(interner.GetOrCreateConstructedType(map, [integer, text]), resolved);
    }

    [Theory]
    [InlineData("member")]
    [InlineData("newtype")]
    [InlineData("enum")]
    public void ConstructibleKindResolvesToTheInternedInstance(string kind)
    {
        var interner = new TypeInterner();
        var enclosing = interner.GetOrCreateConstructedType(outer, [integer]);
        var (definition, arguments) = Constructible(kind);

        var resolved = Closing(definition, arguments, enclosing).Resolve(interner);

        Assert.Same(interner.GetOrCreateConstructedType(definition, [.. arguments], enclosing), resolved);
    }

    [Theory]
    [InlineData("member")]
    [InlineData("newtype")]
    [InlineData("enum")]
    public void ConstructibleKindWithoutAnInternerKeepsTheClosingsParts(string kind)
    {
        var enclosing = new ConstructedType(outer, [integer]);
        var (definition, arguments) = Constructible(kind);

        var resolved = Assert.IsType<ConstructedType>(Closing(definition, arguments, enclosing).Resolve(interner: null));

        Assert.Same(definition, resolved.Definition);
        Assert.Equal<IMistType>(arguments, resolved.TypeArguments);
        Assert.Same(enclosing, resolved.Enclosing);
    }

    [Fact]
    public void AliasWithoutATargetResolvesToNothing()
    {
        var alias = new TypeAlias("Pending<>", "Probe", outer.Scope, outer, new TypeAliasDeclarationNode());
        alias.TypeParametersList.Add(new TypeParameter("U", 0, alias.Scope, alias));

        Assert.Null(Closing(alias, [text], new ConstructedType(outer, [integer])).Resolve(new TypeInterner()));
    }

    [Fact]
    public void UnconstructibleKindResolvesToNothing()
    {
        Assert.Null(Closing(outerParameter, [text], enclosing: null).Resolve(new TypeInterner()));
    }

    private (IMistType Definition, IMistType[] Arguments) Constructible(string kind)
    {
        switch(kind)
        {
            case "member":
                var member = new ClassType("Inner<>", "Probe", outer.Scope, outer, null);
                member.TypeParametersList.Add(new TypeParameter("U", 0, member.Scope, member));
                return (member, [text]);

            case "newtype":
                var newtype = new Newtype("Wrapped<>", "Probe", outer.Scope, outer, new NewtypeDeclarationNode());
                newtype.TypeParametersList.Add(new TypeParameter("U", 0, newtype.Scope, newtype));
                return (newtype, [text]);

            default:
                return (new EnumType("Choice", "Probe", outer.Scope, outer, null), []);
        }
    }

    private static TypeClosing Closing(IMistType definition, IReadOnlyList<IMistType> arguments, ConstructedType? enclosing)
    {
        return new TypeClosing(definition, arguments, enclosing, new TypeReferenceNode(), BoundIn: null);
    }
}