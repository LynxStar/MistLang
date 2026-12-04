using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed record ConstructionDependency(
    IMistType Type, IReadOnlyList<IMistType>? ArgumentTypes, IReadOnlyList<IMistType>? Signature, SyntaxNode Node, Scope BoundIn)
{
    public static ConstructionDependency Bind(TypeParameter parameter, IReadOnlyList<IMistType> arguments, SyntaxNode node, Scope boundIn)
    {
        var signatures = Signatures(parameter);
        var selected = ConstructorConstraintSelection.SelectSignature(signatures, arguments);
        return new ConstructionDependency(parameter, arguments, selected >= 0 ? signatures[selected] : null, node, boundIn);
    }

    public IEnumerable<Scope> Targets(IMistType type, TypeSubstitution closing, TypeSubstitution receiver, TypeInterner interner)
    {
        if(Defaultability.DeclarationOf(type) is not { } concrete)
        {
            yield break;
        }

        if(ArgumentTypes is null)
        {
            if(Defaultability.HasDefault(type))
            {
                foreach(var scope in ConstructionScopes.Initializers(concrete, usesDefault: true))
                {
                    yield return scope;
                }
            }

            yield break;
        }

        var signatures = Signature is { } bound ? [bound.Select(close).ToList()]
            : Type is TypeParameter parameter ? Signatures(parameter).Select(signature => signature.Select(close).ToList()).ToList()
            : [];
        if(Signature is null)
        {
            // A forwarded signature may only become applicable once its sibling parameters close.
            var arguments = ArgumentTypes.Select(close).ToList();
            var selected = ConstructorConstraintSelection.SelectSignature(signatures, arguments);
            signatures = selected >= 0 ? [signatures[selected]] : signatures.FindAll(signature => signature.Count == arguments.Count);
            if(signatures.Count == 0 && arguments.Count == 0)
            {
                signatures.Add([]);
            }
        }

        var usesDefault = false;
        var reachesConstructor = false;
        foreach(var signature in signatures)
        {
            if(ConstructorConstraintSelection.Find(concrete, receiver, signature, interner) is { } constructor)
            {
                reachesConstructor = true;
                if(constructor.Scope is { } scope)
                {
                    yield return scope;
                }
            }
            else if(signature.Count == 0 && Defaultability.HasImplicitConstructor(type))
            {
                usesDefault = true;
            }
        }

        if(reachesConstructor || usesDefault)
        {
            foreach(var scope in ConstructionScopes.Initializers(concrete, usesDefault))
            {
                yield return scope;
            }
        }

        IMistType close(IMistType type)
        {
            return closing.Apply(type, interner);
        }
    }

    private static List<IReadOnlyList<IMistType>> Signatures(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();
    }
}