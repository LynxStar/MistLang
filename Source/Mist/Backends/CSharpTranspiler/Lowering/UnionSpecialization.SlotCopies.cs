using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private readonly Dictionary<Method, bool> namesCopyAtSlot = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether an abstract's default names a copy at an associated type. The interface leaves that type open, and a copy
    /// exists only at what a conformer fills it with, so only the conformer can state the body.
    /// </summary>
    public static bool NamesCopyAtSlot(Method method)
    {
        if(active is not { } plan || method is not { Body: { } body, DeclaringType: AbstractType })
        {
            return false;
        }

        if(!plan.namesCopyAtSlot.TryGetValue(method, out var names))
        {
            names = BodyWalker.DescendantsAndSelf(body).Any(node =>
                (BlockMethods.Candidate.Use(node) is { } call && plan.methods.ContainsKey(call.Method.SourceDeclaration ?? call.Method) && CarriesSlot(call))
                || Constructions(node).Any(constructed => plan.types.ContainsKey((MemberType)constructed.Definition)));
            plan.namesCopyAtSlot.Add(method, names);
        }

        return names;
    }

    private static IEnumerable<ConstructedType> Constructions(object node)
    {
        return NestedUnionDependencies.NamedTypes(node).SelectMany(BlockMethods.Candidate.Parts).OfType<ConstructedType>()
            .Where(constructed => constructed.Definition is MemberType && CarriesSlot(constructed));
    }

    private static bool CarriesSlot(IMistType type)
    {
        return TypeParameterReach.Carried(type).Any(parameter => parameter is TypeSlot);
    }

    private static bool CarriesSlot(MethodUse call)
    {
        return call.Arguments.Concat(call.BlockArguments).Any(CarriesSlot);
    }

    private sealed class SlotCopies
    {
        private readonly ProgramModelClass model;

        private readonly List<(AbstractType Abstract, TypeSubstitution Closing)> conformances = [];

        private readonly ILookup<AbstractType, ConstructedType> written;

        public SlotCopies(ProgramModelClass model)
        {
            this.model = model;
            foreach(var conformer in SourceTypes.Of(model).OfType<ConcreteType>())
            {
                var reached = AbstractInheritance.Reached(SlotLift.Reached(conformer), interner: null).ToList();
                if(reached.Exists(each => each.Definition.TypeSlotsList.Count > 0))
                {
                    var fillers = TypeSlots.Closing(conformer, reached.Select(each => each.Definition));
                    conformances.AddRange(reached.Select(each => (each.Definition, each.Substitution.Extend(fillers))));
                }
            }

            written = conformances.Select(each => each.Abstract).Distinct()
                .SelectMany(contract => contract.MethodsList.Where(method => method.Body is not null)
                    .SelectMany(method => BodyWalker.DescendantsAndSelf(method.Body!)).SelectMany(Constructions).Distinct()
                    .Select(constructed => (contract, constructed)))
                .ToLookup(entry => entry.contract, entry => entry.constructed);
        }

        public List<MethodUse> Close(List<MethodUse> calls)
        {
            return [.. calls.Where(CarriesSlot).SelectMany(call => conformances.Select(each => call with
            {
                Arguments = applied(call.Arguments, each.Closing),
                BlockArguments = applied(call.BlockArguments, each.Closing),
            })).Where(call => !CarriesSlot(call))];

            List<IMistType> applied(IReadOnlyList<IMistType> arguments, TypeSubstitution closing)
            {
                return [.. arguments.Select(argument => closing.Apply(argument, model.TypeInterner))];
            }
        }

        public void Intern(HashSet<MemberType> required)
        {
            foreach(var (contract, closing) in conformances)
            {
                foreach(var constructed in written[contract].Where(constructed => required.Contains((MemberType)constructed.Definition)))
                {
                    _ = closing.Apply(constructed, model.TypeInterner);
                }
            }
        }
    }
}