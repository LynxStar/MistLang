using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class TypeInterner
{
    private sealed partial class Pool : IDependentValuePool
    {
        public IMistType? FindLift(IMistType domain, object value, int hash)
        {
            return LiftedTypes.GetValueOrDefault(new LiftedTypeKey(domain, value, hash));
        }

        public IMistType StoreLift(IMistType domain, object value, int hash)
        {
            var lift = new LiftedType(domain, value);
            LiftedTypes[new LiftedTypeKey(domain, value, hash)] = lift;
            return lift;
        }

        public void ListLift(IMistType lift)
        {
            LiftedSequence.Add((LiftedType)lift);
        }

        public IMistType? FindUnknown(IMistType domain)
        {
            return UnknownValueTypes.GetValueOrDefault(domain);
        }

        public IMistType StoreUnknown(IMistType domain)
        {
            var unknown = new UnknownValueType(domain);
            UnknownValueTypes[domain] = unknown;
            return unknown;
        }

        public IMistType? FindRefinement(IMistType domain, IMistType refinement, IMistType? contract, ITypeParameter? slot)
        {
            return RefinementArguments.GetValueOrDefault((domain, refinement, contract, (TypeParameter?)slot));
        }

        public IMistType StoreRefinement(IMistType domain, IMistType refinement, IMistType? contract, ITypeParameter? slot)
        {
            var parameter = (TypeParameter?)slot;
            var argument = new RefinementArgument(domain, refinement, contract, parameter);
            RefinementArguments[(domain, refinement, contract, parameter)] = argument;
            return argument;
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsDependent;
        }

        public bool IsPack(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsPack;
        }

        public object? LiftedValue(IMistType argument)
        {
            return (argument as LiftedType)?.Value;
        }

        public IMistType? Primitive(IMistType domain)
        {
            return DependentDomains.Primitive(domain);
        }

        public bool Holds(IMistType primitive, object value)
        {
            return DependentDomains.Holds(primitive, value);
        }
    }

    private readonly struct LiftedTypeKey : IEquatable<LiftedTypeKey>
    {
        private readonly IMistType type;
        private readonly object value;
        private readonly int hashCode;

        public LiftedTypeKey(IMistType type, object value, int hashCode)
        {
            this.type = type;
            this.value = value;
            this.hashCode = hashCode;
        }

        public bool Equals(LiftedTypeKey other)
        {
            return DependentValues.Same(type, value, other.type, other.value);
        }

        public override bool Equals(object? obj)
        {
            return obj is LiftedTypeKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }
    }
}