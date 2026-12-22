using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class BaseMembersDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType root;
    private readonly ClassType middle;
    private readonly ClassType derived;
    private readonly ConstructedType throughMiddle;
    private readonly ConstructedType throughRoot;
    private readonly Field id;

    public BaseMembersDecisionTests()
    {
        root = Class("Root<>", "K");
        middle = Class("Middle<>", "M");
        derived = Class("Derived<,>", "A");
        derived.TypeParametersList.Add(new TypeParameter("B", 1, derived.Scope, derived) { IsDependent = true, Domain = (MistType)slots.Int });
        throughMiddle = slots.Closed(middle, derived.TypeParametersList[1]);
        throughRoot = slots.Closed(root, middle.TypeParametersList[0]);
        derived.BaseType = throughMiddle;
        middle.BaseType = throughRoot;
        id = Field("Id", root);
        root.FieldsList.Add(id);
    }

    [Fact]
    public void AConditionalReachUsesTheClosingItsOptionalReceiverHolds()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var receiver = HandBuiltRefinements.Local(new UnionType([closing, slots.Refinements.Built.Type("Void")]), "r");
        var get = new Method("Get", slots.Int, [], default) { DeclaringType = root };
        var count = new Property("Count", slots.Int, default) { DeclaringType = root };

        Assert.Same(closing, BaseMembers.Of(access(id.Name, new FieldResult(id, root, []), true))?.Closing);
        Assert.Same(closing, BaseMembers.Of(access(count.Name, new PropertyResult(count, root, []), true))?.Closing);
        Assert.Same(closing, BaseMembers.Of(new InvocationExpression(HandBuiltModel.Node(), access(get.Name, null, true), [], slots.Int, get, []))?.Closing);
        Assert.Null(BaseMembers.Of(access(id.Name, new FieldResult(id, root, []), false)));

        MemberAccessExpression access(string name, LookupResult? member, bool conditional)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, name, slots.Int, isConditional: conditional, member: member);
        }
    }

    [Fact]
    public void AMemberCopiedForAClosingIsReachedAsTheOneItsTypeDeclares()
    {
        var receiver = HandBuiltRefinements.Local(slots.Closed(root, UnknownType.Instance), "r");
        var get = new Method("Get", slots.Int, [], default) { DeclaringType = root };
        var count = new Property("Count", slots.Int, default) { DeclaringType = root };
        root.PropertiesList.Add(count);
        var copiedGet = new Method("Get", slots.Int, [], default) { DeclaringType = root, SourceDeclaration = get };
        var copiedCount = new Property("Count", slots.Int, default) { DeclaringType = root };

        Assert.Same(id, BaseMembers.Of(access("Id", new FieldResult(Field("Id", root), root, [])))?.Member);
        Assert.Same(count, BaseMembers.Of(access("Count", new PropertyResult(copiedCount, root, [])))?.Member);
        Assert.Same(get, BaseMembers.Of(new InvocationExpression(HandBuiltModel.Node(), access("Get", null), [], slots.Int, copiedGet, []))?.Member);

        MemberAccessExpression access(string name, LookupResult? member)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, name, slots.Int, member: member);
        }
    }

    [Fact]
    public void AnInheritedMemberIsReachedOnTheAncestorItsWholePathFixesAndForwardedWhereThePathCarriesTheUnknown()
    {
        var fixedAncestor = new Reach(id, slots.Closed(derived, UnknownType.Instance, slots.Literal(3)), [throughMiddle, throughRoot]);
        var unknownAncestor = fixedAncestor with { Closing = slots.Closed(derived, slots.Literal(3), UnknownType.Instance) };

        Assert.Equal(slots.Closed(root, slots.Literal(3)).FullyQualifiedName, BaseMembers.Owner(fixedAncestor)?.FullyQualifiedName);
        Assert.Null(BaseMembers.Owner(unknownAncestor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnknownNestedInAnAncestorsArgumentForwardsTheMember(bool contracted)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));
        IMistType unknown = contracted ? slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int) : UnknownType.Instance;
        var closing = slots.Closed(derived, unknown, slots.Literal(3));
        var held = Field("Held", holder);

        Assert.Null(BaseMembers.Owner(new Reach(held, closing, [slots.Closed(holder, slots.Closed(root, derived.TypeParametersList[0]))])));
        Assert.NotNull(BaseMembers.Owner(new Reach(held, closing, [slots.Closed(holder, slots.Closed(root, derived.TypeParametersList[1]))])));
    }

    [Fact]
    public void OnlyAnAbstractConstraintForwardsAMemberOfAFixedAncestorAndOnlyThatReachTakesAMarker()
    {
        var parent = Abstract("IParent<>");
        var sized = Abstract("ISized<>");
        var get = new Method("Get", slots.Int, [], default) { DeclaringType = parent };
        var fixedParent = slots.Closed(parent, slots.Literal(4));
        var direct = new Reach(get, slots.Closed(sized, UnknownType.Instance), [fixedParent]);
        var constrained = direct with { ThroughConstraint = true };
        var classConstrained = new Reach(id, slots.Closed(middle, UnknownType.Instance), [slots.Closed(root, slots.Literal(4))], ThroughConstraint: true);
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance)
        {
            [sized] = [new Forwarded(get, [fixedParent], ThroughConstraint: true)],
        };

        using var bases = SlotBases.Enter([sized], [], forwarded: forwarded);

        Assert.Equal(fixedParent.FullyQualifiedName, BaseMembers.Owner(direct)?.FullyQualifiedName);
        Assert.Null(BaseMembers.MarkerArgument(direct));
        Assert.Null(BaseMembers.Owner(constrained));
        Assert.Equal("default(Probe.ISizedǀ1ǀAny.ǀSlot_0)", BaseMembers.MarkerArgument(constrained));
        Assert.Equal(slots.Closed(root, slots.Literal(4)).FullyQualifiedName, BaseMembers.Owner(classConstrained)?.FullyQualifiedName);
    }

    [Fact]
    public void APatternReadKeepsOnlyThePathAboveTheTypeItTests()
    {
        var read = Read(new FieldResult(id, root, [throughMiddle, throughRoot]));

        Assert.Equal([throughMiddle, throughRoot], BaseMembers.PatternRead(slots.Closed(derived, UnknownType.Instance, UnknownType.Instance), read)?.Path);
        Assert.Equal([throughRoot], BaseMembers.PatternRead(slots.Closed(middle, UnknownType.Instance), read)?.Path);
        var own = Assert.IsType<Reach>(BaseMembers.PatternRead(slots.Closed(root, UnknownType.Instance), read));
        Assert.Null(own.Path);
        Assert.Same(id, own.Member);
    }

    [Fact]
    public void APatternCanBeReadFromATypeOnlyWhereThatTypeHasEveryMemberItNames()
    {
        var own = new Property("Own", slots.Int, default) { DeclaringType = derived };
        var inherited = Read(new FieldResult(id, root, [throughMiddle, throughRoot]));
        var derivedOnly = Read(new PropertyResult(own, derived, []));

        Assert.True(canRead(root, inherited));
        Assert.True(canRead(middle, inherited));
        Assert.True(canRead(derived, derivedOnly));
        Assert.False(canRead(middle, derivedOnly));
        Assert.False(canRead(middle, inherited, derivedOnly));

        bool canRead(MemberType type, params PropertySubpattern[] reads)
        {
            return BaseMembers.PatternCanReadFrom(type, new PropertyPattern(HandBuiltModel.Node(), slots.Closed(derived, UnknownType.Instance, UnknownType.Instance), reads));
        }
    }

    [Theory]
    [InlineData(true, "ǀRef_Id")]
    [InlineData(false, null)]
    public void APatternNamesAForwarderOnlyWhereTheDeclarationHasABase(bool based, string? expected)
    {
        using var bases = SlotBases.Enter(based ? [root] : [], []);

        Assert.Equal(expected, BaseMembers.PatternForwarder(slots.Closed(root, UnknownType.Instance), new FieldResult(id, root, [])));
    }

    [Fact]
    public void ACarrierAnswersAnInheritedMemberOnTheAncestorAtItsOwnParameters()
    {
        var plain = HandBuiltModel.Class("Plain");
        var slot = derived.TypeParametersList[1];

        var carried = Assert.IsType<ConstructedType>(BaseMembers.Carried(derived, id, [throughMiddle, throughRoot]));
        Assert.Same(root, carried.Definition);
        Assert.Same(slot, Assert.Single(carried.TypeArguments));
        Assert.Same(slot, BaseMembers.Inner(derived, [throughMiddle, throughRoot]).Apply(root.TypeParametersList[0], interner: null));

        var own = Assert.IsType<ConstructedType>(BaseMembers.Carried(root, id, null));
        Assert.Same(root, own.Definition);
        Assert.Same(root.TypeParametersList[0], Assert.Single(own.TypeArguments));
        Assert.Same(plain, BaseMembers.Carried(derived, Field("Count", plain), []));
    }

    private ClassType Class(string name, string slot)
    {
        return (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class(name), slot, slots.Int);
    }

    private AbstractType Abstract(string name)
    {
        return (AbstractType)HandBuiltSlots.Generic(new AbstractType(name, "Probe", new Scope(null), null, null), "N", slots.Int);
    }

    private Field Field(string name, MemberType declaring)
    {
        return new Field(name, slots.Int, OwnershipKind.Unrestricted, default) { DeclaringType = declaring };
    }

    private PropertySubpattern Read(LookupResult member)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), "Read", new CatchAllPattern(HandBuiltModel.Node(), slots.Int, null), slots.Int, member);
    }
}