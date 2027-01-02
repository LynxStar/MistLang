using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ParamsCollection
{
    internal static ICollectionFacts Facts { get; } = new CollectionFacts();

    public static IMistType? ElementOf(IMistType type)
    {
        return CollectionRules.ElementOf(type, Facts);
    }

    public static bool IsHandedWhole(IMistType argument)
    {
        return CollectionRules.IsHandedWhole(argument, Facts);
    }

    public static int Compare(IMistType left, IMistType right)
    {
        return CollectionRules.Compare(left, right, Facts);
    }

    private sealed class CollectionFacts : ICollectionFacts
    {
        public string EnumerableName => WellKnownTypes.IEnumerable.FullyQualifiedName;
        public string SpanName => WellKnownTypes.Span.FullyQualifiedName;
        public string ReadOnlySpanName => WellKnownTypes.ReadOnlySpan.FullyQualifiedName;

        public IMistType? Inner(IMistType entity)
        {
            return OptionalUnion.InnerType(entity);
        }

        public IMistType? ArrayElement(IMistType entity)
        {
            return Indexability.ArrayElement(entity);
        }

        public IMistType? Yielded(IMistType entity)
        {
            return EnumerableElement.Of(entity);
        }

        public IAddGroup? InstanceAdd(IMistType entity, IConcreteType definition)
        {
            var result = TypeMemberLookup.Find((ConcreteType)definition, LookupRequest.Member("Add", MemberVisibility.InstanceOnly, null));
            return result is MethodGroupResult group ? new AddGroup(entity as ConstructedType, group) : null;
        }

        public bool Implicit(IMistType source, IMistType target)
        {
            return ConversionRelation.IsImplicit(source, target);
        }

        public bool Identity(IMistType left, IMistType right)
        {
            return ConversionRelation.IsIdentity(left, right);
        }
    }

    private sealed class AddGroup(ConstructedType? receiver, MethodGroupResult group) : IAddGroup
    {
        public IReadOnlyList<IMethod> Methods => group.Methods;

        public IMistType? Owner(IMethod method)
        {
            return ((Method)method).DeclaringType;
        }

        public IMistType Substitute(IMethod method, IMistType item)
        {
            var path = group.Paths is { } paths && paths.TryGetValue((Method)method, out var reached) ? reached : null;
            return TypeSubstitution.ForPath(receiver, path, interner: null).Apply(item, interner: null);
        }
    }
}