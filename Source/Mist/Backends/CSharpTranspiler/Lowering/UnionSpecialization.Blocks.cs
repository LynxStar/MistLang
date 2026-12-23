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

    public static TypeSubstitution Closing(Method method, IReadOnlyList<IMistType> arguments)
    {
        return TypeSubstitution.ForParameters(ParametersOf(method), arguments);
    }

    /// <summary>
    /// The extension methods copied once per closing of their block's type parameters as well as their own. The methods
    /// of one block share its parameters, so what each method writes decides whether that method is copied, and one
    /// that writes nothing over them stays a C# generic.
    /// </summary>
    private sealed class BlockMethods
    {
        private readonly Dictionary<Method, IReadOnlyList<TypeParameter>> copied = [];

        private readonly List<Candidate> candidates = [];

        private readonly CarriedParameters carried;

        public BlockMethods(ProgramModelClass model, CarriedParameters carried)
        {
            this.carried = carried;
            foreach(var block in SourceTypes.ExtensionsOf(model).Where(block => block is { TypeParametersList.Count: > 0, DeclarationNode: not null }))
            {
                candidates.AddRange(block.MethodsList.Select(method => new Candidate(method, block)));
            }
        }

        public int Count => copied.Count;

        public IReadOnlyDictionary<Method, IReadOnlyList<TypeParameter>> Copied => copied;

        public IReadOnlyList<TypeParameter>? CopiedParameters(Method method)
        {
            return copied.GetValueOrDefault(method);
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

        private sealed class Candidate
        {
            public Candidate(Method method, ExtensionBlock block)
            {
                Method = method;
                Block = block;
                var nodes = method.Body is { } body ? BodyWalker.DescendantsAndSelf(body).ToList() : [];
                ProducesAbsence = ProducesAbsenceOf(nodes, block.TypeParametersList);
                Calls = [.. nodes.Select(Use).OfType<MethodUse>()];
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

            private static IEnumerable<IMistType> Parts(IMistType type)
            {
                var parts = CarrierVisibility.Parts(type);
                if(type is ConstructedType { Enclosing: { } enclosing })
                {
                    parts = parts.Append(enclosing);
                }

                return parts.SelectMany(Parts).Prepend(BodyEmitter.Unaliased(type));
            }

            private static MethodUse? Use(object node)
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
                    _ => null,
                };
            }
        }
    }
}