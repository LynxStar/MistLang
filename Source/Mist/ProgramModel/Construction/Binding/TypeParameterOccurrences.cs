using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A bare member type is its own instantiation -- <c>this</c> inside <c>Box</c> is a <c>Box</c> of its own
/// parameter -- so it mentions the parameters of its declaration and of every type enclosing it. An
/// array's unknown LENGTH is a value of known domain, never the top type, so a dependent position bound
/// to <c>unknown</c> does not close a type with it; the same distinction keeps every array field out of
/// the storage ban.
/// </summary>
internal static class TypeParameterOccurrences
{
    public static HashSet<TypeParameter> In(IMistType type)
    {
        var found = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        Collect(type, found);
        return found;
    }

    public static bool Mentions(IMistType type, TypeParameter parameter)
    {
        return In(type).Contains(parameter);
    }

    public static void Collect(IMistType type, ISet<TypeParameter> into)
    {
        const TypePart parts = TypePart.Structure | TypePart.RefinedBase | TypePart.AliasTarget
            | TypePart.LiftedDomain | TypePart.PackElement | TypePart.SpreadOperand;
        TypeParts.Visit(type, parts, part =>
        {
            if(part is TypeParameter parameter)
            {
                _ = into.Add(parameter is PackElementType element ? element.Pack : parameter);
            }
            else if(part is MemberType or EnumType)
            {
                for(var declaration = (MistType)part; declaration is not null; declaration = declaration.DeclaringType)
                {
                    if(declaration is IHasTypeParameters generic)
                    {
                        into.UnionWith(generic.TypeParametersList);
                    }
                }
            }
        });
    }

    public static bool BearsUnknown(IMistType type)
    {
        const TypePart parts = (TypePart.Structure & ~TypePart.DependentArgument) | TypePart.RefinedBase | TypePart.AliasTarget;
        return TypeParts.Any(type, parts, static part => part is UnknownType);
    }

    public static bool BearsCapture(IMistType type)
    {
        return BearsCapture(type, static _ => true);
    }

    public static bool BearsCapture(IMistType type, Func<SlotCapture, bool> sought)
    {
        const TypePart parts = TypePart.Structure | TypePart.RefinedBase | TypePart.AliasTarget | TypePart.PackElement;
        return TypeParts.Any(type, parts, part => part is CapturedValue captured && sought(captured.Capture));
    }
}