using System.Collections.Immutable;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static partial class CloneDispatch
{
    private static bool LexicallyAvailable(TypeParameter parameter, object origin)
    {
        if(origin is not Scope scope)
        {
            return true;
        }

        for(var current = scope; current is not null; current = current.Parent)
        {
            if(ReferenceEquals(current, parameter.Scope))
            {
                return true;
            }
        }

        return false;
    }

    private static void RetainCompatible(TypeParameter parameter, TypeParameter atCall, IEnumerable<ConcreteType>? candidates,
        ImmutableDictionary<ConcreteType, Evidence>.Builder reached)
    {
        foreach(var candidate in candidates ?? [])
        {
            if(candidate.DerivedCloneConformance is { } closing && Compatible(parameter, candidate) && Compatible(atCall, candidate))
            {
                _ = reached.TryAdd(candidate, new Evidence(closing, parameter));
            }
        }
    }

    private static bool Compatible(TypeParameter parameter, ConcreteType candidate)
    {
        return parameter.ConstraintsList.All(constraint => constraint switch
        {
            KeywordConstraint { Kind: TypeParameterConstraintKind.Class } => candidate is ClassType,
            KeywordConstraint { Kind: TypeParameterConstraintKind.Struct } => candidate is StructType,
            KeywordConstraint { Kind: TypeParameterConstraintKind.Readonly } => Declarations.IsReadonly(candidate),
            KeywordConstraint { Kind: TypeParameterConstraintKind.Mutable } => !Declarations.IsReadonly(candidate),
            TypeConstraint bound => CompatibleBound(parameter, candidate, bound.ConstraintType),
            _ => true,
        });
    }

    private static bool CompatibleBound(TypeParameter parameter, ConcreteType candidate, IMistType bound)
    {
        if(bound is TypeParameter || bound.FullyQualifiedName == "System.Object")
        {
            return true;
        }

        var self = candidate.DerivedClone?.ReturnType ?? candidate;
        var closed = TypeSubstitution.ForParameters([parameter], [self]).Apply(bound, interner: null);
        return ConformanceAnalyzer.ReceiverChain(self).Any(entry => MayMatch(closed, entry.Reached))
            || ConformanceAnalyzer.ReachedTypes(candidate.BaseAbstractTypes.Concat(candidate.ConformancesList.Select(conformance => conformance.AbstractType)),
                interner: null, conformer: candidate).Any(entry => MayMatch(closed, entry.Type));
    }

    internal sealed record Evidence(IMistType Closing, TypeParameter? UnresolvedArgument, bool Escaped = false);
}