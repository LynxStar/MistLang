using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class DefaultWitnesses
{
    private static IEnumerable<TypeParameter> ConstrainedElements(TypeParameter parameter)
    {
        return Filled([parameter], TypeSubstitution.Empty).Select(pair => pair.Parameter);
    }

    /// <summary>
    /// Each parameter with the type a closing fills it with, a pack giving one pair for each of its elements. The width is
    /// the closing's own, since a body can create a wider or narrower closing than the specialization it is written in.
    /// </summary>
    internal static IEnumerable<(TypeParameter Parameter, IMistType Product)> Filled(IReadOnlyList<TypeParameter> parameters, TypeSubstitution closing)
    {
        foreach(var parameter in parameters.Select(Unexpanded).Distinct())
        {
            var product = TypeNameEmitter.Closed(closing.Apply(parameter, interner: null));
            if(!parameter.IsPack || MonomorphReference.Elements(product) is not { } elements)
            {
                yield return (parameter, product);
                continue;
            }

            for(var index = 0; index < elements.Count; index++)
            {
                yield return (parameter.ElementAt(index), elements[index]);
            }
        }
    }

    private static TypeParameter Unexpanded(TypeParameter parameter)
    {
        return parameter is PackElementType { Pack: { PackLength: null } pack } && DefaultConstraintWitness.Constrains(pack) ? pack : parameter;
    }

    internal static IEnumerable<TypeParameter> Read(IMistType product)
    {
        return TypeParameterReach.Collect(TypeNameEmitter.Closed(product))
            .SelectMany(parameter => parameter.IsPack && MonomorphReference.Elements(parameter) is { } elements ? elements.OfType<TypeParameter>() : [parameter])
            .Select(Declared);
    }

    internal static TypeParameter Declared(TypeParameter parameter)
    {
        parameter = TypeParameterReach.Written(parameter);
        return Monomorph.InScope()?.Declared(parameter) ?? parameter;
    }
}