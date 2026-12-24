using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The classes whose statics a closing over a type that holds <c>unknown</c> would share with another closing, each
/// closing having its own (generics-type-arguments Requirement 10). C# reaches such a closing as the class over
/// <c>dynamic</c> from a name, a type argument or a creation, and as the nominal class from a derived class. Naming one of
/// these routes apart splits its storage from the others, so only a copy of the class, which every route names, separates them.
/// </summary>
internal static class ClosingStatics
{
    public static IEnumerable<ConcreteType> SharedBy(ConstructedType closing)
    {
        return IsRespelled(closing) ? Keepers(closing) : [];
    }

    private static bool IsRespelled(ConstructedType closing)
    {
        return TypeParameterOccurrences.BearsUnknown(closing)
            && (closing.TypeArguments.Any(DynamicOperands.Respells) || (closing.Enclosing is { } enclosing && IsRespelled(enclosing)));
    }

    private static IEnumerable<ConcreteType> Keepers(ConstructedType closing)
    {
        for(var type = closing.Definition as ConcreteType; type is { Assembly.Kind: not MistAssemblyKind.Ambient }; type = Definition(type.BaseType))
        {
            if(type.FieldsList.Exists(field => field.Modifiers.IsStatic) || type.PropertiesList.Exists(property => property is { Modifiers.IsStatic: true, HasBackingStorage: true }))
            {
                yield return type;
            }
        }
    }

    private static ConcreteType? Definition(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as ConcreteType;
    }
}