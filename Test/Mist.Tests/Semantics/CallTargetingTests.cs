using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class CallTargetingTests
{
    private static readonly IMistType Item = HandBuiltModel.Class("Item");
    private static readonly IMistType Collection = HandBuiltModel.Class("Collection");
    private static readonly Facts Rules = new();

    [Fact]
    [Trait("Tier", "1")]
    public void TheBuildSelectsTheDecisionAssembly()
    {
        var expected = typeof(CallTargetingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.All([typeof(CallTargeting), typeof(CallSettlement), typeof(ICallTargeting), typeof(ICallSettlement)], type =>
            Assert.Equal(expected, type.Assembly.GetName().Name));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("fixed", 1, true)]
    [InlineData("fixed", 0, false)]
    [InlineData("fixed", 2, false)]
    [InlineData("default", 0, true)]
    [InlineData("collection", 0, true)]
    [InlineData("collection", 3, true)]
    [InlineData("pack", 1, true)]
    [InlineData("pack", 0, false)]
    [InlineData("pack", 3, false)]
    public void ArityKeepsExactCountsAndOnlyAdmittedFlattening(string kind, int count, bool expected)
    {
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var type = kind switch
        {
            "collection" => Collection,
            "pack" => new TupleType([new SpreadType(pack)]),
            _ => Item,
        };
        IParameter[] parameters = [new Parameter("value", type)
        {
            IsFlattened = kind is "collection" or "pack",
            HasNativeDefault = kind == "default",
        }];

        Assert.Equal(expected, CallTargeting.Fills(parameters, count, Rules, Rules));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void StatedArgumentsAreLazyAndASecondMatchStopsTheSearch()
    {
        var site = new Site([[], [new Parameter("a", Item)], [new Parameter("b", Item)], [new Parameter("c", Item)]]) { ArgumentCount = 1 };

        Assert.Equal(-1, CallTargeting.Sole(site, Rules, Rules));
        Assert.Equal(["stated:1", "stated:2"], site.Events);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    public void StatedGenericArityFiltersCandidates(int stated, int expected)
    {
        var site = new Site([[new Parameter("a", Item)]]) { ArgumentCount = 1, StatedTypes = Enumerable.Repeat(Item, stated).ToArray() };
        site.Generics.Add(new TypeParameter("T", 0, new Scope(null), null));

        Assert.Equal(expected, CallTargeting.Sole(site, Rules, Rules));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0, false, false, true, false)]
    [InlineData(2, false, false, true, true)]
    [InlineData(1, false, false, false, false)]
    [InlineData(1, true, false, true, true)]
    [InlineData(1, true, true, false, false)]
    public void PlanningDistinguishesCandidatesExplicitArgumentsAndInference(
        int count, bool generic, bool explicitTypes, bool settles, bool defers)
    {
        var site = new Site(Enumerable.Range(0, count).Select(_ => (IReadOnlyList<IParameter>)[]).ToArray()) { Explicit = explicitTypes };
        if(generic)
        {
            site.Generics.Add(new TypeParameter("T", 0, new Scope(null), null));
        }

        if(explicitTypes)
        {
            site.StatedTypes = [Item];
        }

        var plan = CallTargeting.Plan(site, Rules, Rules);

        Assert.Equal(count == 1 ? 0 : -1, plan.Sole);
        Assert.Equal(settles, plan.SettlesGroups);
        Assert.Equal(defers, plan.Defers);
        Assert.Equal(count == 1 && !explicitTypes, plan.InfersParameters);
        Assert.Null(plan.Pack);
        var expected = count == 1
            ? explicitTypes ? new[] { "path:0", "associate:0", "stated:0", "extend:0", "form:0" }
                : ["path:0", "associate:0", "stated:0", "form:0"]
            : new[] { "path:-1", "associate" };
        Assert.Equal(expected, site.Events.Skip(count));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AbsorptionKeepsPackIdentityAndTheInferenceFlag(bool owns, bool explicitTypes)
    {
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var site = new Site([[new Parameter("first", Item), new Parameter("rest", new TupleType([new SpreadType(pack)])) { IsFlattened = true }]])
        { Explicit = explicitTypes };
        site.Generics.Add(owns ? pack : new TypeParameter("Ts", 0, new Scope(null), null));

        var target = Assert.IsType<CallPackTarget>(CallTargeting.Absorbing(site, 0, Rules));

        Assert.Equal(1, target.Index);
        Assert.Same(owns ? pack : null, target.Own);
        Assert.Equal(!explicitTypes, target.Inferring);
    }

    private sealed class Site(IReadOnlyList<IReadOnlyList<IParameter>> candidates) : ICallTargeting
    {
        public int Count => candidates.Count;
        public int ArgumentCount { get; init; }
        public bool Explicit { get; init; }
        public List<ITypeParameter> Generics { get; } = [];
        public IReadOnlyList<IMistType>? StatedTypes { get; set; }
        public List<string> Events { get; } = [];

        public IReadOnlyList<IParameter> Parameters(int candidate)
        {
            return candidates[candidate];
        }

        public IReadOnlyList<ITypeParameter> TypeParameters(int candidate)
        {
            return Generics;
        }

        public IReadOnlyList<IMistType>? Stated(int candidate)
        {
            Events.Add($"stated:{candidate}");
            return StatedTypes;
        }

        public void Path(int sole)
        {
            Events.Add($"path:{sole}");
        }

        public void Associate()
        {
            Events.Add("associate");
        }

        public void AssociateCandidate(int sole)
        {
            Events.Add($"associate:{sole}");
        }

        public void Extend(int sole, IReadOnlyList<IMistType> stated)
        {
            Assert.Same(StatedTypes, stated);
            Events.Add($"extend:{sole}");
        }

        public void Form(int sole)
        {
            Events.Add($"form:{sole}");
        }
    }

    private sealed class Facts : IValueFacts, ICollectionFacts
    {
        public string EnumerableName => "Enumerable";
        public string SpanName => "Span";
        public string ReadOnlySpanName => "ReadOnlySpan";

        public bool Flattened(IParameter parameter)
        {
            return ((Parameter)parameter).IsFlattened;
        }

        public bool HasDefault(IParameter parameter)
        {
            return ((Parameter)parameter).HasNativeDefault;
        }

        public ITupleType? Tuple(IMistType entity)
        {
            return entity as TupleType;
        }

        public IMistType? SpreadOperand(IMistType entity)
        {
            return (entity as SpreadType)?.Operand;
        }

        public bool IsPack(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).IsPack;
        }

        public IMistType? Inner(IMistType entity)
        {
            return null;
        }

        public IMistType? ArrayElement(IMistType entity)
        {
            return ReferenceEquals(entity, Collection) ? Item : null;
        }

        public IMistType? Yielded(IMistType entity)
        {
            return null;
        }

        public IAddGroup? InstanceAdd(IMistType entity, IConcreteType definition)
        {
            return null;
        }

        public bool Implicit(IMistType source, IMistType target)
        {
            return ReferenceEquals(source, target);
        }

        public bool Identity(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right);
        }
    }
}