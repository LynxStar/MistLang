using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    public static IReadOnlyList<TypeParameter> ParametersOf(Method method)
    {
        return BlockCopyParameters(method) ?? method.TypeParametersList;
    }

    public static IReadOnlyList<TypeParameter>? BlockCopyParameters(Method method)
    {
        return active?.blocks.CopiedParameters(method.SourceDeclaration ?? method);
    }

    public static Method? CopiedGetter(Property property)
    {
        return active?.blocks.CopiedGetter(property);
    }

    internal static object SourceMember(Method method)
    {
        return (method as ExtensionGetter)?.Property ?? (object)method;
    }

    public static TypeSubstitution Closing(Method method, IReadOnlyList<IMistType> arguments)
    {
        return TypeSubstitution.ForParameters(ParametersOf(method), arguments);
    }

    /// <summary>
    /// The extension methods, and the getters of extension properties, copied once per closing of their block's type
    /// parameters as well as their own. The members of one block share its parameters, so what each member writes decides
    /// whether that member is copied, and one that writes nothing over them stays a C# generic.
    /// </summary>
    private sealed class BlockMethods
    {
        private readonly Dictionary<Method, IReadOnlyList<TypeParameter>> copied = [];

        private readonly List<Candidate> candidates = [];

        private readonly Dictionary<Property, ExtensionGetter> getters = [];

        private readonly CarriedParameters carried;

        public BlockMethods(ProgramModelClass model, CarriedParameters carried)
        {
            this.carried = carried;
            var blocks = SourceTypes.ExtensionsOf(model).Where(block => block is { TypeParametersList.Count: > 0, DeclarationNode: not null }).ToList();
            foreach(var property in blocks.SelectMany(block => block.PropertiesList).Where(property => property.Getter is not null))
            {
                getters.Add(property, new(property, property.Type) { DeclaringBlock = property.DeclaringBlock, DeclarationNode = property.DeclarationNode });
            }

            foreach(var block in blocks)
            {
                candidates.AddRange(block.MethodsList.Select(method => new Candidate(method, block, method.Body, Use)));
                candidates.AddRange(block.PropertiesList.Where(getters.ContainsKey)
                    .Select(property => new Candidate(getters[property], block, (object?)property.Getter!.Body ?? property.Getter.ExpressionBody, Use)));
            }

            if(getters.Count > 0)
            {
                Reads.AddRange(SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root))
                    .OfType<ExtensionPropertyAccessExpression>().Select(Use).OfType<MethodUse>());
            }
        }

        public List<MethodUse> Reads { get; } = [];

        public int Count => copied.Count;

        public IReadOnlyDictionary<Method, IReadOnlyList<TypeParameter>> Copied => copied;

        public IReadOnlyList<TypeParameter>? CopiedParameters(Method method)
        {
            return copied.GetValueOrDefault(method is ExtensionGetter getter && getters.TryGetValue(getter.Property, out var declared) ? declared : method);
        }

        public Method? CopiedGetter(Property property)
        {
            return getters.TryGetValue(property, out var getter) && copied.ContainsKey(getter) ? getter : null;
        }

        public bool IsOnlyInAnother(IHasTypeParameters owner, object part)
        {
            return owner is Method method && copied.ContainsKey(method) && candidates.Exists(candidate => candidate.Holds(part, this))
                && !candidates.Exists(candidate => ReferenceEquals(candidate.Method, owner) && candidate.Holds(part, this));
        }

        public IReadOnlyList<TypeParameter> ParametersOf(IHasTypeParameters declaration)
        {
            return (declaration is Method method ? CopiedParameters(method) : null) ?? declaration.TypeParametersList;
        }

        public IReadOnlyList<IMistType> Arguments(MethodUse use)
        {
            return copied.ContainsKey(use.Method) ? [.. use.BlockArguments, .. use.Arguments] : use.Arguments;
        }

        public void Require(HashSet<MemberType> requiredTypes, HashSet<Method> requiredMethods)
        {
            foreach(var candidate in candidates.Where(candidate => !copied.ContainsKey(candidate.Method)))
            {
                if(candidate.ProducesAbsence || candidate.Written.Exists(isUnspelled) || candidate.Calls.Exists(isCopiedCall))
                {
                    copied.Add(candidate.Method, [.. candidate.Block.TypeParametersList, .. candidate.Method.TypeParametersList]);
                    _ = requiredMethods.Add(candidate.Method);
                }

                bool isUnspelled(IMistType type)
                {
                    return (type is UnionType || (type is ConstructedType { Definition: MemberType definition } && requiredTypes.Contains(definition)))
                        && isOpen(type);
                }

                bool isCopiedCall(MethodUse use)
                {
                    return requiredMethods.Contains(use.Method) && Arguments(use).Any(isOpen);
                }

                bool isOpen(IMistType type)
                {
                    return carried.Of(type).Any(parameter => parameter is not PackElementType && candidate.Block.TypeParametersList.Contains(TypeParameterReach.Source(parameter)));
                }
            }
        }

        private MethodUse? Use(object node)
        {
            return node switch
            {
                InvocationExpression { Method: { } method } call => MethodUse.Of(method, call.Receiver switch
                {
                    MemberAccessExpression access => access.TypeArguments,
                    MethodReferenceExpression reference => reference.TypeArguments,
                    _ => [],
                }),
                FunctionReferenceExpression reference => MethodUse.Of(reference.Method, reference.TypeArguments),
                ExtensionPropertyAccessExpression { BlockClosing: { } closing } read when getters.TryGetValue(read.Property, out var getter) =>
                    new MethodUse(getter, []) { BlockArguments = getter.DeclaringBlock!.TypeParametersList.ConvertAll(parameter => closing.Apply(parameter, interner: null)) },
                _ => null,
            };
        }

        private sealed class Candidate
        {
            public Candidate(Method method, ExtensionBlock block, object? body, Func<object, MethodUse?> use)
            {
                Method = method;
                Block = block;
                var nodes = body is not null ? BodyWalker.DescendantsAndSelf(body).ToList() : [];
                ProducesAbsence = ProducesAbsenceOf(nodes, block.TypeParametersList);
                Calls = [.. nodes.Select(use).OfType<MethodUse>()];
                Written = [.. MethodEmitter.SignatureTypes(method).Concat(method.Modifiers.IsStatic || block.ResolvedReceiverType is null ? [] : [block.ResolvedReceiverType])
                    .Concat(nodes.SelectMany(NestedUnionDependencies.NamedTypes)).Distinct(ReferenceEqualityComparer.Instance).Cast<IMistType>()
                    .SelectMany(Parts).Where(type => type is ConstructedType || (type is UnionType && OptionalUnion.InnerType(type) is null))
                    .Distinct(ReferenceEqualityComparer.Instance).Cast<IMistType>()];
            }

            public Method Method { get; }

            public ExtensionBlock Block { get; }

            public bool ProducesAbsence { get; }

            public List<MethodUse> Calls { get; }

            public List<IMistType> Written { get; }

            public bool Holds(object part, BlockMethods blocks)
            {
                return part is MethodUse use
                    ? Calls.Exists(call => ReferenceEquals(call.Method, use.Slot ?? use.Method) && blocks.Arguments(call).SequenceEqual(use.Arguments))
                    : Written.Contains(part);
            }

            private static IEnumerable<IMistType> Parts(IMistType type)
            {
                var parts = CarrierVisibility.Parts(type);
                if(type is ConstructedType { Enclosing: { } enclosing })
                {
                    parts = parts.Append(enclosing);
                }

                return parts.SelectMany(Parts).Prepend(BodyEmitter.Unaliased(type));
            }
        }
    }
}