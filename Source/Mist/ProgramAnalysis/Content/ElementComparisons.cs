using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

/// <summary>
/// CLR default comparers can call Mist IEquatable/IComparable members on behalf of List
/// operations and anonymous equality, regardless of the container's promise. Null means the
/// comparison reaches code outside the model; an empty result means no Mist callback.
/// </summary>
internal static class ElementComparisons
{
    public static IReadOnlyList<Method>? Of(InvocationExpression invocation, out IMistType? element)
    {
        element = null;

        if(invocation.Method is not { DeclaringType: ConcreteType { IsIntrinsic: true } or ConcreteType { Assembly.Kind: MistAssemblyKind.Standard } } method
            || method.DeclaringType is not { } list
            || MistType.StripArity(ClassType.Unprojected(list)!.FullyQualifiedName) != "Standard.List"
            || Operands.ReceiverOf(invocation)?.Type is not ConstructedType { TypeArguments: [var held] })
        {
            return [];
        }

        element = held;

        return (method.Name, method.ParametersList.Count) switch
        {
            ("Contains" or "IndexOf" or "Remove", 1) => Equality(held, viaObject: false, []),
            ("Sort", 0) => Ordering(held, []),
            _ => [],
        };
    }

    public static bool IsAnonymous(BinaryExpression comparison)
    {
        return comparison is { Operator: null, OperatorKind: BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual }
            && (comparison.Left.Type is AnonymousType || comparison.Right.Type is AnonymousType);
    }

    public static IReadOnlyList<Method>? OfAnonymous(BinaryExpression comparison)
    {
        if(!IsAnonymous(comparison))
        {
            return [];
        }

        return comparison.Left.Type is AnonymousType anonymous ? Members(anonymous, []) : null;
    }

    private static List<Method>? Members(AnonymousType anonymous, HashSet<(IMistType Type, bool ViaObject)> visited)
    {
        return Combined(anonymous.Fields.Select(field => Equality(field.Type, viaObject: false, visited)));
    }

    private static List<Method>? Equality(IMistType type, bool viaObject, HashSet<(IMistType Type, bool ViaObject)> visited)
    {
        switch(type)
        {
            case LiftedType lifted:
                return Equality(lifted.Type, viaObject, visited);
            case UnionType union when OptionalUnion.InnerType(union) is { } present:
                return Equality(present, viaObject, visited);
            case UnionType union:
                return Combined(union.Constituents.Select(constituent => Equality(constituent, viaObject: true, visited)));
            case INamedTupleType named:
                return Equality(named.Underlying, viaObject, visited);
            case ITupleType tuple:
                return Combined(tuple.ElementTypes.Select(held => Equality(held, viaObject: false, visited)));
            case AnonymousType anonymous:
                return visited.Add((anonymous, ViaObject: false)) ? Members(anonymous, visited) : [];
            case TypeAlias { AliasedType: { } aliased }:
                return Equality(aliased, viaObject, visited);
            case RefinedType refined:
                return Equality(refined.BaseType, viaObject, visited);
            case Newtype { SourceType: { } source }:
                return Equality(source, viaObject, visited);
            case IFunctionType:
            case var _ when EnumClosings.Declared(type) is not null:
                return [];
        }

        if(OptionalUnion.IsVoid(type))
        {
            return [];
        }

        if(PurityJudge.DefinitionOf(type) is not ConcreteType concrete)
        {
            return null;
        }

        if(concrete.IsIntrinsic)
        {
            return [];
        }

        if(concrete.DeclarationNode is null || !visited.Add((concrete, viaObject)))
        {
            return concrete.DeclarationNode is null ? null : [];
        }

        if(!viaObject && ClrCallbacks.Implements(concrete, "System.IEquatable"))
        {
            return ClrCallbacks.Answering(concrete, "Equals", 1) is { } equals ? [equals] : null;
        }

        return concrete is ClassType
            ? []
            : Combined(concrete.FieldsList.Where(field => !field.Modifiers.IsStatic).Select(field => Equality(field.Type, viaObject: true, visited)));
    }

    private static List<Method>? Ordering(IMistType type, HashSet<IMistType> visiting)
    {
        switch(type)
        {
            case LiftedType lifted:
                return Ordering(lifted.Type, visiting);
            case INamedTupleType named:
                return Ordering(named.Underlying, visiting);
            case ITupleType tuple:
                return Combined(tuple.ElementTypes.Select(held => Ordering(held, visiting)));
            case TypeAlias { AliasedType: { } aliased }:
                return Ordering(aliased, visiting);
            case RefinedType refined:
                return Ordering(refined.BaseType, visiting);
            case var _ when EnumClosings.Declared(type) is not null:
                return [];
        }

        if(PurityJudge.DefinitionOf(type) is not ConcreteType concrete || (!concrete.IsIntrinsic && concrete.DeclarationNode is null))
        {
            return null;
        }

        if(concrete.IsIntrinsic || !visiting.Add(concrete) || !ClrCallbacks.Implements(concrete, "System.IComparable"))
        {
            return [];
        }

        return ClrCallbacks.Answering(concrete, "CompareTo", 1) is { } compare ? [compare] : null;
    }

    private static List<Method>? Combined(IEnumerable<List<Method>?> parts)
    {
        var all = new List<Method>();

        foreach(var part in parts)
        {
            if(part is null)
            {
                return null;
            }

            all.AddRange(part);
        }

        return all;
    }
}