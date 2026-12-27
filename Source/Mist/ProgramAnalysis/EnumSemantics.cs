using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class EnumSemantics
{
    public static EnumDefinition Definition(EnumType type, IMistType? owner = null)
    {
        var known = new Dictionary<EnumMember, object?>();
        var variants = type.MembersList.Select(member => new EnumVariant(member, DefaultConstant.Read(type, member, known) as Int128?));
        var flags = type.Packing is null ? null : new FlagValues(type.OwnedFlags, type.FlagWidth,
            type.MembersList.Find(FlagSet.HasNoFlag)?.Name ?? "0",
            [.. type.MembersList.Where(member => !FlagSet.HasNoFlag(member)).OrderByDescending(FlagSet.Bits)]);
        return new EnumDefinition(type.WhyNotAmbient?.Invoke() is null, Payload(owner ?? type)!, Default(type), [.. variants], Equality(type), flags);
    }

    public static IMistType? Payload(IMistType type)
    {
        return EnumClosings.Declared(type)?.UnderlyingType is { } payload
            ? TypeSubstitution.ForReceiver(type as ConstructedType).Apply(payload, interner: null) : null;
    }

    private static EnumComparison Equality(IMistType type)
    {
        return EnumClosings.Declared(type) is { IsFlags: false } ? EnumComparison.MemberOrPayload : EnumComparison.Values;
    }

    public static bool TestsBox(IMistType source, IMistType target)
    {
        return IsObject(Requirement.Unrefined(source)) && Requirement.Unrefined(target) is EnumType;
    }

    public static EnumComparison? Compare(IMistType left, IMistType right, BinaryOperatorKind kind, ComparisonPattern? pattern = null)
    {
        left = Requirement.Unrefined(left);
        right = Requirement.Unrefined(right);
        var equality = kind is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual;
        if(equality && IsObject(left) && IsObject(right))
        {
            return EnumComparison.Values;
        }

        if(EnumClosings.Declared(left) is null && EnumClosings.Declared(right) is null)
        {
            return null;
        }

        if(equality && TypeIdentity.Same(left, right))
        {
            return pattern is { Bound: MemberAccessExpression { Member: EnumMemberResult member } }
                && FlagPatterns.Contains(pattern) && !FlagSet.HasNoFlag(member.Member)
                ? EnumComparison.Contains : Equality(left);
        }

        if(equality && (IsObject(left) || IsObject(right) || left is UnionType || right is UnionType))
        {
            return EnumComparison.Values;
        }

        return OperatorAdmissibility.IsNumeric(EnumClosings.Underlying(left) ?? left)
            && OperatorAdmissibility.IsNumeric(EnumClosings.Underlying(right) ?? right)
            ? EnumComparison.Numbers : EnumComparison.Underlying;
    }

    public static bool IsObject(IMistType type)
    {
        return type is UnknownType or ClassType { FullyQualifiedName: "System.Object" };
    }

    public static EnumMember? Default(IMistType type)
    {
        return EnumClosings.Declared(Requirement.Unrefined(type))?.MembersList.Find(member => member.IsDefault);
    }

    public static IReadOnlyList<EnumMember>? Round(IMistType type)
    {
        return FlagPatterns.Type(type) is { } flags ? FlagSet.FlagMembers(flags) : null;
    }

    public static object? Mask(EnumType type, IMistType number)
    {
        return type.Packing is not null && type.FlagWidth <= 64
            ? IntegralConstant.Box(BitwiseOperators.Truncate(number, (Int128)type.OwnedFlags), number) : null;
    }

    public static EnumLookup Lookup(EnumType type, IMistType parameter)
    {
        if(!type.IsFlags)
        {
            return new EnumLookup(parameter, [.. type.MembersList], false, null, null);
        }

        var retained = Mask(type, parameter);
        var allowed = retained is null ? null
            : IntegralConstant.Box(BitwiseOperators.Truncate(parameter, (Int128)(type.OwnedFlags | type.SkippedFlags)), parameter);
        return new EnumLookup(parameter, [], true, allowed, retained);
    }
}