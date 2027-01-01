using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal sealed class ClosingComparison : IEqualityComparer<IMistType>
{
    private ClosingComparison()
    {
    }

    public static ClosingComparison Exact { get; } = new();

    public static ClosingComparison Storage { get; } = new();

    public static ClosingComparison Copy { get; } = new();

    // A function signature keeps its refinements for wait analysis, but any generic copies inside it share storage.
    private ClosingComparison TypeArguments => this == Exact ? Exact : Copy;

    public static IMistType Underlying(IMistType type)
    {
        while(true)
        {
            switch(type)
            {
                case TypeAlias { AliasedType: { } target }:
                    type = target;
                    break;
                case ConstructedType { Definition: TypeAlias { AliasedType: not null } }:
                    type = AliasTransparency.Expand(type, null);
                    break;
                case RefinedType refined:
                    type = refined.BaseType;
                    break;
                default:
                    return type;
            }
        }
    }

    public bool Equals(IMistType? left, IMistType? right)
    {
        if(this == Copy)
        {
            left = left is null ? null : Underlying(left);
            right = right is null ? null : Underlying(right);
        }

        if(ReferenceEquals(left, right))
        {
            return true;
        }

        return (left, right) switch
        {
            (ConstructedType first, ConstructedType second) => ReferenceEquals(first.Definition, second.Definition)
                && first.ClrNonVectorArrayRank == second.ClrNonVectorArrayRank
                && Equals(first.Enclosing, second.Enclosing)
                && first.TypeArguments.SequenceEqual(second.TypeArguments, TypeArguments),
            (ITupleType first, ITupleType second) => first.ElementTypes.SequenceEqual(second.ElementTypes, this),
            (UnionType first, UnionType second) => first.Constituents.SequenceEqual(second.Constituents, this),
            (FunctionType first, FunctionType second) => first.IsPure == second.IsPure
                && Equals(first.ClrDelegateType, second.ClrDelegateType)
                && Equals(first.ReturnType, second.ReturnType)
                && first.ParameterTypes.SequenceEqual(second.ParameterTypes, this),
            (QualifiedType first, QualifiedType second) => first.Ownership == second.Ownership && Equals(first.ReferentType, second.ReferentType),
            (SpreadType first, SpreadType second) => Equals(first.Operand, second.Operand),
            (LiftedType { Value: TypePackValue a } first, LiftedType { Value: TypePackValue b } second)
                => ReferenceEquals(first.Type, second.Type) && a.Elements.SequenceEqual(b.Elements, this),
            _ => false,
        };
    }

    public int GetHashCode(IMistType? type)
    {
        if(this == Copy && type is not null)
        {
            type = Underlying(type);
        }

        return type switch
        {
            null => 0,
            ConstructedType constructed => HashCode.Combine(
                ReferenceEqualityComparer.Instance.GetHashCode(constructed.Definition), constructed.ClrNonVectorArrayRank,
                GetHashCode(constructed.Enclosing), TypeArguments.ArgumentsHash(constructed.TypeArguments)),
            ITupleType tuple => ArgumentsHash(tuple.ElementTypes),
            UnionType union => HashCode.Combine(typeof(UnionType), ArgumentsHash(union.Constituents)),
            FunctionType function => HashCode.Combine(function.IsPure, GetHashCode(function.ClrDelegateType),
                GetHashCode(function.ReturnType), ArgumentsHash(function.ParameterTypes)),
            QualifiedType qualified => HashCode.Combine(qualified.Ownership, GetHashCode(qualified.ReferentType)),
            SpreadType spread => HashCode.Combine(typeof(SpreadType), GetHashCode(spread.Operand)),
            LiftedType { Value: TypePackValue pack } lifted => HashCode.Combine(ReferenceEqualityComparer.Instance.GetHashCode(lifted.Type), ArgumentsHash(pack.Elements)),
            _ => ReferenceEqualityComparer.Instance.GetHashCode(type),
        };
    }

    private int ArgumentsHash(IReadOnlyList<IMistType> arguments)
    {
        var hash = new HashCode();
        for(var i = 0; i < arguments.Count; i++)
        {
            hash.Add(GetHashCode(arguments[i]));
        }

        return hash.ToHashCode();
    }
}