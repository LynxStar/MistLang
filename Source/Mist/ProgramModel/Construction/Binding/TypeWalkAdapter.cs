using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class TypeWalkAdapter(TypeInterner? interner = null) : ITypeWalkAdapter
{
    public static TypeWalkAdapter Search { get; } = new();

    public IEqualityComparer<IMistType> IdentityComparer => ReferenceEqualityComparer.Instance;

    public TypeWalkShape? Describe(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => new(TypeWalkRole.Arguments, constructed.TypeArguments, TypeWalkRole.Enclosing, constructed.Enclosing),
            UnionType union => new(TypeWalkRole.Constituent, union.Constituents),
            NamedTupleType or TupleType => new(TypeWalkRole.TupleElement, ((ITupleType)type).ElementTypes),
            FunctionType function => new(TypeWalkRole.FunctionInput, function.ParameterTypes, TypeWalkRole.Result, function.ReturnType),
            IQualifiedType qualified => new(0, [], TypeWalkRole.Qualification, qualified.ReferentType),
            RefinedType refined => new(0, [], TypeWalkRole.RefinedBase, refined.BaseType),
            SpreadType spread => new(0, [], TypeWalkRole.SpreadOperand, spread.Operand),
            LiftedType lifted => new(TypeWalkRole.PackElement, lifted.Value is TypePackValue pack ? pack.Elements : [], TypeWalkRole.LiftedDomain, lifted.Type, childFirst: true),
            TypeAlias { AliasedType: { } target } => new(0, [], TypeWalkRole.AliasTarget, target, isAlias: true),
            _ => null
        };
    }

    public bool IsDependentArgument(IMistType owner, int ordinal)
    {
        return owner is ConstructedType { Definition: IHasTypeParameters generic }
            && generic.TypeParametersList.Find(parameter => parameter.Ordinal == ordinal) is { IsDependent: true };
    }

    public IMistType Rebuild(IMistType original, TypeWalkShape shape, IReadOnlyList<IMistType> items, IMistType child)
    {
        return original switch
        {
            ConstructedType constructed => interner!.GetOrCreateConstructedType(constructed.Definition, items, shape.Child is null ? null : (ConstructedType)child, constructed.ClrNonVectorArrayRank),
            UnionType => interner!.GetOrCreateUnionType(items),
            NamedTupleType named => new NamedTupleType(interner!.GetOrCreateTupleType(items), named.ElementNames),
            TupleType => interner!.GetOrCreateTupleType(items),
            FunctionType function => interner!.GetOrCreateFunctionType(items, child, function.IsPure, function.ClrDelegateType),
            IQualifiedType qualified => interner!.GetOrCreateQualifiedType(child, qualified.Ownership),
            RefinedType refined => new RefinedType(refined, child),
            SpreadType => new SpreadType(child),
            LiftedType lifted when lifted.Value is TypePackValue && !ReferenceEquals(items, shape.Items) => interner!.LiftPack(child, new TypePackValue(items)),
            LiftedType lifted => interner!.Relift(lifted, child),
            _ => original
        };
    }

    public bool IsUnknown(IMistType type)
    {
        return type is UnknownType;
    }

    public IMistType? Parameter(IMistType type)
    {
        return type as TypeParameter;
    }

    public IMistType? PackRoot(IMistType type)
    {
        return (type as PackElementType)?.Pack;
    }

    public bool IsDeclaration(IMistType type)
    {
        return type is MemberType or EnumType;
    }

    public IReadOnlyList<IMistType> Parameters(IMistType declaration)
    {
        return declaration is IHasTypeParameters generic ? generic.TypeParametersList : [];
    }

    public object? Capture(IMistType type)
    {
        return (type as CapturedValue)?.Capture;
    }
}