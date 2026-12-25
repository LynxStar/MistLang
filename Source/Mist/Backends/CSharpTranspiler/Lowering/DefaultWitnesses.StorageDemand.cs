using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class DefaultWitnesses
{
    private sealed class StorageDemand
    {
        private readonly Dictionary<ConcreteType, Demand> demands = new(ReferenceEqualityComparer.Instance);

        public IReadOnlyList<TypeParameter> Of(ConcreteType root)
        {
            var demand = Get(root);
            // A conformer can construct another closing of itself, so solve demand over declarations to a fixed point.
            var changed = true;
            while(changed)
            {
                changed = false;
                var count = demands.Count;
                foreach(var (declaration, entry) in demands.ToArray())
                {
                    var inputs = entry.NestedTypes.SelectMany(StoredInputs)
                        .Concat(entry.Sources.SelectMany(source => Inputs(source.Product, source.ForBase)))
                        .Concat(entry.Answers.SelectMany(DefaultInputs));
                    foreach(var parameter in inputs)
                    {
                        if(Encloses(parameter.DeclaringType, declaration) && entry.Parameters.Add(parameter))
                        {
                            changed = true;
                        }
                    }
                }

                changed |= demands.Count != count;
            }

            return demand.Parameters.SelectMany(parameter => Elements(parameter, root)).DistinctBy(DefaultConstraintWitness.Name).ToList();
        }

        private Demand Get(ConcreteType declaration)
        {
            if(!demands.TryGetValue(declaration, out var demand))
            {
                var nestedTypes = NestedDeclarations(declaration).ToList();
                var nestedZeroes = nestedTypes
                    .Where(type => !DefaultSynthesis.NeedsSentinel(type) && DefaultSynthesis.IsDefaultable(type))
                    .SelectMany(Defaultability.ZeroNeeded);
                var parameters = ConstrainedInScope(declaration).Concat(nestedZeroes)
                    .Where(parameter => Encloses(parameter.DeclaringType, declaration));
                demand = new Demand(new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance),
                    nestedTypes, Sources(declaration).ToList(), Answers(declaration).ToList());
                demands.Add(declaration, demand);
            }

            return demand;
        }

        private static IEnumerable<ConcreteType> NestedDeclarations(MemberType declaration)
        {
            return declaration.NestedTypes.OfType<MemberType>().SelectMany(nested =>
                nested is ConcreteType concrete ? new[] { concrete } : NestedDeclarations(nested));
        }

        private static IEnumerable<(IMistType Product, bool ForBase)> Sources(ConcreteType declaration)
        {
            if(declaration is ClassType { BaseType: { } baseType })
            {
                yield return (baseType, true);
            }

            var abstracts = SlotLift.Reached(declaration);
            foreach(var (reached, definition, closing) in AbstractInheritance.Reached(abstracts, interner: null))
            {
                foreach(var factory in AbstractFactoryEmitter.Factories(definition).Where(factory => factory.Parameter is TypeSlot).DistinctBy(factory => factory.Parameter))
                {
                    yield return (TypeSlots.Applied(factory.Parameter, reached, declaration), false);
                }

                if(!definition.MethodsList.Exists(method => method is { Body: not null, Modifiers.IsStatic: false }))
                {
                    continue;
                }

                foreach(var factory in ConstructorWitnesses.Of(definition.TypeParametersList).DistinctBy(factory => factory.Parameter))
                {
                    yield return (closing.Apply(factory.Parameter, interner: null), false);
                }
            }
        }

        private static IEnumerable<IMistType> Answers(ConcreteType declaration)
        {
            return AbstractInheritance.Reached(SlotLift.Reached(declaration), interner: null).SelectMany(reached =>
                AbstractDefaultEmitter.Constrained(reached.Definition).Select(parameter => AbstractDefaultEmitter.Product(parameter, reached.Type, declaration)));
        }

        private IEnumerable<TypeParameter> Inputs(IMistType product, bool forBase)
        {
            product = BodyEmitter.Unaliased(product);
            if(Defaultability.DeclarationOf(product) is not { Assembly.Kind: not MistAssemblyKind.Ambient } declaration)
            {
                return [];
            }

            var close = TypeSubstitution.ForReceiver(product as ConstructedType);
            var parameters = StoredInputs(declaration);
            if(!forBase && !DefaultSynthesis.NeedsSentinel(declaration))
            {
                parameters = parameters.Concat(Defaultability.ZeroNeeded(declaration));
            }

            return parameters.SelectMany(parameter => DefaultInputs(close.Apply(parameter, interner: null)))
                .Concat(ConstructorWitnesses.Stored(declaration).SelectMany(factory => Inputs(close.Apply(factory.Parameter, interner: null), forBase: false)));
        }

        private IEnumerable<TypeParameter> DefaultInputs(IMistType type)
        {
            if(type is TypeParameter parameter)
            {
                return [parameter];
            }

            if(type is SpreadType spread)
            {
                return DefaultInputs(spread.Operand);
            }

            if(type is LiftedType { Value: TypePackValue closed })
            {
                return closed.Elements.SelectMany(DefaultInputs);
            }

            if((type as ITupleType ?? Defaultability.NewtypeShape(type)) is { } tuple)
            {
                return tuple.ElementTypes.SelectMany(DefaultInputs);
            }

            if(DefaultSynthesis.DeclarationWithDefault(type) is not { Assembly.Kind: not MistAssemblyKind.Ambient } declaration)
            {
                return [];
            }

            var close = TypeSubstitution.ForReceiver(type as ConstructedType);
            return StoredInputs(declaration).Concat(Defaultability.ZeroNeeded(declaration))
                .SelectMany(input => DefaultInputs(close.Apply(input, interner: null)))
                .Concat(ConstructorWitnesses.Stored(declaration).SelectMany(factory => Inputs(close.Apply(factory.Parameter, interner: null), forBase: false)));
        }

        private IEnumerable<TypeParameter> StoredInputs(ConcreteType declaration)
        {
            return HasParametersInScope(declaration) ? Get(declaration).Parameters.ToArray() : [];
        }

        private sealed record Demand(HashSet<TypeParameter> Parameters, List<ConcreteType> NestedTypes,
            List<(IMistType Product, bool ForBase)> Sources, List<IMistType> Answers);
    }
}