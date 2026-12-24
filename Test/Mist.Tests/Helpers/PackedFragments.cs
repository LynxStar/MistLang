using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class PackedFragments
{
    public HandBuiltRefinements H { get; } = new();

    public IMistType Bool => H.Bool;

    public IMistType Int => H.Int;

    public IMistType Of(string name)
    {
        return H.Built.Type(name);
    }

    public RefinedType Range(long low, long high, string name = "Ranged", IMistType? over = null)
    {
        return H.Between(over ?? Int, low, high, name);
    }

    public EnumType Enum(string name, params (string Name, long Value, bool IsDefault)[] members)
    {
        var declared = new EnumType(name, "Probe", new Scope(null), null, new EnumDeclarationNode()) { UnderlyingType = Int };
        declared.MembersList.AddRange(members.Select(member => new EnumMember(member.Name, member.IsDefault, HandBuiltModel.Literal(Int, member.Value))));
        return declared;
    }

    public EnumType Mode => Enum("Mode", ("Idle", 0, true), ("Active", 1, false), ("Paused", 2, false));

    public static Expression Member(EnumType declared, string name)
    {
        var member = declared.MembersList.Find(candidate => candidate.Name == name)!;
        return new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), declared), name, declared, member: new EnumMemberResult(member, declared));
    }

    public Expression Number(long value)
    {
        return value < 0 ? new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, H.Literal(-value), Int) : H.Literal(value);
    }

    public static StructType Holder(string name = "Holder")
    {
        return new StructType(name, "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
    }

    public PackedGroup Group(StructType owner, string storage, int offset = 10)
    {
        return Group(owner, Of(storage), offset);
    }

    public static PackedGroup Group(ConcreteType owner, IMistType storage, int offset = 10)
    {
        var field = new Field(PackedGroupBuilder.StorageName(owner, owner.PackedGroups.Count), storage, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = owner };
        var group = new PackedGroup(field, HandBuiltModel.Node(offset), HandBuiltModel.Node(offset + 7));
        owner.FieldsList.Add(field);
        owner.PackedGroups.Add(group);
        return group;
    }

    public static Property Add(PackedGroup group, string name, IMistType type, int? width = null, Expression? initializer = null, int offset = 30)
    {
        var owner = (ConcreteType)group.Storage.DeclaringType!;
        var property = new Property(name, type, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            Initializer = initializer,
        };
        _ = group.Add(property, width, HandBuiltModel.Node(offset));
        owner.PropertiesList.Add(property);
        return property;
    }
}