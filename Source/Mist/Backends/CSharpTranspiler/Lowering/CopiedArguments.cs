using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which type parameters reach an argument of a type emitted once per closing. C# spells a range and its base alike, but
/// <see cref="UnionSpecialization"/> gives each a copy of its own, so two arguments of such a parameter are one closing
/// only when Mist names them alike too. Everywhere else the C# spelling alone tells closings apart.
/// </summary>
internal sealed class CopiedArguments
{
    private readonly HashSet<TypeParameter> reaching = new(ReferenceEqualityComparer.Instance);

    public CopiedArguments(IEnumerable<ClosingFill> fills)
    {
        if(!UnionSpecialization.CopiesTypes())
        {
            return;
        }

        var filled = fills.SelectMany(fill => fill.Parameters.Zip(fill.Arguments, (parameter, argument) => (Parameter: TypeParameterReach.Source(parameter), Argument: argument))).ToList();
        var sources = filled
            .SelectMany(pair => TypeParameterReach.Collect(pair.Argument).Union(TypeParameterReach.Spelled(pair.Argument)).Select(source => (pair.Parameter, Source: TypeParameterReach.Source(source))))
            .ToLookup(entry => entry.Parameter, entry => entry.Source, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var pending = new Stack<TypeParameter>(filled.Select(pair => pair.Parameter)
            .Where(parameter => parameter is { DeclaringMethod: null, DeclaringType: { } owner } && UnionSpecialization.Specializes(owner)));

        while(pending.TryPop(out var parameter))
        {
            if(reaching.Add(parameter))
            {
                sources[parameter].ToList().ForEach(pending.Push);
            }
        }
    }

    public bool Reach(TypeParameter parameter)
    {
        return reaching.Contains(TypeParameterReach.Source(parameter));
    }
}