using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Resolution;

internal static class TypeApplications
{
    public static bool IsDeclared(IMistType definition)
    {
        return definition is ITypeAlias || IsConstructible(definition);
    }

    public static IClosingSubstitution Closing(
        IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing, IApplicationReading reading)
    {
        return reading.Extend(reading.ForReceiver(enclosing), reading.ForParameters(parameters, arguments));
    }

    public static IMistType? Target(IRecordedType closing, IApplicationReading reading)
    {
        if(closing.Definition is ITypeAlias alias)
        {
            return alias.AliasedType is { } aliased
                ? reading.Apply(Closing(alias.TypeParameters, closing.Arguments, closing.Enclosing, reading), aliased) : null;
        }

        return IsConstructible(closing.Definition) ? reading.Construct(closing.Definition, closing.Arguments, closing.Enclosing) : null;
    }

    public static bool IsStampable(ITypeParameter parameter)
    {
        foreach(var constraint in parameter.Constraints)
        {
            if(constraint.Kind == TypeParameterConstraintKind.Stampable)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsConstructible(IMistType definition)
    {
        return definition is IMemberType or INewtype or IEnumType;
    }
}