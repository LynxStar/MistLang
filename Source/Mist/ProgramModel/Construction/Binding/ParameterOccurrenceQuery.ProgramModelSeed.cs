using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public static class ParameterOccurrenceQuery
{
    private static TypeWalkRole OccurrenceParts()
    {
        return TypeWalkRole.Structure | TypeWalkRole.RefinedBase | TypeWalkRole.AliasTarget
            | TypeWalkRole.LiftedDomain | TypeWalkRole.PackElement | TypeWalkRole.SpreadOperand;
    }

    public static HashSet<IMistType> In(IMistType node, ITypeWalkAdapter adapter)
    {
        var found = new HashSet<IMistType>(adapter.IdentityComparer);
        Collect(node, parameter => _ = found.Add(parameter), adapter);
        return found;
    }

    public static void Collect(IMistType node, Action<IMistType> into, ITypeWalkAdapter adapter)
    {
        TypeGraphWalk.Visit(node, OccurrenceParts(), adapter, part =>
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

    public static bool Mentions(IMistType node, IMistType parameter, ITypeWalkAdapter adapter)
    {
        return TypeGraphWalk.Any(node, OccurrenceParts(), adapter, part =>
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

    public static bool BearsUnknown(IMistType node, ITypeWalkAdapter adapter)
    {
        var parts = (TypeWalkRole.Structure & ~TypeWalkRole.DependentArgument) | TypeWalkRole.RefinedBase | TypeWalkRole.AliasTarget;
        return TypeGraphWalk.Any(node, parts, adapter, adapter.IsUnknown);
    }

    public static bool BearsCapture(IMistType node, ITypeWalkAdapter adapter, Func<object, bool> sought)
    {
        var parts = TypeWalkRole.Structure | TypeWalkRole.RefinedBase | TypeWalkRole.AliasTarget | TypeWalkRole.PackElement;
        return TypeGraphWalk.Any(node, parts, adapter, part =>
        {
            var capture = adapter.Capture(part);
            return capture is not null && sought(capture);
        });
    }
}