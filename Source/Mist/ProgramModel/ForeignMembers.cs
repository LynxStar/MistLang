using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// The members .NET declares, for the ownership-v3 boundary (Requirement 11): one projected from metadata, an
/// <c>intrinsic</c> one whose behaviour the target supplies, one of the ambient assembly, and an instance member of
/// Standard's universal <c>extension(unknown self)</c> block, whose body is a placeholder for the runtime's. An intrinsic
/// operator or conversion is the emitter's own arithmetic on the values it reads, so nothing reaches .NET there. Foreign is
/// read from the member and its declaring type, never from a parameter's missing declaration node: a specialized or
/// expanded Mist parameter has none either. An element indexer names a Storage_Location, not a call, so it is never
/// foreign. The binder, Stage 5 and the backend all ask here.
/// </summary>
internal static class ForeignMembers
{
    public static bool Is(object? member)
    {
        return member switch
        {
            Method method => IsMethod(method.SourceDeclaration ?? method),
            Property property => Declared(property.Modifiers, property.DeclaringType),
            Indexer indexer => !IsElement(indexer) && Declared(indexer.Modifiers, indexer.DeclaringType),
            Field field => DeclaresField(field),
            _ => false,
        };
    }

    public static bool DeclaresField(Field field)
    {
        return Declared(field.Modifiers, field.DeclaringType);
    }

    public static bool SuppliesContract(Method? method)
    {
        return method is not null && TaskResult.IsDrop(method)
            && string.Equals(method.DeclaringType?.FullyQualifiedName, WellKnownTypes.ValueTaskGeneric.FullyQualifiedName, StringComparison.Ordinal);
    }

    public static bool ReturnsFreshTask(object? member, IMistType result, CloneDerivation clones)
    {
        return member is Method or Property && Is(member) && Definition(result) is ConcreteType { FullyQualifiedName: var name }
            && string.Equals(name, WellKnownTypes.ValueTaskGeneric.FullyQualifiedName, StringComparison.Ordinal)
            && TaskResult.Of(OwnedTypes.Unwrapped(result)) is { } produced && !HoldsOwnedValue(produced, clones);
    }

    public static ParameterModifier Taken(Parameter declared, object? callee, Expression argument, CloneDerivation clones, bool writtenRef = false)
    {
        var modifier = declared.Modifier;

        if(!Is(callee) || modifier.Direction == ByRefDirection.Out || modifier is { IsRef: true, IsReadonly: false } || (writtenRef && modifier.IsRef)
            || !Moves(argument, clones))
        {
            return modifier;
        }

        return modifier with { Ownership = OwnershipKind.Owned, IsRef = false, IsReadonly = false };
    }

    public static bool Moves(Expression value, CloneDerivation clones)
    {
        return OwnershipAnalyzer.Selected(value).Prepend(value).Any(leaf => OwnedTypes.IsOwnedValue(Unwrapped(leaf).Type, clones));
    }

    public static Indexer? IndexerOf(IndexExpression index)
    {
        return index.Indexer ?? (index.Slice is null && index.FromEnd is null
            ? Indexability.Indexers(index.Receiver.Type).FirstOrDefault(indexer => indexer.Modifiers.IsIntrinsic && Is(indexer))
            : null);
    }

    public static object? Setter(Expression target)
    {
        var written = Written(target);
        return Is(written) ? written : null;
    }

    public static object? Written(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            PropertyReferenceExpression reference => reference.Property,
            ExtensionPropertyAccessExpression extension => extension.Property,
            IndexExpression index => IndexerOf(index),
            _ => null,
        };
    }

    private static bool IsMethod(Method method)
    {
        if(method is Operator or CastOperator)
        {
            return method.Modifiers.IsClrProjected || method.DeclaringType is { Modifiers.IsClrProjected: true } || Assembly(method.DeclaringType) == MistAssemblyKind.Ambient;
        }

        return Declared(method.Modifiers, method.DeclaringType)
            || (!method.Modifiers.IsStatic && method.DeclaringBlock is { ResolvedReceiverType: UnknownType } block && InStandard(block.Scope));
    }

    private static bool Declared(MemberModifiers modifiers, MemberType? declaring)
    {
        return modifiers.IsClrProjected || modifiers.IsIntrinsic || declaring is { Modifiers: { IsClrProjected: true } or { IsIntrinsic: true } }
            || Assembly(declaring) == MistAssemblyKind.Ambient;
    }

    private static bool IsElement(Indexer indexer)
    {
        var name = indexer.DeclaringType?.FullyQualifiedName;

        return string.Equals(name, WellKnownTypes.Array.FullyQualifiedName, StringComparison.Ordinal)
            || string.Equals(name, WellKnownTypes.Span.FullyQualifiedName, StringComparison.Ordinal)
            || string.Equals(name, WellKnownTypes.ReadOnlySpan.FullyQualifiedName, StringComparison.Ordinal);
    }

    private static MistAssemblyKind? Assembly(MemberType? declaring)
    {
        return (declaring as MistType)?.Assembly.Kind;
    }

    private static bool InStandard(Scope? scope)
    {
        for(; scope is not null; scope = scope.Parent)
        {
            if(scope is AssemblyScope assembly)
            {
                return assembly.Assembly.Kind == MistAssemblyKind.Standard;
            }
        }

        return false;
    }

    private static bool HoldsOwnedValue(IMistType type, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(type, clones)
            || (OwnedTypes.Unwrapped(type) is ConstructedType constructed && constructed.TypeArguments.Any(argument => HoldsOwnedValue(argument, clones)));
    }

    private static IMistType Definition(IMistType type)
    {
        return OwnedTypes.Unwrapped(type) is ConstructedType constructed ? constructed.Definition : OwnedTypes.Unwrapped(type);
    }

    private static Expression Unwrapped(Expression expression)
    {
        return expression is ImplicitConversionExpression { Operator: null } conversion ? Unwrapped(conversion.Operand) : expression;
    }
}