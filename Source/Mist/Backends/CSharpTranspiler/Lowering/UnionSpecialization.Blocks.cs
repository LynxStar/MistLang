using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;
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

    internal static object SourceMember(Method method)
    {
        return (method as ExtensionGetter)?.Property ?? (object)method;
    }

    internal static (Method Method, IReadOnlyList<IMistType> Arguments)? ExtensionCopy(object node)
    {
        return BlockMethods.UseIn(node) is { Method.DeclaringType: null } use && Specializes(use.Method) ? (use.Method, active!.blocks.Arguments(use)) : null;
    }

    internal static ClassType? HolderOf(Method method, IReadOnlyList<IMistType> arguments)
    {
        return active?.dependencies?.HolderOf(method, Name(method, arguments));
    }

    internal static IReadOnlyList<IMistType> OpenedIn(Method method, IReadOnlyList<IMistType> arguments)
    {
        return active?.dependencies?.IsOpened(method, Name(method, arguments)) == true
            ? [.. arguments.SelectMany(ConfinedParts.Of).DistinctBy(part => part.FullyQualifiedName, StringComparer.Ordinal)] : [];
    }

    internal static IReadOnlySet<ExtensionBlock> BlocksHeldBy(MemberType owner)
    {
        return active?.dependencies?.BlocksHeld(holder => ReferenceEquals(holder, owner)) ?? new HashSet<ExtensionBlock>();
    }

    internal static IReadOnlySet<ExtensionBlock> BlocksHeldIn(CompilationUnit unit)
    {
        return active?.dependencies?.BlocksHeld(holder => unit.Types.Contains(NestedUnionDependencies.Outermost(holder))) ?? new HashSet<ExtensionBlock>();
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

        private readonly HashSet<Method> refused;

        private readonly ConvertedViews views;

        private readonly HashSet<Method> reached = [];

        public BlockMethods(ProgramModelClass model, CarriedParameters carried, HashSet<Method> refused, ConvertedViews views)
        {
            this.refused = refused;
            this.carried = carried;
            this.views = views;
            foreach(var block in SourceTypes.ExtensionsOf(model).Where(block => block is { TypeParametersList.Count: > 0, DeclarationNode: not null }))
            {
                candidates.AddRange(block.MethodsList.Select(method => new Candidate(method, method.Body, block)));
                candidates.AddRange(block.PropertiesList.Where(property => property.Getter is not null).Select(property => new Candidate(
                    ExtensionPropertyCalls.Getter(property, block, property.Type, closing: null), (object?)property.Getter!.Body ?? property.Getter.ExpressionBody, block)));
            }
        }

        /// <summary>
        /// The extensions that test a value against a parameter of their block. Such a parameter closed with a view is
        /// <c>object</c> as a C# type argument, which every value is, so only a copy tests for the class it is closed with.
        /// </summary>
        public static List<Method> TestingParameters(ProgramModelClass model)
        {
            return new BlockMethods(model, new CarriedParameters(), [], new ConvertedViews(model)).candidates.FindAll(candidate => candidate.TestsParameter).ConvertAll(candidate => candidate.Method);
        }

        public int Count => copied.Count;

        public IReadOnlyDictionary<Method, IReadOnlyList<TypeParameter>> Copied => copied;

        public IReadOnlyList<TypeParameter>? CopiedParameters(Method method)
        {
            return copied.GetValueOrDefault(method);
        }

        public bool IsOnlyInAnother(IHasTypeParameters owner, object part)
        {
            return owner is Method method && copied.ContainsKey(method) && candidates.Exists(candidate => candidate.Holds(part, this))
                && !candidates.Exists(candidate => candidate.Method.Equals(method) && candidate.Holds(part, this));
        }

        public IReadOnlyList<TypeParameter> ParametersOf(IHasTypeParameters declaration)
        {
            return (declaration is Method method ? CopiedParameters(method) : null) ?? declaration.TypeParametersList;
        }

        public IReadOnlyList<IMistType> Arguments(MethodUse use)
        {
            return copied.ContainsKey(use.Method) ? [.. use.BlockArguments, .. use.Arguments] : use.Arguments;
        }

        /// <summary>
        /// Where the method stands in its block when a copied overload takes the same C# parameters at this closing, as
        /// <c>Get(T)</c> and <c>Get(bool)</c> do where <c>T</c> is <c>bool</c>.
        /// </summary>
        public int? IndexAmongAlike(Method method, IReadOnlyList<IMistType> arguments)
        {
            if(!copied.TryGetValue(method, out var parameters) || method is not { DeclaringBlock: { } block })
            {
                return null;
            }

            var taken = closedOver(method, parameters);
            var isAlike = block.MethodsList.Exists(other => !ReferenceEquals(other, method) && other.Name == method.Name
                && copied.TryGetValue(other, out var others) && others.Count == parameters.Count && other.ParametersList.Count == taken.Count
                && closedOver(other, others).Zip(taken).All(pair => EmittedType.IsSame(pair.First, pair.Second, interner: null)));

            return isAlike ? block.MethodsList.IndexOf(method) : null;

            List<IMistType> closedOver(Method overload, IReadOnlyList<TypeParameter> closed)
            {
                var closing = TypeSubstitution.ForParameters(closed, arguments);
                return overload.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, interner: null));
            }
        }

        /// <summary>
        /// Asks for a copy of each extension a copied body calls on a value of its own parameter. A copy holds that value as
        /// <c>dynamic</c>, so only a call that names another copy is bound as it is in the generic. A body copied whether or not
        /// the plan asks for an extension has no generic to agree with, so it asks for none.
        /// </summary>
        public void Reach(IEnumerable<MethodUse> calls, Func<TypeParameter, bool> isCopied)
        {
            reached.UnionWith(calls.Where(call => call.BlockArguments.Any(argument => carried.Of(argument).Any(parameter => isCopied(TypeParameterReach.Source(parameter))))).Select(call => call.Method));
        }

        public void Require(HashSet<MemberType> requiredTypes, HashSet<Method> requiredMethods)
        {
            Reach(candidates.Where(candidate => copied.ContainsKey(candidate.Method) && views.AsksFrom(candidate.Method)).SelectMany(candidate => candidate.Calls), _ => true);
            foreach(var candidate in candidates.Where(candidate => !copied.ContainsKey(candidate.Method)))
            {
                if(refused.Contains(candidate.Method) || candidate.ProducesAbsence || views.Asks(candidate.Method) || reached.Contains(candidate.Method) || candidate.Written.Exists(isUnspelled) || candidate.Calls.Exists(isCopiedCall))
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

        public static MethodUse? UseIn(object node)
        {
            return Candidate.Use(node);
        }

        public sealed class Candidate
        {
            public Candidate(Method method, object? body, ExtensionBlock block)
            {
                Method = method;
                Block = block;
                var nodes = body is not null ? BodyWalker.DescendantsAndSelf(body).ToList() : [];
                ProducesAbsence = ProducesAbsenceOf(nodes, block.TypeParametersList.Contains);
                TestsParameter = nodes.OfType<TypeTestPattern>().Any(test => TypeParameterReach.Carried(test.NarrowedType).Any(parameter => block.TypeParametersList.Contains(TypeParameterReach.Source(parameter))));
                Calls = [.. nodes.Select(Use).OfType<MethodUse>()];
                Written = [.. MethodEmitter.SignatureTypes(method).Concat(method.Modifiers.IsStatic || block.ResolvedReceiverType is null ? [] : [block.ResolvedReceiverType])
                    .Concat(nodes.SelectMany(NestedUnionDependencies.NamedTypes)).Distinct(ReferenceEqualityComparer.Instance).Cast<IMistType>()
                    .SelectMany(Parts).Where(type => type is ConstructedType || (type is UnionType && OptionalUnion.InnerType(type) is null))
                    .Distinct(ReferenceEqualityComparer.Instance).Cast<IMistType>()];
            }

            public Method Method { get; }

            public ExtensionBlock Block { get; }

            public bool ProducesAbsence { get; }

            public bool TestsParameter { get; }

            public List<MethodUse> Calls { get; }

            public List<IMistType> Written { get; }

            public bool Holds(object part, BlockMethods blocks)
            {
                return part is MethodUse use
                    ? Calls.Exists(call => call.Method.Equals(use.Slot ?? use.Method) && blocks.Arguments(call).SequenceEqual(use.Arguments))
                    : Written.Contains(part);
            }

            public static IEnumerable<IMistType> Parts(IMistType type)
            {
                var parts = CarrierVisibility.Parts(type);
                if(type is ConstructedType { Enclosing: { } enclosing })
                {
                    parts = parts.Append(enclosing);
                }

                return parts.SelectMany(Parts).Prepend(BodyEmitter.Unaliased(type));
            }

            public static MethodUse? Use(object node)
            {
                return node switch
                {
                    InvocationExpression { Method: { } method } call => MethodUse.Of(method, call.Receiver switch
                    {
                        MemberAccessExpression access => access.TypeArguments,
                        MethodReferenceExpression reference => reference.TypeArguments,
                        _ => [],
                    }),
                    ExtensionPropertyAccessExpression read when ExtensionPropertyCalls.Getter(read)?.Method is { } getter => MethodUse.Of(getter, []),
                    FunctionReferenceExpression reference => MethodUse.Of(reference.Method, reference.TypeArguments),
                    _ => null,
                };
            }
        }
    }
}