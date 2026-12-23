using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The parameters filled with a type parameter that promises the same constructor through another interface. The
/// interface is chosen by how each declaration writes its constraint, so <c>new(int)</c> and <c>new(X)</c> with X
/// closed to int are one signature in Mist and two unrelated constraints in C#, which refuses the first for the second.
/// </summary>
internal static class ForwardedConstructors
{
    public static HashSet<TypeParameter> Of(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, IEnumerable<TypeArgumentClosing> sites)
    {
        var found = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var forwards = new List<(TypeParameter Parameter, TypeParameter Offered)>();

        foreach(var (definition, arguments) in closings)
        {
            var closing = TypeSubstitution.ForParameters(definition.TypeParametersList, arguments);

            foreach(var (parameter, argument) in definition.TypeParametersList.Zip(arguments))
            {
                read(parameter, argument, closing);
            }
        }

        foreach(var site in sites)
        {
            read(site.Parameter, site.Argument, site.Closing);
        }

        var changed = found.Count > 0;

        while(changed)
        {
            changed = false;

            foreach(var (parameter, offered) in forwards)
            {
                changed |= found.Contains(offered) && found.Add(parameter);
            }
        }

        return found;

        void read(TypeParameter parameter, IMistType argument, TypeSubstitution closing)
        {
            if(!Constraints(parameter).Any() || BodyEmitter.Unaliased(argument) is not TypeParameter offered)
            {
                return;
            }

            forwards.Add((parameter, offered));

            if(!Constraints(parameter).All(required => Constraints(offered).Any(offer => IsOneInterface(offer, required, closing))))
            {
                _ = found.Add(parameter);
            }
        }
    }

    private static bool IsOneInterface(
        (IReadOnlyList<IMistType> Written, IReadOnlyList<IMistType> Closed) offer, (IReadOnlyList<IMistType> Written, IReadOnlyList<IMistType> Closed) required,
        TypeSubstitution closing)
    {
        return ConstructorConstraintInterfaces.InterfaceName(offer.Written) == ConstructorConstraintInterfaces.InterfaceName(required.Written)
            && offer.Closed.Zip(required.Closed).All(pair => ConstructorConstraintSelection.IsSameInput(pair.First, closing.Apply(pair.Second, interner: null))
                || TypeParameterReach.Collect(pair.Second).Any(parameter => ReferenceEquals(closing.Apply(parameter, interner: null), parameter)));
    }

    private static IEnumerable<(IReadOnlyList<IMistType> Written, IReadOnlyList<IMistType> Closed)> Constraints(TypeParameter parameter)
    {
        var written = (parameter as AssociatedType)?.Slot.ConstraintsList ?? parameter.ConstraintsList;
        return written.OfType<ConstructorConstraint>().Zip(parameter.ConstraintsList.OfType<ConstructorConstraint>())
            .Where(pair => pair.First.ParameterTypes.Count > 0).Select(pair => (pair.First.ParameterTypes, pair.Second.ParameterTypes));
    }
}