using System.Globalization;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// What a dependent parameter's domain admits, read through any refinement or alias to the type that
/// carries the value (runtime-dependent-values Requirement 6). Four kinds never mix -- integral, bool,
/// char, and a readonly stampable type, whose value is its identity -- so a value fills a slot only of
/// its own kind, and a parameter forwards only into a slot whose primitive its own widens to. A char's
/// numeric widening is left out: a char filling an integral slot would need <c>'A'</c> and <c>65</c> to
/// intern as one type argument, and they are two. The floating-point types are readonly and stampable
/// and stay out, at any depth of a struct's storage, because their equality is not identity, and so does
/// a newtype, whose clone of its source is readonly and stampable as the source is.
/// </summary>
internal static class DependentDomains
{
    public static IMistType? Primitive(IMistType domain)
    {
        var underlying = Unwrapped(domain);

        return KindOf(underlying) is not null ? underlying : null;
    }

    public static DependentKind? KindOf(IMistType primitive)
    {
        if(IntegralConstant.IsIntegral(primitive))
        {
            return DependentKind.Integral;
        }

        return primitive.FullyQualifiedName switch
        {
            var name when name == WellKnownTypes.Boolean.FullyQualifiedName => DependentKind.Bool,
            var name when name == WellKnownTypes.Char.FullyQualifiedName => DependentKind.Char,
            _ when primitive is MemberType { IsReadonly: true } and not ConcreteType { CloneSource: not null }
                && Stampability.IsStampable(primitive) && !HoldsInexact(primitive)
                => DependentKind.ReadonlyStampable,
            _ => null,
        };
    }

    private static bool HoldsInexact(IMistType type)
    {
        var plain = Unwrapped(type);

        if(plain.FullyQualifiedName == WellKnownTypes.Single.FullyQualifiedName
            || plain.FullyQualifiedName == WellKnownTypes.Double.FullyQualifiedName
            || plain.FullyQualifiedName == WellKnownTypes.Decimal.FullyQualifiedName)
        {
            return true;
        }

        if(plain is not (StructType or ConstructedType { Definition: StructType } or ITupleType))
        {
            return false;
        }

        var layout = ValueStorage.Describe(plain);

        return (layout.BaseType is { } inherited && HoldsInexact(inherited)) || layout.Fields.Any(field => HoldsInexact(field.Type));
    }

    private static IMistType Unwrapped(IMistType type)
    {
        return type switch
        {
            RefinedType refined => Unwrapped(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            _ => type,
        };
    }

    public static DependentKind? KindOfValue(object value)
    {
        return value switch
        {
            bool => DependentKind.Bool,
            char => DependentKind.Char,
            _ when IntegralConstant.Of(value) is not null => DependentKind.Integral,
            _ => null,
        };
    }

    public static bool Holds(IMistType domain, object value)
    {
        if(Primitive(domain) is not { } primitive || KindOf(primitive) != KindOfValue(value))
        {
            return false;
        }

        return IntegralConstant.Of(value) is not { } number || IntegralConstant.Fits(number, primitive);
    }

    public static bool Forwards(IMistType from, IMistType to)
    {
        if(Primitive(from) is not { } source || Primitive(to) is not { } target)
        {
            return false;
        }

        return source.FullyQualifiedName == target.FullyQualifiedName
            || (KindOf(source) == DependentKind.Integral
                && KindOf(target) == DependentKind.Integral
                && ConversionRelation.WidensNumerically(source.FullyQualifiedName, target.FullyQualifiedName));
    }

    public static string Spell(object value)
    {
        return value switch
        {
            bool flag => flag ? "true" : "false",
            char character => character is >= ' ' and <= '~' ? character.ToString(CultureInfo.InvariantCulture) : $"\\u{(int)character:x4}",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }

    public static string TypeOfValue(object value)
    {
        var keyword = value switch
        {
            bool => WellKnownTypes.Boolean.Keyword,
            char => WellKnownTypes.Char.Keyword,
            _ => IntegralConstant.Of(value) switch
            {
                { } number when number >= int.MinValue && number <= int.MaxValue => WellKnownTypes.Int32.Keyword,
                { } number when number >= uint.MinValue && number <= uint.MaxValue => WellKnownTypes.UInt32.Keyword,
                { } number when number >= long.MinValue && number <= long.MaxValue => WellKnownTypes.Int64.Keyword,
                { } => WellKnownTypes.UInt64.Keyword,
                null => null,
            },
        };

        return keyword ?? string.Empty;
    }
}

internal enum DependentKind
{
    Integral,
    Bool,
    Char,
    ReadonlyStampable,
}