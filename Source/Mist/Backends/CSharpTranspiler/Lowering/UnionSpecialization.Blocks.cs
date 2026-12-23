using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    public static IReadOnlyList<TypeParameter> CopyParameters(Method method)
    {
        return active?.blocks.Parameters(method) ?? method.TypeParametersList;
    }

    public static bool CopiesBlock(Method method)
    {
        return active?.blocks.Contains(method) == true;
    }

    public static TypeSubstitution Closing(Method method, IReadOnlyList<IMistType> arguments)
    {
        return TypeSubstitution.ForParameters(CopyParameters(method), arguments);
    }

    public static Method? GetterOf(Property property)
    {
        return active?.blocks.Getter(property) is { } getter && Specializes(getter) ? getter : null;
    }

    /// <summary>
    /// The extension blocks whose own parameters are closed in each copy of their members. Siblings share those
    /// parameters, so a call names its member by the identity of the one list <see cref="Parameters"/> answers with.
    /// </summary>
    private sealed class CopiedBlocks
    {
        private readonly Dictionary<TypeParameter, ExtensionBlock> owners;
        private readonly Dictionary<Property, Method> getters;
        private readonly Dictionary<Method, IReadOnlyList<TypeParameter>> parameters = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, Method> declaring = new(ReferenceEqualityComparer.Instance);

        public CopiedBlocks(IEnumerable<ExtensionBlock> blocks)
        {
            var generic = blocks.Where(block => block.TypeParametersList.Count > 0).ToList();
            owners = generic.SelectMany(block => block.TypeParametersList.Select(parameter => (parameter, block))).ToDictionary();
            getters = generic.SelectMany(block => block.PropertiesList.Select(property => (property, (Method)new ExtensionGetter(property, property.Type)
            {
                DeclaringBlock = block,
                DeclaringType = property.DeclaringType,
                DeclarationNode = property.DeclarationNode,
            }))).ToDictionary();
        }

        public Method? Getter(Property property)
        {
            return getters.GetValueOrDefault(property);
        }

        public IEnumerable<Method>? Copy(TypeParameter parameter)
        {
            if(!owners.TryGetValue(parameter, out var block))
            {
                return null;
            }

            List<Method> members = [.. block.MethodsList, .. block.PropertiesList.Select(property => getters[property])];

            foreach(var member in members.Where(member => !parameters.ContainsKey(member)))
            {
                List<TypeParameter> copied = [.. block.TypeParametersList, .. member.TypeParametersList];
                parameters[member] = copied;
                declaring[copied] = member;
            }

            return members;
        }

        public bool Contains(Method method)
        {
            return parameters.ContainsKey(Declaration(method));
        }

        public IReadOnlyList<TypeParameter> Parameters(Method method)
        {
            return parameters.GetValueOrDefault(Declaration(method)) ?? method.TypeParametersList;
        }

        public Method? Declaring(IReadOnlyList<TypeParameter> list)
        {
            return declaring.GetValueOrDefault(list);
        }

        public IReadOnlyList<IMistType> Arguments(MethodUse use)
        {
            return Contains(use.Method)
                ? [.. use.Method.DeclaringBlock!.TypeParametersList.Select(parameter => use.BlockClosing.Apply(parameter, interner: null)), .. use.Arguments]
                : use.Arguments;
        }

        public int? IndexAmongAlike(Method method, IReadOnlyList<IMistType> arguments)
        {
            if(!Contains(method) || Declaration(method) is not { DeclaringBlock: { } block } declared)
            {
                return null;
            }

            string signature(Method candidate)
            {
                var closing = TypeSubstitution.ForParameters(Parameters(candidate), arguments);
                return string.Join(",", candidate.ParametersList.Select(parameter => closing.Apply(parameter.Type, interner: null).FullyQualifiedName));
            }

            var alike = block.MethodsList.Where(candidate => candidate.Name == declared.Name
                && candidate.TypeParametersList.Count == declared.TypeParametersList.Count && signature(candidate) == signature(declared));

            return alike.Skip(1).Any() ? block.MethodsList.IndexOf(declared) : null;
        }

        private Method Declaration(Method method)
        {
            return method is ExtensionGetter getter ? getters.GetValueOrDefault(getter.Property) ?? method : method.SourceDeclaration ?? method;
        }
    }
}