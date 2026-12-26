using System.Text;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The fewest and the most UTF-8 bytes the name of a copy can have, read off its arguments as written and what closes them.
/// A step can repeat an argument many times, so the closed type and its text are only made where the two bounds do not decide.
/// Closing a union can merge its constituents and closing a qualified type can drop a qualifier, so the least counts the
/// longest constituent alone and no qualifier. Tuple element names are left out of the least too, since closings that differ
/// only in them share a copy.
/// </summary>
internal readonly record struct CopyNameLength(long Least, long Most)
{
    public const int Limit = 1023;

    public static bool Fits(string name)
    {
        return Encoding.UTF8.GetByteCount(name) <= Limit;
    }

    public static CopyNameLength Of(
        string declaredName, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, TypeSubstitution closing)
    {
        var length = Exactly(declaredName);
        for(var ordinal = 0; ordinal < arguments.Count; ordinal++)
        {
            var part = ordinal < parameters.Count && SlotRoutes.IsValueRouted(parameters[ordinal])
                ? Exactly(parameters[ordinal].FullyQualifiedName)
                : OfArgument(arguments[ordinal], closing);
            length += part + 2;
        }

        return length;
    }

    public static CopyNameLength operator +(CopyNameLength left, CopyNameLength right)
    {
        return new(left.Least + right.Least, left.Most + right.Most);
    }

    public static CopyNameLength operator +(CopyNameLength left, int size)
    {
        return new(left.Least + size, left.Most + size);
    }

    private CopyNameLength OrLonger(long size)
    {
        return this with { Most = Most + size };
    }

    private static CopyNameLength OfArgument(IMistType argument, TypeSubstitution closing)
    {
        var bound = argument is TypeParameter ? closing.Apply(argument, interner: null) : argument;
        if(bound is not LiftedType { Value: TypePackValue pack })
        {
            return Of(argument, closing, qualified: true);
        }

        var elements = Spliced(pack.Elements, ReferenceEquals(bound, argument) ? closing : null).ToList();
        return elements.Aggregate(Exactly($"P{elements.Count}"), (length, element) => length + Of(element.Type, element.Closing, qualified: true) + 2);
    }

    private static CopyNameLength Of(IMistType type, TypeSubstitution? closing, bool qualified)
    {
        return type switch
        {
            TypeParameter when closing?.Apply(type, interner: null) is { } bound => Of(bound, closing: null, qualified),
            ConstructedType constructed => OfConstruction(constructed.Definition, constructed.TypeArguments, constructed.Enclosing, closing, qualified),
            MemberType or EnumType => OfConstruction(type, [], enclosing: null, closing, qualified),
            UnionType union => OfUnion(union.Constituents.Select(constituent => Of(constituent, closing, qualified)).ToList()),
            QualifiedType written => Of(written.ReferentType, closing, qualified).OrLonger(QualifiedType.Spelling(written.Ownership).Length + 3),
            NamedTupleType tuple => (OfList(tuple.ElementTypes, closing) + 2).OrLonger(tuple.ElementNames.Sum(name => name is null ? 0 : Size(name) + 1)),
            TupleType tuple => OfList(tuple.ElementTypes, closing) + 2,
            FunctionType function => OfList([.. function.ParameterTypes, function.ReturnType], closing) + (function.IsPure ? "pure func<>" : "func<>").Length,
            LiftedType { Value: TypePackValue pack } => OfList(pack.Elements, closing) + 2,
            RefinedType { IsAnonymous: true } refined => Of(refined.BaseType, closing, qualified: false).OrLonger(Size(refined.Name)),
            AnonymousType anonymous => OfList(anonymous.Fields.Select(field => field.Type).ToList(), closing, qualified)
                .OrLonger(anonymous.MemberNames.Sum(name => Size(name) + 2) + 4),
            _ => Exactly(qualified ? type.FullyQualifiedName : type.Name),
        };
    }

    private static CopyNameLength OfConstruction(
        IMistType definition, IReadOnlyList<IMistType> arguments, ConstructedType? enclosing, TypeSubstitution? closing, bool qualified)
    {
        var segment = Exactly(MistType.StripArity(definition.Name));
        if(arguments.Count > 0)
        {
            segment = segment + OfList(arguments, closing) + 2;
        }

        if(enclosing is not null)
        {
            return segment + Of(enclosing, closing, qualified) + 1;
        }

        if(closing?.EnclosingInstantiation((definition as MistType)?.DeclaringType, interner: null) is { } reached)
        {
            return segment + Of(reached, closing: null, qualified) + 1;
        }

        var prefix = arguments.Count > 0 ? definition is DeclaredType { NamespaceName: { Length: > 0 } space } ? $"{space}." : ""
            : definition.FullyQualifiedName[..^definition.Name.Length];
        return qualified ? segment + Exactly(prefix) : segment;
    }

    private static CopyNameLength OfUnion(IReadOnlyList<CopyNameLength> constituents)
    {
        return new(constituents.Max(each => each.Least), constituents.Sum(each => each.Most) + 3 * (constituents.Count - 1));
    }

    private static CopyNameLength OfList(IReadOnlyList<IMistType> parts, TypeSubstitution? closing, bool qualified = false)
    {
        var lengths = Spliced(parts, closing).Select(part => Of(part.Type, part.Closing, qualified)).ToList();
        return lengths.Aggregate(new CopyNameLength(0, 0), (sum, each) => sum + each) + 2 * Math.Max(lengths.Count - 1, 0);
    }

    private static IEnumerable<(IMistType Type, TypeSubstitution? Closing)> Spliced(IReadOnlyList<IMistType> parts, TypeSubstitution? closing)
    {
        return parts.SelectMany(part => part is SpreadType { Operand: TypeParameter spread } && closing?.Apply(spread, interner: null) is LiftedType { Value: TypePackValue pack }
            ? pack.Elements.Select(element => (element, (TypeSubstitution?)null)) : [(part, closing)]);
    }

    private static CopyNameLength Exactly(string name)
    {
        var size = Size(name);
        return new(size, size);
    }

    private static long Size(string name)
    {
        return Encoding.UTF8.GetByteCount(UnionSpecialization.Identifier(name));
    }
}