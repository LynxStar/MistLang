using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructorWitnesses
{
    /// <summary>
    /// The factories of <paramref name="parameter"/> alone, where <see cref="Of"/> adds those of the slots it reaches. A
    /// factored slot answers with the ones its receiver carries, so every read of one compares equal by reference.
    /// </summary>
    private static IReadOnlyList<ConstructorFactoryWitness> Own(TypeParameter parameter)
    {
        return parameter is AssociatedType slot && ClosingWitnesses.IsFactored(slot)
            ? [.. ClosingWitnesses.SlotFactories(slot.Receiver).Where(factory => IsSameSlot(factory.Parameter, slot))]
            : [.. parameter.ConstraintsList.OfType<ConstructorConstraint>().Select((constraint, index) => new ConstructorFactoryWitness(parameter, constraint.ParameterTypes, index))];
    }

    internal static IReadOnlyList<ConstructorFactoryWitness> OfSlots(TypeParameter receiver)
    {
        var factories = new List<ConstructorFactoryWitness>();

        foreach(var slot in SlotLift.Synthesized([receiver]).Where(ClosingWitnesses.IsFactored))
        {
            slot.DeclaringMethod = receiver.DeclaringMethod;
            var signatures = new List<IReadOnlyList<IMistType>>();

            foreach(var constraint in SlotLift.AtEachClosing(slot).SelectMany(closing => closing.ConstraintsList).OfType<ConstructorConstraint>())
            {
                if(!signatures.Exists(signature => Same(signature, constraint.ParameterTypes)))
                {
                    signatures.Add(constraint.ParameterTypes);
                }
            }

            factories.AddRange(signatures.Select((signature, index) => new ConstructorFactoryWitness(slot, signature, index)));
        }

        return factories;
    }

    internal static TypeParameter Receiver(TypeParameter parameter)
    {
        return parameter is AssociatedType slot ? slot.Receiver : parameter;
    }

    internal static bool IsSameSlot(TypeParameter left, TypeParameter right)
    {
        return left is AssociatedType one && right is AssociatedType other
            ? ReferenceEquals(one.Slot, other.Slot) && one.Arguments.Zip(other.Arguments).All(pair => ConversionRelation.IsIdentity(pair.First, pair.Second))
            : left is not AssociatedType && right is not AssociatedType;
    }

    public static (string Type, string Value) Answer(ConstructorFactoryWitness witness, IMistType closing, ConcreteType conformer)
    {
        var substitution = TypeSubstitution.ForReceiver(closing as ConstructedType);
        var (product, signature, forwarded) = Bind(witness, close);
        var spelled = Spelled(witness, signature, close);

        return (DelegateType(product, spelled), Taking(spelled, product, signature, forwarded is not null ? BodyEmitter.ReadFactory(forwarded)
            : RestatedSource(product, signature) ?? HeldFactory(product, signature, new HashSet<string>(StringComparer.Ordinal), 0, witnessReceiver: null), 0));

        IMistType close(IMistType type)
        {
            return TypeSlots.Applied(substitution.Apply(type, interner: null), closing, conformer);
        }
    }

    private static (Constructor Constructor, IReadOnlyList<IMistType> Inputs)? FilledByConformer(IMistType product, IReadOnlyList<IMistType> signature)
    {
        if(((BodyEmitter.EnclosingType as ConstructedType)?.Definition ?? BodyEmitter.EnclosingType) is not ConcreteType conformer
            || Defaultability.DeclarationOf(product) is not ConcreteType declaration)
        {
            return null;
        }

        var inputs = signature.Select(type => type is ConstructedType { Definition: TypeSlot slot } applied
            ? TypeSlots.Close(slot, conformer, applied.TypeArguments, interner: null) ?? type : type).ToList();
        return ConstructorConstraintSelection.Find(declaration, TypeSubstitution.ForReceiver(product as ConstructedType), inputs, interner: null) is { } constructor
            ? (constructor, inputs) : null;
    }

    private static List<IMistType> Spelled(ConstructorFactoryWitness witness, IReadOnlyList<IMistType> signature, Func<IMistType, IMistType> close)
    {
        return [.. witness.Signature.Select((type, i) => AppliedSlotLifts.Erased(type) is { } bound ? TypeNameEmitter.Closed(close(bound)) : signature[i])];
    }

    private static string Taking(
        IReadOnlyList<IMistType> spelled, IMistType product, IReadOnlyList<IMistType> signature, string factory, int depth)
    {
        var casts = signature.Select((type, i) => TypeNameEmitter.Emit(type) is var taken && taken == TypeNameEmitter.Emit(spelled[i]) ? "" : $"({taken})(object)").ToList();

        if(casts.TrueForAll(cast => cast.Length == 0))
        {
            return factory;
        }

        var arguments = string.Join(", ", ArgumentNames(signature, depth).Zip(casts, (name, cast) => cast + name));
        return $"({LambdaParameters(signature, depth)}) => (({DelegateType(product, signature)})({factory}))({(signature.Count > DelegateCeiling.Inputs ? $"({arguments})" : arguments)})";
    }
}