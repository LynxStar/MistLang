using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The class that holds the statics of a closing over a type that holds <c>unknown</c>, each closing having its own
/// (generics-type-arguments Requirement 10). No object is created of such a closing, so it is a derived class's nominal
/// base, and a name spelled through <c>dynamic</c> is another closing's class. The nominal class refuses a view of its
/// argument, so it is named only where no static member mentions a type parameter; otherwise the class is copied.
/// </summary>
internal static class ClosingStatics
{
    public static string? Named(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type)) is ConstructedType closing && IsRespelled(closing)
            && Keepers(closing).ToList() is { Count: > 0 } keepers && !keepers.Exists(MentionParameters)
                ? TypeNameEmitter.EmitNominal(closing)
                : null;
    }

    public static IEnumerable<ConcreteType> Unnamed(ConstructedType closing)
    {
        return IsRespelled(closing) && Keepers(closing).ToList() is var keepers && keepers.Exists(MentionParameters) ? keepers : [];
    }

    private static bool IsRespelled(ConstructedType closing)
    {
        return TypeParameterOccurrences.BearsUnknown(closing)
            && (closing.TypeArguments.Any(DynamicOperands.Respells) || (closing.Enclosing is { } enclosing && IsRespelled(enclosing)));
    }

    private static IEnumerable<ConcreteType> Keepers(ConstructedType closing)
    {
        for(var type = closing.Definition as ClassType; type is { Assembly.Kind: not MistAssemblyKind.Ambient }; type = Definition(type.BaseType))
        {
            if(type.FieldsList.Exists(field => field.Modifiers.IsStatic) || type.PropertiesList.Exists(property => property is { Modifiers.IsStatic: true, HasBackingStorage: true }))
            {
                yield return type;
            }
        }
    }

    private static ClassType? Definition(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as ClassType;
    }

    private static bool MentionParameters(ConcreteType type)
    {
        return type.FieldsList.Where(field => field.Modifiers.IsStatic).Select(field => field.Type)
            .Concat(type.PropertiesList.Where(property => property.Modifiers.IsStatic).Select(property => property.Type))
            .Concat(type.MethodsList.Where(method => method.Modifiers.IsStatic).SelectMany(MethodEmitter.SignatureTypes))
            .Concat(SourceBodies.OfMembers(type).Where(root => IsStatic(root.Member)).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).SelectMany(Mentioned))
            .Any(mentioned => TypeParameterReach.Spelled(mentioned).Any(parameter => TypeParameterReach.Declared(parameter).DeclaringMethod is null));
    }

    private static IEnumerable<IMistType> Mentioned(object node)
    {
        return node is TypeReferenceExpression reference ? [reference.ReferencedType] : NestedUnionDependencies.NamedTypes(node);
    }

    private static bool IsStatic(object? member)
    {
        return member switch
        {
            Method method => method.Modifiers.IsStatic,
            Property property => property.Modifiers.IsStatic,
            Field field => field.Modifiers.IsStatic,
            _ => false,
        };
    }
}