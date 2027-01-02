using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Model.Types;

internal sealed class TypeReading : ITypeReading
{
    public static readonly TypeReading Instance = new();

    private TypeReading()
    {
    }

    public TypeForm FormOf(IMistType type)
    {
        return type switch
        {
            LiftedType { Value: TypePackValue } => TypeForm.Pack,
            LiftedType => TypeForm.Value,
            CapturedValue => TypeForm.Captured,
            ParameterValue => TypeForm.Held,
            RefinementArgument => TypeForm.Refinement,
            UnknownValueType => TypeForm.UnknownValue,
            UnknownType => TypeForm.Unknown,
            AnonymousType => TypeForm.Anonymous,
            MethodGroupType => TypeForm.MethodGroup,
            DeclaredType => TypeForm.Declared,
            _ => TypeForm.Other,
        };
    }

    public IMistType DomainOf(IMistType value)
    {
        return value switch
        {
            LiftedType lifted => lifted.Type,
            CapturedValue captured => captured.Domain,
            ParameterValue held => held.Domain,
            UnknownValueType unknown => unknown.Domain,
            _ => throw NotRead(value),
        };
    }

    public string WrittenNameOf(IMistType value)
    {
        return value switch
        {
            CapturedValue captured => captured.WrittenName,
            ParameterValue held => held.Parameter.Name,
            _ => throw NotRead(value),
        };
    }

    public IReadOnlyList<IMistType> ElementsOf(IMistType pack)
    {
        return pack is LiftedType { Value: TypePackValue value } ? value.Elements : throw NotRead(pack);
    }

    public string NamespaceOf(IMistType declared)
    {
        return ((DeclaredType)declared).NamespaceName;
    }

    public IMistType? ProjectionSourceOf(IMistType definition)
    {
        return (definition as ClassType)?.ProjectionSource;
    }

    public OwnershipKind ProjectionModeOf(IMistType definition)
    {
        return ((ClassType)definition).ProjectionMode;
    }

    public string QualifierOf(OwnershipKind ownership)
    {
        return QualifiedType.Spelling(ownership);
    }

    public IReadOnlyList<ITypeParameter> TypeParametersOf(IMistType definition)
    {
        return definition is IHasTypeParameters generic ? generic.TypeParametersList : [];
    }

    public bool IsDependent(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).IsDependent;
    }

    public TypePackKind PackKindOf(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).PackKind;
    }

    public OwnershipKind? ProjectedOwnershipOf(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).ProjectedOwnership;
    }

    public IMethod? DeclaringMethodOf(ITypeParameter parameter)
    {
        return ((TypeParameter)parameter).DeclaringMethod;
    }

    public IExtensionBlock? ExtensionBlockOf(ITypeParameter parameter)
    {
        return (((TypeParameter)parameter).Scope as ExtensionScope)?.Block;
    }

    public bool SpellsAsBase(IRefinedType refined)
    {
        return refined is RefinedType { IsAnonymous: true } or RefinedType { IsSubstituted: true };
    }

    public IReadOnlyList<ITypeParameter> ClosedParametersOf(IRefinedType refined)
    {
        return [.. ((RefinedType)refined).Closing.Keys];
    }

    public IMistType? ClosingOf(IRefinedType refined, ITypeParameter parameter)
    {
        return ((RefinedType)refined).Closing.GetValueOrDefault((TypeParameter)parameter);
    }

    public IMistType? DeclaringTypeOf(IMethod method)
    {
        return ((Method)method).DeclaringType;
    }

    public bool IsExtensionMethod(IMethod method)
    {
        var declared = (Method)method;
        return declared.DeclaringBlock is not null || declared.Scope?.Parent is ExtensionScope { Block: not null };
    }

    public IMistType? ReceiverTypeOf(IExtensionBlock block)
    {
        return ((ExtensionBlock)block).ResolvedReceiverType;
    }

    private static ArgumentException NotRead(IMistType type)
    {
        return new ArgumentException($"'{type.Name}' has no such reading.", nameof(type));
    }
}