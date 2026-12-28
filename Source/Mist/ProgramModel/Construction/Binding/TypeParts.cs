using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

[Flags]
internal enum TypePart
{
    TypeArgument = 1,
    DependentArgument = 1 << 1,
    Enclosing = 1 << 2,
    Constituent = 1 << 3,
    TupleElement = 1 << 4,
    FunctionInput = 1 << 5,
    Result = 1 << 6,
    Qualification = 1 << 7,
    RefinedBase = 1 << 8,
    AliasTarget = 1 << 9,
    SpreadOperand = 1 << 10,
    LiftedDomain = 1 << 11,
    PackElement = 1 << 12,

    Arguments = TypeArgument | DependentArgument,
    Structure = Arguments | Enclosing | Constituent | TupleElement | FunctionInput | Result
}

internal static class TypeParts
{
    internal readonly record struct Sequence(TypePart Role, IReadOnlyList<IMistType> Items);
    internal readonly record struct Child(TypePart Role, IMistType Type);

    public static (Sequence Arguments, ConstructedType? Enclosing) Construction(ConstructedType type)
    {
        return (new(TypePart.Arguments, type.TypeArguments), type.Enclosing);
    }

    public static (Sequence Inputs, Child Result) Signature(IFunctionType type)
    {
        return (new(TypePart.FunctionInput, type.ParameterTypes), new(TypePart.Result, type.ReturnType));
    }

    public static Sequence Elements(ITupleType tuple)
    {
        return new(TypePart.TupleElement, tuple.ElementTypes);
    }

    public static Sequence Constituents(IUnionType union)
    {
        return new(TypePart.Constituent, union.Constituents);
    }

    public static Sequence Elements(TypePackValue pack)
    {
        return new(TypePart.PackElement, pack.Elements);
    }

    public static bool Any(IMistType type, TypePart parts, Func<IMistType, bool> matches)
    {
        return Walk(type, parts, matches).Found;
    }

    public static void Visit(IMistType type, TypePart parts, Action<IMistType> visit)
    {
        _ = Walk(type, parts, part =>
        {
            visit(part);
            return false;
        });
    }

    public static IMistType Rewrite(IMistType type, TypePart parts, TypeInterner interner, Func<IMistType, IMistType> replace)
    {
        return Walk(type, parts, null, interner, replace).Type;
    }

    private static (IMistType Type, bool Found) Walk(
        IMistType root, TypePart parts, Func<IMistType, bool>? matches, TypeInterner? interner = null, Func<IMistType, IMistType>? replace = null)
    {
        var path = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var found = false;
        return (visit(root), found);

        IMistType visit(IMistType type)
        {
            if(found || !path.Add(type))
            {
                return type;
            }

            found = matches?.Invoke(type) == true;
            var replacement = replace?.Invoke(type) ?? type;
            var result = found || !ReferenceEquals(type, replacement) ? replacement : descend(type);
            _ = path.Remove(type);
            return result;
        }

        IMistType one(TypePart role, IMistType child)
        {
            return (parts & role) == 0 ? child : visit(child);
        }

        IReadOnlyList<IMistType> many(Sequence sequence, ConstructedType? owner = null)
        {
            var (role, children) = sequence;
            if((parts & role) == 0)
            {
                return children;
            }

            IMistType[]? changed = null;
            for(var i = 0; !found && i < children.Count; i++)
            {
                if(owner is not null && (parts & role) != role && (parts & ArgumentRole(owner, i)) == 0)
                {
                    continue;
                }

                var child = visit(children[i]);
                if(!ReferenceEquals(child, children[i]))
                {
                    changed ??= [.. children];
                    changed[i] = child;
                }
            }

            return changed ?? children;
        }

        IMistType descend(IMistType type)
        {
            switch(type)
            {
                case ConstructedType constructed:
                    var construction = Construction(constructed);
                    var arguments = many(construction.Arguments, constructed);
                    var enclosing = construction.Enclosing is { } owner ? (ConstructedType)one(TypePart.Enclosing, owner) : null;
                    return interner is null || (ReferenceEquals(arguments, constructed.TypeArguments) && ReferenceEquals(enclosing, constructed.Enclosing))
                        ? type
                        : interner.GetOrCreateConstructedType(constructed.Definition, arguments, enclosing, constructed.ClrNonVectorArrayRank);

                case UnionType union:
                    var constituents = many(Constituents(union));
                    return interner is null || ReferenceEquals(constituents, union.Constituents) ? type : interner.GetOrCreateUnionType(constituents);

                case NamedTupleType or TupleType:
                    var tuple = (ITupleType)type;
                    var elements = many(Elements(tuple));
                    if(interner is null || ReferenceEquals(elements, tuple.ElementTypes))
                    {
                        return type;
                    }

                    var rebuilt = interner.GetOrCreateTupleType(elements);
                    return type is NamedTupleType named ? new NamedTupleType(rebuilt, named.ElementNames) : rebuilt;

                case FunctionType function:
                    var signature = Signature(function);
                    var inputs = many(signature.Inputs);
                    var result = one(signature.Result.Role, signature.Result.Type);
                    return interner is null || (ReferenceEquals(inputs, function.ParameterTypes) && ReferenceEquals(result, function.ReturnType))
                        ? type
                        : interner.GetOrCreateFunctionType(inputs, result, function.IsPure, function.ClrDelegateType);

                case IQualifiedType qualified:
                    var referent = one(TypePart.Qualification, qualified.ReferentType);
                    return interner is null || ReferenceEquals(referent, qualified.ReferentType)
                        ? type
                        : interner.GetOrCreateQualifiedType(referent, qualified.Ownership);

                case RefinedType refined:
                    var basis = one(TypePart.RefinedBase, refined.BaseType);
                    return ReferenceEquals(basis, refined.BaseType) ? type : new RefinedType(refined, basis);

                case SpreadType spread:
                    var operand = one(TypePart.SpreadOperand, spread.Operand);
                    return ReferenceEquals(operand, spread.Operand) ? type : new SpreadType(operand);

                case LiftedType lifted:
                    var domain = one(TypePart.LiftedDomain, lifted.Type);
                    if(lifted.Value is TypePackValue pack && parts.HasFlag(TypePart.PackElement))
                    {
                        var original = Elements(pack);
                        var items = many(original);
                        if(interner is not null && !ReferenceEquals(items, original.Items))
                        {
                            return interner.LiftPack(domain, new TypePackValue(items));
                        }
                    }

                    return interner is null || ReferenceEquals(domain, lifted.Type) ? type : interner.Relift(lifted, domain);

                // An alias owns its declaration identity. Searches may follow its target, but a use cannot rewrite it.
                case TypeAlias { AliasedType: { } target } when replace is null:
                    _ = one(TypePart.AliasTarget, target);
                    return type;

                default:
                    return type;
            }
        }
    }

    private static TypePart ArgumentRole(ConstructedType owner, int ordinal)
    {
        var parameters = (owner.Definition as IHasTypeParameters)?.TypeParametersList;
        return parameters?.Find(parameter => parameter.Ordinal == ordinal) is { IsDependent: true }
            ? TypePart.DependentArgument
            : TypePart.TypeArgument;
    }
}