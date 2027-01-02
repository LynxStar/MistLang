using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public static class ParameterOccurrenceQuery
{
    private static TypeWalkRole OccurrenceParts()
    {
        return TypeWalkRole.Structure | TypeWalkRole.RefinedBase | TypeWalkRole.AliasTarget
            | TypeWalkRole.LiftedDomain | TypeWalkRole.PackElement | TypeWalkRole.SpreadOperand;
    }

    public static HashSet<IMistType> In(IMistType type, ITypeWalkAdapter adapter)
    {
        var found = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        Collect(type, parameter => _ = found.Add(parameter), adapter);
        return found;
    }

    public static void Collect(IMistType type, Action<IMistType> into, ITypeWalkAdapter adapter)
    {
        TypeGraphWalk.Visit(type, OccurrenceParts(), adapter, part =>
        {
            if(adapter.Parameter(part) is IMistType parameter)
            {
                into(adapter.PackRoot(parameter) ?? parameter);
            }
            else if(adapter.IsDeclaration(part))
            {
                var declaration = part;
                while(declaration is IMistType current)
                {
                    foreach(var declared in adapter.Parameters(current))
                    {
                        into(declared);
                    }

                    declaration = current.DeclaringType;
                }
            }
        });
    }

    public static bool Mentions(IMistType type, IMistType parameter, ITypeWalkAdapter adapter)
    {
        return TypeGraphWalk.Any(type, OccurrenceParts(), adapter, part =>
        {
            if(adapter.Parameter(part) is IMistType reached)
            {
                return ReferenceEquals(adapter.PackRoot(reached) ?? reached, parameter);
            }

            if(adapter.IsDeclaration(part))
            {
                var declaration = part;
                while(declaration is IMistType current)
                {
                    foreach(var declared in adapter.Parameters(current))
                    {
                        if(ReferenceEquals(declared, parameter))
                        {
                            return true;
                        }
                    }

                    declaration = current.DeclaringType;
                }
            }

            return false;
        });
    }

    public static bool BearsUnknown(IMistType type, ITypeWalkAdapter adapter)
    {
        var parts = (TypeWalkRole.Structure & ~TypeWalkRole.DependentArgument) | TypeWalkRole.RefinedBase | TypeWalkRole.AliasTarget;
        return TypeGraphWalk.Any(type, parts, adapter, adapter.IsUnknown);
    }

    public static bool BearsCapture(IMistType type, ITypeWalkAdapter adapter, Func<object, bool> sought)
    {
        var parts = TypeWalkRole.Structure | TypeWalkRole.RefinedBase | TypeWalkRole.AliasTarget | TypeWalkRole.PackElement;
        return TypeGraphWalk.Any(type, parts, adapter, part => adapter.Capture(part) is object capture && sought(capture));
    }
}