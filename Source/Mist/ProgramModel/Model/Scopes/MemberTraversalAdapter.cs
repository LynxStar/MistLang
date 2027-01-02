using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal static partial class TypeMemberLookup
{
    private sealed class MemberTraversalAdapter(MistType root, LookupRequest request, CandidateSet candidates) : IMemberTraversalAdapter
    {
        public IEqualityComparer<IMistType> IdentityComparer => ReferenceEqualityComparer.Instance;

        public IReadOnlyList<IMistType> EmptyAncestors => [];

        public IReadOnlyList<IConstructedType> EmptyPath => Array.Empty<ConstructedType>();

        public IMistType? Definition(IMistType edge)
        {
            return EntityDefinition(edge);
        }

        public bool OwesDeclarations(IMistType type)
        {
            return type is MemberType { OwesDeclarations: true };
        }

        public IMistType? RuntimeBase(IEnumType type)
        {
            return ((EnumType)type).AmbientBase?.Invoke();
        }

        public IMistType? ResolveBase(IMistType type)
        {
            return request.ResolveBase?.Invoke((MistType)type);
        }

        public IReadOnlyList<IConstructedType> Append(IReadOnlyList<IConstructedType> path, IConstructedType construction)
        {
            ConstructedType[] extended = [.. Path(path), (ConstructedType)construction];
            return extended;
        }

        public IMistType Close(IReadOnlyList<IConstructedType> path, IConstructedType construction)
        {
            return TypeSubstitution.Empty.ThroughPath(Path(path), interner: null).Apply(construction, interner: null);
        }

        public bool SameContext(IMistType left, IMistType right)
        {
            return ContextKeys.Same(left, right);
        }

        public bool ComparesSlots(IMistType left, IMistType right)
        {
            return SlotIdentity.Compares(left, right);
        }

        public void AddTypeNames(IMistType type, int depth, IReadOnlyList<IConstructedType> path)
        {
            TypeMemberLookup.AddTypeNames((MistType)type, request, depth, Path(path), candidates);
        }

        public void AddState(IMistType type, int depth, IReadOnlyList<IConstructedType> path)
        {
            TypeMemberLookup.AddState((MistType)type, request, depth, Path(path), candidates, root);
        }

        public void AddMethods(IMistType type, int depth, IReadOnlyList<IConstructedType> path, bool instanceOnly)
        {
            TypeMemberLookup.AddMethods((MistType)type, instanceOnly ? InstanceOnly() : request, depth, Path(path), candidates);
        }

        private LookupRequest InstanceOnly()
        {
            return request with { Visibility = MemberVisibility.InstanceOnly };
        }

        private static IReadOnlyList<ConstructedType> Path(IReadOnlyList<IConstructedType> path)
        {
            return (IReadOnlyList<ConstructedType>)path;
        }
    }
}