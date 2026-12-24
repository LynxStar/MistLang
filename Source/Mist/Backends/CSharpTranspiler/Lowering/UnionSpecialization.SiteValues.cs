using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// The parameter of the copy being emitted that <paramref name="closed"/> fills, where it holds a value its site reads.
    /// No member of the copy can read that value again: the factory the site supplied for the parameter holds it. Static
    /// storage has no such factory.
    /// </summary>
    public static IEnumerable<TypeParameter> FilledFromSite(IMistType closed)
    {
        for(var instance = !ConstructorWitnesses.InNativeScope && TypeParameterOccurrences.BearsCapture(closed) ? current : null; instance is not null; instance = instance.Enclosing)
        {
            foreach(var (parameter, argument) in ((instance.Definition as IHasTypeParameters)?.TypeParametersList ?? []).Zip(instance.TypeArguments))
            {
                if(ConversionRelation.IsIdentity(argument, closed))
                {
                    yield return parameter;
                }
            }
        }
    }
}