using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class SlotRoutes
{
    public static IEnumerable<TypeParameter> ReadThroughUnknown(object node)
    {
        return InstanceSlotReads.Of(node)
            .Where(read => read.Slot.Ordinal < read.Closing.TypeArguments.Count
                && read.Closing.TypeArguments.Any(HoldsUnknown)
                && SlotBases.Asked(read.Closing) is null)
            .Select(read => read.Slot);
    }

    // A closing that holds `unknown` is `dynamic` on the carrier route, which a creation and a type value cannot spell, nor a test SlotBases cannot answer.
    public static IEnumerable<TypeParameter> Unspelled(object node)
    {
        var named = node switch
        {
            TypeTestPattern test when SlotBases.Asked(test.NarrowedType) is null => test.NarrowedType,
            AsExpression cast when SlotBases.Asked(cast.TargetType) is null => cast.TargetType,
            NewExpression creation => creation.Type,
            ArrayCreationExpression creation => creation.ElementType,
            StackallocExpression allocation => allocation.ElementType,
            TypeLiteralExpression literal => literal.ReferencedType,
            TypeReferenceExpression reference => reference.ReferencedType,
            _ => null,
        };

        return named is null ? [] : Holding(named);
    }

    public static IEnumerable<TypeParameter> InheritedUnknown(AbstractType type)
    {
        return type.BaseAbstractTypes.SelectMany(WrittenUnknown);
    }

    private static IEnumerable<TypeParameter> WrittenUnknown(IMistType type)
    {
        return type is ConstructedType { Definition: IHasTypeParameters declared } closing
            ? declared.TypeParametersList.Where(slot => slot is { IsDependent: true, IsPack: false } && slot.Ordinal < closing.TypeArguments.Count
                && closing.TypeArguments[slot.Ordinal] is UnknownType).Concat(closing.TypeArguments.SelectMany(WrittenUnknown))
            : [];
    }

    /// <summary>
    /// A closing holding an unknown value stands as its <see cref="SlotBases"/> base only where it stands alone. Nested in
    /// an expression's type, as an array's element, a type argument, a tuple's element or a function's parameter or
    /// result, the CLR holds its carrier type, which no static C# type converts to one naming the base. Such a closing
    /// value-routes its declaration, so it has one C# type.
    /// </summary>
    public static IEnumerable<TypeParameter> Nested(object node)
    {
        return node is Expression { Type: { } type }
            ? Nested(type, nested: false, static argument => argument is UnknownValueType).Concat(ForwardedNested(node, type))
            : [];
    }

    private static IEnumerable<TypeParameter> ForwardedNested(object node, IMistType result)
    {
        if(BaseMembers.Of(node) is not { Closing.Definition: MemberType owner } reach)
        {
            return [];
        }

        var declaration = reach.Member switch
        {
            Field field => field.Type,
            Property property => property.Type,
            Indexer indexer => indexer.Type,
            Method method when node is InvocationExpression => method.ReturnType,
            _ => null,
        };

        if(declaration is null)
        {
            return [];
        }

        // The bound type uses plain unknown for both written and forwarded slots. The declaration keeps their origin.
        var open = BaseMembers.Inner(owner, reach.Path).Apply(declaration, interner: null);
        return Nested(open, nested: OptionalUnion.InnerType(result) is not null,
            argument => argument is TypeParameter { IsDependent: true } slot && Argument(reach.Closing, slot) is UnknownType);
    }

    private static IEnumerable<TypeParameter> Nested(IMistType type, bool nested, Func<IMistType, bool> unknownSlot)
    {
        switch(TypeNameEmitter.Closed(type))
        {
            case RefinedType refined:
                return Nested(refined.BaseType, nested, unknownSlot);

            case TypeAlias { AliasedType: { } aliased }:
                return Nested(aliased, nested, unknownSlot);

            case UnionType union:
                return union.Constituents.SelectMany(constituent => Nested(constituent, nested: true, unknownSlot));

            case ITupleType tuple:
                return tuple.ElementTypes.SelectMany(element => Nested(element, nested: true, unknownSlot));

            case FunctionType function:
                return function.ParameterTypes.Append(function.ReturnType).SelectMany(each => Nested(each, nested: true, unknownSlot));

            case ConstructedType constructed:
                var inner = constructed.TypeArguments.SelectMany(argument => Nested(argument, nested: true, unknownSlot));

                return nested && constructed.Definition is ClassType or AbstractType or StructType && constructed.Definition is IHasTypeParameters declared
                    && constructed.TypeArguments.Where((_, ordinal) => ordinal < declared.TypeParametersList.Count && declared.TypeParametersList[ordinal].IsDependent).Any(unknownSlot)
                        ? inner.Concat(declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
                        : inner;

            default:
                return [];
        }
    }

    internal static IEnumerable<TypeParameter> Holding(IMistType type)
    {
        switch(BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)))
        {
            case UnionType union:
                return union.Constituents.SelectMany(Holding);

            case ITupleType tuple:
                return tuple.ElementTypes.SelectMany(Holding);

            case FunctionType function:
                return function.ParameterTypes.Append(function.ReturnType).SelectMany(Holding);

            case ConstructedType constructed:
                var nested = constructed.TypeArguments.SelectMany(Holding);

                if(constructed.Enclosing is { } enclosing)
                {
                    nested = nested.Concat(Holding(enclosing));
                }

                return constructed is { Definition: ClassType or StructType or AbstractType, Definition: IHasTypeParameters declared } && constructed.TypeArguments.Any(HoldsUnknown)
                    ? nested.Concat(declared.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }))
                    : nested;

            default:
                return [];
        }
    }

    private static bool HoldsUnknown(IMistType argument)
    {
        return argument is UnknownType or UnknownValueType
            || (TypeNameEmitter.Closed(argument) is ConstructedType constructed && constructed.TypeArguments.Any(HoldsUnknown));
    }
}