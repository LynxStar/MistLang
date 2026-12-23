using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class StructLayoutCycleDecisionTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType wrap;
    private readonly StructType phantom;

    public StructLayoutCycleDecisionTests()
    {
        (wrap, var stored) = Generic("Wrap");
        _ = Store(wrap, "inner", stored);
        (phantom, _) = Generic("Phantom");
        _ = Store(phantom, "count", built.Type("Int32"));
    }

    [Fact]
    public void AStructCannotStoreALargerConstructionOfItself()
    {
        var (bad, parameter) = Generic("Bad");
        var field = Store(bad, "next", Of(bad, Of(wrap, parameter)));

        var cycle = Assert.Single(Decide(wrap, bad));

        Assert.Same(bad, cycle.Owner);
        Assert.Equal(("Field", "next"), (cycle.Kind, cycle.Member));
        Assert.Same(field.DeclarationNode, cycle.Node);
    }

    [Theory]
    [InlineData(Holder.Direct, true)]
    [InlineData(Holder.Argument, true)]
    [InlineData(Holder.Tuple, true)]
    [InlineData(Holder.Optional, true)]
    [InlineData(Holder.Alias, true)]
    [InlineData(Holder.PhantomArgument, false)]
    [InlineData(Holder.ClassArgument, false)]
    [InlineData(Holder.CarriedUnion, false)]
    [InlineData(Holder.Function, false)]
    public void OnlyStorageInsideTheStructMakesACycle(Holder holder, bool cyclic)
    {
        var node = HandBuiltModel.Struct("Node");
        _ = Store(node, "next", holder switch
        {
            Holder.Direct => node,
            Holder.Argument => Of(wrap, Of(wrap, node)),
            Holder.Tuple => new TupleType([built.Type("Int32"), node]),
            Holder.Optional => new UnionType([node, built.Type("Void")]),
            Holder.Alias => new TypeAlias("Name", "Probe", null, null, null!) { AliasedType = node },
            Holder.PhantomArgument => Of(phantom, node),
            Holder.ClassArgument => new ConstructedType(built.Type("List"), [node]),
            Holder.CarriedUnion => new UnionType([node, built.Type("Int32")]),
            _ => new FunctionType([node], node),
        });

        Assert.Equal(cyclic, Decide(wrap, phantom, node).Count == 1);
    }

    [Fact]
    public void AMutualCycleIsReportedOnceAndEveryCyclicSlotOfItsFirstStructIsNamed()
    {
        var first = HandBuiltModel.Struct("First");
        var second = HandBuiltModel.Struct("Second");
        _ = Store(first, "itself", first);
        _ = Store(first, "other", second);
        _ = Store(first, "count", built.Type("Int32"));
        _ = Store(second, "back", first);

        Assert.Equal([(first, "itself"), (first, "other")], Decide(first, second).Select(cycle => (cycle.Owner, cycle.Member)));
    }

    [Fact]
    public void NestedConstructionsOfOneDefinitionAreFinite()
    {
        var (outer, held) = Generic("Outer");
        _ = Store(outer, "value", Of(wrap, held));
        var (relay, relayed) = Generic("Relay");
        _ = Store(relay, "value", Of(outer, relayed));
        var user = HandBuiltModel.Struct("User");
        _ = Store(user, "value", Of(outer, Of(relay, built.Type("Int32"))));

        Assert.Empty(Decide(wrap, outer, relay, user));

        _ = Store(user, "itself", Of(outer, Of(relay, user)));

        Assert.Equal("itself", Assert.Single(Decide(wrap, outer, relay, user)).Member);
    }

    [Fact]
    public void AUserOfACyclicStructIsNotReportedItself()
    {
        var (bad, parameter) = Generic("Bad");
        _ = Store(bad, "next", Of(bad, Of(wrap, parameter)));
        var user = HandBuiltModel.Struct("User");
        _ = Store(user, "value", Of(bad, built.Type("Int32")));

        Assert.Same(bad, Assert.Single(Decide(user, wrap, bad)).Owner);
    }

    [Fact]
    public void AStaticFieldIsNotStoredInsideTheStruct()
    {
        var node = HandBuiltModel.Struct("Node");
        _ = Store(node, "Zero", node, isStatic: true);

        Assert.Empty(Decide(node));
    }

    [Fact]
    public void ABaseThatStoresItsArgumentMakesItsDeriverACycle()
    {
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = Of(wrap, derived);

        var cycle = Assert.Single(Decide(wrap, derived));

        Assert.Same(derived, cycle.Owner);
        Assert.Equal("Base", cycle.Kind);
    }

    [Fact]
    public void ANewtypeRepeatsItsSourcesCycleWithoutASecondReport()
    {
        var source = HandBuiltModel.Struct("Source");
        _ = Store(source, "next", source);
        var clone = HandBuiltModel.Struct("Clone");
        clone.CloneSource = source;
        _ = Store(clone, "next", clone);

        Assert.Same(source, Assert.Single(Decide(clone, source)).Owner);
    }

    [Fact]
    public void TheFindingNamesTheSlotAndItsStruct()
    {
        var node = HandBuiltModel.Struct("Node");
        _ = Store(node, "next", node);
        var diagnostics = new DiagnosticBag();
        var context = built.Context(new StructLayoutCycleAnalyzer(), diagnostics);

        StructLayoutCycleAnalyzer.Report(context, Decide(node));

        var finding = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0720", finding.Number.Value);
        Assert.Equal("hand-built.mist", finding.Location.Path);
        Assert.StartsWith("Field 'next' of 'Node' stores another 'Node' by value", finding.Message, StringComparison.Ordinal);
    }

    private static IReadOnlyList<StructLayoutCycle> Decide(params StructType[] types)
    {
        return StructLayoutCycleAnalyzer.Decide(types);
    }

    private static (StructType Type, TypeParameter Parameter) Generic(string name)
    {
        var type = HandBuiltModel.Struct($"{name}<>");
        var parameter = new TypeParameter("T", 0, type.Scope, type);
        type.TypeParametersList.Add(parameter);
        return (type, parameter);
    }

    private static ConstructedType Of(IMistType definition, IMistType argument)
    {
        return new ConstructedType(definition, [argument]);
    }

    private static Field Store(StructType owner, string name, IMistType type, bool isStatic = false)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(owner.FieldsList.Count),
        };
        owner.FieldsList.Add(field);
        return field;
    }

    public enum Holder
    {
        Direct,
        Argument,
        Tuple,
        Optional,
        Alias,
        PhantomArgument,
        ClassArgument,
        CarriedUnion,
        Function,
    }
}