using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

public sealed class CloneMatcherTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("plain", true)]
    [InlineData("definition", false)]
    [InlineData("parameter", false)]
    [InlineData("pack domain", false)]
    [InlineData("pack order", false)]
    public void RepeatedArgumentIdentityDependsOnTheKind(string kind, bool same)
    {
        var matcher = new CloneMatcher(new CloneRenaming());
        var first = Plain("Item");
        var second = Plain("Item");
        var domain = Plain("Types");
        var elements = new TypePackValue([first, domain]);
        (IMistType Left, IMistType Right) pair = kind switch
        {
            "plain" => (first, second),
            "definition" => (new ConstructedType(first, [domain]), new ConstructedType(second, [domain])),
            "parameter" => (Parameter(first), Parameter(second)),
            "pack domain" => (new LiftedType(domain, elements), new LiftedType(first, elements)),
            "pack order" => (new LiftedType(domain, elements), new LiftedType(domain, new TypePackValue([domain, first]))),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        Assert.Equal(same, matcher.Same(pair.Left, pair.Right));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("other source")]
    [InlineData("no clone")]
    [InlineData("no pattern")]
    [InlineData("wrong arity")]
    public void IneligibleInnerScopeHidesAMatchingOuterScope(string reason)
    {
        var outer = Pair();
        var inner = new CloneScope(outer, reason == "other source" ? Plain("Pair<,>") : outer.Source, new Scope(null))
        {
            Clone = reason == "no clone" ? null : Plain("Closed"),
            Arguments = reason == "no pattern" ? null : reason == "wrong arity" ? [] : outer.Arguments,
        };

        Assert.Null(new CloneMatcher(new CloneRenaming()).Rename(new Scope(inner), outer.Source, outer.Arguments!, new object()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("match")]
    [InlineData("mismatch")]
    [InlineData("foreign parameter")]
    [InlineData("nested arity")]
    [InlineData("nested definition")]
    public void ResolverClosesOnlyTheOwnedNestedPattern(string scenario)
    {
        var scope = Pair();
        var clone = scope.Clone!;
        var variable = clone.TypeParametersList[0];
        var unbound = Parameter(clone);
        var box = Plain("Box<>");
        var item = Plain("Item");
        scope.Arguments = [new ConstructedType(box, [scenario == "foreign parameter" ? Parameter(box) : variable]), variable];
        var definition = scenario == "nested definition" ? Plain("Box<>") : box;
        var nested = new ConstructedType(definition, scenario == "nested arity" ? [] : [item]);
        IMistType[] written = [nested, scenario == "mismatch" ? Plain("Other") : item];
        var resolver = new ScopeResolver(new BuilderContext(new ProgramModelClass(), new DiagnosticBag(), NullAmbientTypeProvider.Instance));

        var resolved = resolver.Construct(scope.Source, written, new Scope(scope));
        var expected = scenario == "match"
            ? resolver.Interner.GetOrCreateConstructedType(clone, [item, unbound])
            : resolver.Interner.GetOrCreateConstructedType(scope.Source, written);
        Assert.Same(expected, resolved);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyRepeatedSlotsRebuildChangedPartsInTheCallersPool()
    {
        var scope = Pair();
        var single = Parameter(scope.Clone!);
        var item = Plain("Item");
        var duplicate = new UnionType([item, item]);
        var outer = Plain("Outer<>");
        var inner = Plain("Nested");
        var owner = new ConstructedType(outer, [duplicate]);
        var nested = new ConstructedType(inner, [], owner);
        var domain = Plain("Types");
        var pack = new LiftedType(domain, new TypePackValue([duplicate]));
        var signature = new FunctionType([pack, nested], duplicate, isPure: true);
        var box = Plain("Box<,>");
        var variable = scope.Clone!.TypeParametersList[0];
        scope.Arguments = [new ConstructedType(box, [variable, single]), variable];
        var written = new ConstructedType(box, [signature, duplicate]);
        var pool = new TypeInterner();
        var normalizedOwner = pool.GetOrCreateConstructedType(outer, [item]);
        var normalizedNested = pool.GetOrCreateConstructedType(inner, [], normalizedOwner);
        var normalizedPack = pool.LiftPack(domain, new TypePackValue([item]));
        var normalized = pool.GetOrCreateFunctionType([normalizedPack, normalizedNested], item, isPure: true);

        var result = CloneRenaming.Rename(scope, scope.Source, [written, normalized], pool);

        Assert.Same(pool.GetOrCreateConstructedType(scope.Clone, [normalized, duplicate]), result);
        Assert.Same(duplicate, signature.ReturnType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AChangedNamedTupleKeepsItsLabelsOnTheInternedShape()
    {
        var scope = Pair();
        var item = Plain("Item");
        var duplicate = new UnionType([item, item]);
        var named = new NamedTupleType(new TupleType([item, duplicate]), ["first", null]);
        var pool = new TypeInterner();
        var shape = pool.GetOrCreateTupleType([item, item]);

        var result = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [named, shape], pool));

        var normalized = Assert.IsType<NamedTupleType>(Assert.Single(result.TypeArguments));
        Assert.Same(shape, normalized.Underlying);
        Assert.Same(named.ElementNames, normalized.ElementNames);
        Assert.Same(duplicate, named.ElementTypes[1]);
    }

    private static CloneScope Pair()
    {
        var source = Plain("Pair<,>");
        var clone = Plain("Repeated<>");
        var parameter = Parameter(clone);
        return new CloneScope(null, source, new Scope(null)) { Clone = clone, Arguments = [parameter, parameter] };
    }

    private static TypeParameter Parameter(ConcreteType owner)
    {
        var parameter = new TypeParameter("T", owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private static ClassType Plain(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null);
    }
}