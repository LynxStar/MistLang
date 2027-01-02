using System.Reflection;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class MemberSettlementTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(typeof(MemberSettlement))]
    [InlineData(typeof(DelegateTraversal))]
    public void DecisionsComeOnlyFromTheSelectedAssembly(Type decisions)
    {
        var selected = typeof(MemberSettlementTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(selected, decisions.Assembly.GetName().Name);
        if(selected != "Mist.Core")
        {
            Assert.Null(typeof(MemberType).Assembly.GetType(decisions.FullName!));
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0, 63, 0)]
    [InlineData(6, 1, 0)]
    [InlineData(6, 63, 2)]
    [InlineData(7, 6, 2)]
    [InlineData(48, 32, 32)]
    [InlineData(int.MinValue, -1, int.MinValue)]
    public void TheNextPartIsTheLowestBothOwedAndRequested(int pending, int requested, int next)
    {
        Assert.Equal(next, MemberSettlement.Next(pending, requested));
        Assert.Equal(next != 0, MemberSettlement.Owes(pending, requested));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AddingPartsKeepsTheOnesAlreadyOwed()
    {
        Assert.Equal(7, MemberSettlement.Add(5, 6));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EachPartIsClearedBeforeItsSupplyAndAdditionsAreReadAfterIt()
    {
        var members = new Members { Pending = 2 | 4 | 16 };
        members.OnSupply = part =>
        {
            if(part == 2)
            {
                members.Pending |= 1 | 8;
            }
        };

        MemberSettlement.Settle(members, 1 | 2 | 4);

        Assert.Equal([(2, 4 | 16), (1, 4 | 8 | 16), (4, 8 | 16)], members.Supplied);
        Assert.Equal(8 | 16, members.Pending);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFailedSupplyIsNotRetriedAndLaterPartsStayOwed()
    {
        var members = new Members { Pending = 1 | 4, OnSupply = _ => throw new NotSupportedException() };

        _ = Assert.Throws<NotSupportedException>(() => MemberSettlement.Settle(members, 1 | 4));

        Assert.Equal(4, members.Pending);
        Assert.Equal(1, Assert.Single(members.Supplied).Part);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyConcreteOwnersContinuePastOperators()
    {
        Assert.Equal(
            [DelegateGroup.Methods, DelegateGroup.Operators, DelegateGroup.Constructors, DelegateGroup.CastOperators],
            Groups(HandBuiltModel.Class("Owner")));
        Assert.Equal([DelegateGroup.Methods, DelegateGroup.Operators], Groups(Shape()));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NoModelEntityExposesItsPendingMembers()
    {
        var exposed = typeof(MemberType).Assembly.GetTypes()
            .Where(type => type.IsClass && type.IsAssignableTo(typeof(IPendingMembers)) && (type.IsVisible || type.IsAssignableTo(typeof(IMistType))));

        Assert.Empty(exposed);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASettledReadAllocatesNothing()
    {
        var type = HandBuiltModel.Class("Owner");
        type.Owe(new Recording((_, _) => { }), MemberParts.Declarations);
        _ = type.MethodsList;

        var before = GC.GetAllocatedBytesForCurrentThread();
        for(var read = 0; read < 100; read++)
        {
            _ = type.MethodsList;
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANestedReadSeesTheListAsFarAsItIsFilledAndSettlesOnlyItsOwnPart()
    {
        var type = HandBuiltModel.Class("Owner");
        var other = HandBuiltModel.Class("Other");
        var supply = new Recording((target, part) =>
        {
            if(part == MemberParts.Declarations)
            {
                target.MethodsList.Add(Named("First"));
                _ = Assert.Single(target.MethodsList);
                Assert.Empty(target.UnprojectedMemberNames);
            }
        });
        type.Owe(supply, MemberParts.Names | MemberParts.Declarations | MemberParts.Attributes);
        other.Owe(supply, MemberParts.Declarations);

        _ = Assert.Single(type.MethodsList);

        Assert.Equal([(type, MemberParts.Declarations), (type, MemberParts.Names)], supply.Calls);
        Assert.True(other.OwesDeclarations);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ReadingNamesLeavesDeclarationsOwed()
    {
        var supply = new Recording((target, _) => target.UnprojectedMemberNames.Add("Hidden"));
        var type = HandBuiltModel.Class("Owner");
        type.Owe(supply, MemberParts.Names | MemberParts.Declarations);

        Assert.Equal("Hidden", Assert.Single(type.UnprojectedMemberNames));

        Assert.True(type.OwesDeclarations);
        Assert.Equal([(type, MemberParts.Names)], supply.Calls);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReplacedProviderSuppliesEveryRemainingPartAndAddingPartsKeepsIt()
    {
        var type = HandBuiltModel.Class("Owner");
        var second = new Recording((_, _) => { });
        var first = new Recording((target, _) => target.Owe(second, MemberParts.Declarations));
        type.Owe(first, MemberParts.Requirements | MemberParts.Names);
        type.Owe(MemberParts.DropKind);

        type.Settle(MemberParts.All);

        Assert.Equal([(type, MemberParts.Requirements)], first.Calls);
        Assert.Equal([(type, MemberParts.Names), (type, MemberParts.Declarations), (type, MemberParts.DropKind)], second.Calls);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DelegatesKeepGroupAndSourceOrderByIdentity()
    {
        var type = HandBuiltModel.Class("Owner");
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var cast = new CastOperator(ErrorType.Instance, new Parameter("value", ErrorType.Instance), isImplicit: true, modifiers);
        var constructor = new Constructor("Owner", ErrorType.Instance, [], modifiers);
        var op = new Operator(OperatorKind.Plus, ErrorType.Instance, [], modifiers);
        var later = Named("A");
        type.CastOperatorsList.Add(cast);
        type.ConstructorsList.Add(constructor);
        type.OperatorsList.Add(op);
        type.MethodsList.AddRange([Named("B"), later]);

        var walked = type.EnumerateDelegates().ToList();

        Assert.Equal([type.MethodsList[0], later, op, constructor, cast], walked, ReferenceEqualityComparer.Instance);
        Assert.All(walked, method => Assert.Null(method.Body));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheWalkSuppliesNothingUntilItMovesAndReadsALaterGroupOnlyWhenItArrives()
    {
        var supply = new Recording((target, _) => target.MethodsList.Add(Named("First")));
        var type = HandBuiltModel.Class("Owner");
        type.Owe(supply, MemberParts.Declarations);

        using var walk = type.EnumerateDelegates().GetEnumerator();
        Assert.Empty(supply.Calls);

        Assert.True(walk.MoveNext());
        _ = Assert.Single(supply.Calls);

        type.Owe(MemberParts.Declarations);
        Assert.Equal("First", walk.Current.Name);
        _ = Assert.Single(supply.Calls);

        Assert.False(walk.MoveNext());
        Assert.Equal(2, supply.Calls.Count);
    }

    private static List<DelegateGroup> Groups(IMemberType owner)
    {
        var groups = new List<DelegateGroup>();
        for(var group = DelegateTraversal.First(); group != DelegateGroup.None; group = DelegateTraversal.After(group, owner))
        {
            groups.Add(group);
        }

        return groups;
    }

    private static AbstractType Shape()
    {
        return new AbstractType("Shape", "Probe", new Scope(null), null, null);
    }

    private static Method Named(string name)
    {
        return new Method(name, ErrorType.Instance, [], new MemberModifiers { Accessibility = Accessibility.Public });
    }

    private sealed class Members : IPendingMembers
    {
        public int Pending { get; set; }
        public Action<int>? OnSupply { get; set; }
        public List<(int Part, int Left)> Supplied { get; } = [];

        public void Supply(int part)
        {
            Supplied.Add((part, Pending));
            OnSupply?.Invoke(part);
        }
    }

    private sealed class Recording(Action<MemberType, MemberParts> fill) : MemberSupply
    {
        public List<(MemberType Type, MemberParts Part)> Calls { get; } = [];

        public override void Supply(MemberType type, MemberParts part)
        {
            Calls.Add((type, part));
            fill(type, part);
        }
    }
}