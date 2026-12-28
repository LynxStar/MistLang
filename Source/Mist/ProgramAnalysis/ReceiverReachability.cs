using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class ReceiverReachability
{
    public static bool CanBe(ConcreteType candidate, IMistType receiver)
    {
        return ReachedBase(Open(candidate), receiver) is not null;
    }

    public static IMistType? Closing(ConcreteType candidate, IMistType receiver, TypeInterner interner)
    {
        var open = Open(candidate);
        return ReachedBase(open, receiver) switch
        {
            null => null,
            ConstructedType source when receiver is ConstructedType target => Specialize(open, source, target, interner),
            _ => open,
        };
    }

    private static IMistType? ReachedBase(IMistType open, IMistType receiver)
    {
        var definition = receiver is ConstructedType construction ? construction.Definition : receiver;
        foreach(var (owner, reached, _) in ConformanceAnalyzer.ReceiverChain(open))
        {
            if(!ReferenceEquals(owner, definition))
            {
                continue;
            }

            if(owner is ClassType { DeclaringType: null, TypeParametersList: [var parameter] }
                && OrdinaryParameter(parameter)
                && reached is ConstructedType { Enclosing: null, TypeArguments: [var given] }
                && receiver is ConstructedType { Enclosing: null, TypeArguments: [var expected] }
                && ClosedName(given) && ClosedName(expected)
                && ConversionClassifier.Classify(given, expected) == ConversionKind.None)
            {
                return null;
            }

            return reached;
        }

        return null;
    }

    private static IMistType Specialize(IMistType open, ConstructedType source, ConstructedType target, TypeInterner interner)
    {
        // Release analysis can use an inferred closing only where every possible receiver agrees on it.
        if(open is ConstructedType { Enclosing: null, Definition: ConcreteType candidate }
            && candidate.TypeParametersList.All(OrdinaryParameter)
            && Rigid(source, allowParameters: true) && Rigid(target, allowParameters: false)
            && TypeArgumentInference.Unify(source, target, candidate.TypeParametersList, interner.Emitted) is { } arguments)
        {
            var closing = TypeSubstitution.ForParameters(candidate.TypeParametersList, arguments);
            if(ConversionRelation.IsIdentity(closing.Apply(source, interner), target))
            {
                return closing.Apply(open, interner);
            }
        }

        return open;
    }

    private static bool Rigid(IMistType type, bool allowParameters)
    {
        return type switch
        {
            TypeParameter parameter => allowParameters && OrdinaryParameter(parameter),
            ConstructedType { Enclosing: null, Definition: MemberType { DeclaringType: null } member } constructed
                => member.TypeParametersList.Count == constructed.TypeArguments.Count
                    && member.TypeParametersList.All(OrdinaryParameter)
                    && constructed.TypeArguments.All(argument => Rigid(argument, allowParameters)),
            _ => ClosedName(type),
        };
    }

    private static bool ClosedName(IMistType type)
    {
        return type is MemberType { DeclaringType: null, TypeParametersList.Count: 0 };
    }

    private static bool OrdinaryParameter(TypeParameter parameter)
    {
        return !parameter.IsDependent && !parameter.IsPack;
    }

    private static IMistType Open(MemberType type)
    {
        var enclosing = type.DeclaringType is MemberType outer ? Open(outer) as ConstructedType : null;
        return type.TypeParametersList.Count == 0 && enclosing is null
            ? type
            : new ConstructedType(type, type.TypeParametersList, enclosing);
    }
}