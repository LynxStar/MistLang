using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The closings that hand a Mist enum to a parameter .NET bounds by <c>class</c>. A bound written in Mist admits an enum,
/// which the compiler emits without the C# keyword, but .NET's own bound cannot be lifted and an enum is stored as a struct.
/// </summary>
internal static class ClrClassBounds
{
    public static IEnumerable<TypeArgumentClosing> Refused(IReadOnlyList<TypeArgumentClosing> closings, IReadOnlyList<TypeArgumentClosing> forwarded)
    {
        var enums = closings.Where(closing => EnumClosings.IsStoredInPlace(closing.Argument)).ToList();
        if(enums.Count == 0)
        {
            return [];
        }

        var reaching = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var closing in forwarded)
            {
                changed |= isBounded(closing.Parameter) && Present(closing.Argument) is TypeParameter source && reaching.Add(source);
            }
        }

        return enums.Where(closing => isBounded(closing.Parameter));

        bool isBounded(TypeParameter parameter)
        {
            return parameter.ClrDeclaresClass || reaching.Contains(parameter);
        }
    }

    private static IMistType Present(IMistType argument)
    {
        var present = ConversionRelation.Unrefined(argument);
        return OptionalUnion.InnerType(present) is { } inner ? ConversionRelation.Unrefined(inner) : present;
    }
}