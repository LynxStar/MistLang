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
    private readonly Dictionary<Property, Method> copiedGetters;

    private readonly Dictionary<IReadOnlyList<TypeParameter>, Method> gettersByParameters;

    public static Method? CopiedGetter(Property property)
    {
        return active?.copiedGetters.GetValueOrDefault(property);
    }

    internal static object SourceMember(Method method)
    {
        return (method as ExtensionGetter)?.Property ?? (object)method;
    }

    /// <summary>
    /// The getters of extension properties, each a method whose type parameters are its block's. The members of a block share
    /// those parameters, so no parameter names one getter to copy: each is copied for what it writes itself, and one that
    /// writes nothing over them stays a C# generic.
    /// </summary>
    private sealed class BlockGetters
    {
        private readonly CarriedParameters carried;

        private readonly List<Candidate> candidates = [];

        public BlockGetters(ProgramModelClass model, CarriedParameters carried)
        {
            this.carried = carried;
            var getters = SourceTypes.ExtensionsOf(model).Where(block => block is { TypeParametersList.Count: > 0, DeclarationNode: not null })
                .SelectMany(block => block.PropertiesList.Where(property => property.Getter is not null).Select(property => ExtensionGetter.Declared(property, block)))
                .ToDictionary(getter => getter.Property);
            if(getters.Count == 0)
            {
                return;
            }

            foreach(var root in SourceBodies.Of(model))
            {
                var nodes = BodyWalker.DescendantsAndSelf(root.Root).ToList();
                var reads = nodes.OfType<ExtensionPropertyAccessExpression>()
                    .Where(read => read.BlockClosing is not null && getters.ContainsKey(read.Property))
                    .Select(read => Read(getters[read.Property], read.BlockClosing!)).ToList();
                Reads.AddRange(reads);
                if(root.Member is Property property && getters.TryGetValue(property, out var getter))
                {
                    var receiver = property.Modifiers.IsStatic ? null : getter.DeclaringBlock!.ResolvedReceiverType;
                    var written = nodes.SelectMany(NestedUnionDependencies.NamedTypes).Append(property.Type).Concat(receiver is null ? [] : [receiver]);
                    candidates.Add(new(getter, [.. written.Distinct().SelectMany(Parts).Distinct()], [.. reads, .. nodes.Select(Call).OfType<MethodUse>()]));
                }
            }
        }

        public List<MethodUse> Reads { get; } = [];

        public bool Require(HashSet<MemberType> requiredTypes, HashSet<Method> requiredMethods)
        {
            var known = requiredMethods.Count;
            foreach(var candidate in candidates.Where(candidate => candidate.Written.Exists(type => IsUnspelled(type, requiredTypes) && IsOpen(type, candidate.Getter))
                || candidate.Calls.Exists(call => requiredMethods.Contains(call.Method) && call.Arguments.Any(argument => IsOpen(argument, candidate.Getter)))))
            {
                _ = requiredMethods.Add(candidate.Getter);
            }

            return requiredMethods.Count > known;
        }

        public bool IsOnlyInAnother(IHasTypeParameters owner, object part)
        {
            return owner is ExtensionGetter && candidates.Exists(candidate => candidate.Holds(part))
                && !candidates.Exists(candidate => ReferenceEquals(candidate.Getter, owner) && candidate.Holds(part));
        }

        private static bool IsUnspelled(IMistType type, HashSet<MemberType> requiredTypes)
        {
            return type is UnionType ? OptionalUnion.InnerType(type) is null
                : type is ConstructedType { Definition: MemberType definition } && requiredTypes.Contains(definition);
        }

        private bool IsOpen(IMistType type, Method getter)
        {
            return carried.Of(type).Any(parameter => getter.TypeParametersList.Contains(TypeParameterReach.Declared(parameter)));
        }

        private static MethodUse Read(Method getter, TypeSubstitution closing)
        {
            return new(getter, getter.TypeParametersList.ConvertAll(parameter => closing.Apply(parameter, interner: null)));
        }

        private static MethodUse? Call(object node)
        {
            return node switch
            {
                InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } => new(method.SourceDeclaration ?? method, access.TypeArguments),
                InvocationExpression { Method: { } method, Receiver: MethodReferenceExpression reference } => new(method.SourceDeclaration ?? method, reference.TypeArguments),
                FunctionReferenceExpression reference => new(reference.Method.SourceDeclaration ?? reference.Method, reference.TypeArguments),
                _ => null,
            };
        }

        private static IEnumerable<IMistType> Parts(IMistType type)
        {
            return CarrierVisibility.Parts(type).Concat(type is ConstructedType { Enclosing: { } enclosing } ? [enclosing] : [])
                .SelectMany(Parts).Prepend(BodyEmitter.Unaliased(type));
        }

        private sealed record Candidate(Method Getter, List<IMistType> Written, List<MethodUse> Calls)
        {
            public bool Holds(object part)
            {
                return part is IMistType type ? Written.Contains(type) : Calls.Exists(call => ReferenceEquals(call, part));
            }
        }
    }
}