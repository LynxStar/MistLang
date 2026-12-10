using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A closing whose value CLR code may hand back from another closing of the same C# type, so that it comes back as
/// <c>T | void</c> and narrowing it checks the value it carries (runtime-dependent-values design, <em>A run-time
/// closing at the .NET boundary</em>). A class or abstract closing qualifies when any of its dependent slots, or an
/// enclosing type's, holds anything but a literal, whatever the backend routes the declaration by, as the owner ruled
/// on 2026-12-08 ("Always"). A struct closing written with captures or refinements is its own C# type for each
/// refinement and comes back as itself; one written with a dependent parameter, which stands for one value no C# type
/// can name when the backend routes it by value, comes back as <c>T | void</c> whatever the routing, as the owner ruled
/// on 2026-12-10 ("Yes, always"), and so does one written with a refinement no member of which can be named, the
/// fallback <em>The refinement meaning</em> states.
/// </summary>
internal static class RunTimeClosings
{
    public static IMistType Lift(IMistType type, IMistType voidType, TypeInterner interner)
    {
        if(Qualifies(type))
        {
            return OptionalLifting.Lift(type, voidType, interner);
        }

        return type is ConstructedType { TypeArguments: [var element, var length] } array
            && Indexability.ArrayElement(array) is not null
            && !IsStructClosing(element)
            && Lift(element, voidType, interner) is var lifted
            && !ReferenceEquals(lifted, element)
                ? interner.GetOrCreateConstructedType(array.Definition, [lifted, length], array.Enclosing)
                : type;
    }

    public static bool Qualifies(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Qualifies(aliased),
            ConstructedType { Definition: ClassType or AbstractType } constructed => Indexability.ArrayElement(constructed) is null && HoldsRunTimeSlot(constructed),
            ConstructedType { Definition: StructType definition } constructed => !IsSpan(definition) && DependentArguments(constructed).Any(Unanchored),
            _ => false,
        };
    }

    private static bool HoldsRunTimeSlot(ConstructedType constructed)
    {
        if(constructed.Definition is IHasTypeParameters generic)
        {
            for(var i = 0; i < constructed.TypeArguments.Count && i < generic.TypeParametersList.Count; i++)
            {
                if(generic.TypeParametersList[i].IsDependent && constructed.TypeArguments[i] is not LiftedType)
                {
                    return true;
                }
            }
        }

        return constructed.Enclosing is { } enclosing && HoldsRunTimeSlot(enclosing);
    }

    private static IEnumerable<IMistType> DependentArguments(ConstructedType constructed)
    {
        return constructed.Definition is IHasTypeParameters generic
            ? constructed.TypeArguments.Where((argument, i) => i < generic.TypeParametersList.Count && generic.TypeParametersList[i].IsDependent)
            : [];
    }

    private static bool Unanchored(IMistType argument)
    {
        return argument is TypeParameter { IsDependent: true } || IsUnnamedRefinement(argument);
    }

    public static bool IsUnnamedRefinement(IMistType argument)
    {
        return argument switch
        {
            RefinementArgument refinement => IntegralTypes.Range(refinement.Domain) is null
                || Unnamed(refinement.Refinement)
                || (refinement.Contract is { } contract && Unnamed(contract)),
            CapturedValue captured => Unnamed(captured.Capture.Type),
            _ => false,
        };
    }

    private static bool Unnamed(IMistType refinement)
    {
        return Requirement.Refined(refinement) is not null && Requirement.OfType(refinement) is not { Bounds.IsEmpty: true };
    }

    private static bool IsStructClosing(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? IsStructClosing(aliased) : type is ConstructedType { Definition: StructType };
    }

    private static bool IsSpan(IMistType definition)
    {
        return definition.FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName
            || definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName;
    }
}