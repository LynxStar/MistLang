using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class AbstractDispatch
{
    /// <summary>
    /// The abstract's type parameters that the member's constraints name, directly or through one another's, where the
    /// closing's argument is no type C# takes as a constraint: a struct, a sealed or intrinsic class, a union or a
    /// tuple. A struct's private route and copy keep each as a type parameter of their own rather than spell it at the
    /// closing, and take a hidden value of it beside the slot values so that a call inside a copy, which names no type
    /// arguments, still lets C# infer it. An argument C# does take is spelled, so the route can still call a member of
    /// the struct's own that answers the closing under a constraint naming it.
    /// </summary>
    private static List<TypeParameter> Kept(Method member, ConstructedType closing)
    {
        var declared = member.SourceDeclaration ?? member;

        if(declared.DeclaringType is not AbstractType definition)
        {
            return [];
        }

        var slots = AbstractClosingEmitter.Slots(definition);
        var named = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<TypeParameter>(declared.TypeParametersList);

        while(pending.TryDequeue(out var parameter))
        {
            foreach(var type in parameter.ConstraintsList.SelectMany(constraint => constraint switch
            {
                TypeConstraint typed => [typed.ConstraintType],
                ConstructorConstraint constructor => constructor.ParameterTypes,
                _ => [],
            }))
            {
                foreach(var found in TypeParameterOccurrences.In(type))
                {
                    if(definition.TypeParametersList.Exists(each => ReferenceEquals(each, found)) && !slots.Contains(found)
                        && (found.Ordinal >= closing.TypeArguments.Count || !Constrains(closing.TypeArguments[found.Ordinal])) && named.Add(found))
                    {
                        pending.Enqueue(found);
                    }
                }
            }
        }

        return [.. definition.TypeParametersList.Where(named.Contains)];
    }

    private static IReadOnlyList<ConstructorFactoryWitness> KeptFactories(List<TypeParameter> kept, ConstructedType closing)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        return ConstructorWitnesses.Of(kept).Where(factory =>
            ConstructorWitnesses.NeedsConstructionInputs(substitution.Apply(factory.Parameter, interner: null))).ToList();
    }

    internal static bool Constrains(IMistType argument)
    {
        return argument switch
        {
            TypeParameter parameter => !SlotRoutes.IsValueRouted(parameter),
            ConstructedType constructed => constructed.Definition is AbstractType or ClassType { IsSealed: false, IsIntrinsic: false },
            AbstractType or ClassType { IsSealed: false, IsIntrinsic: false } => true,
            _ => false,
        };
    }

    private static TypeSubstitution Keeping(TypeSubstitution substitution, List<TypeParameter> kept)
    {
        return kept.Aggregate(substitution, (each, parameter) => each.With(parameter, parameter));
    }

    private static string WithKept(string signature, string name, List<TypeParameter> kept,
        IReadOnlyList<ConstructorFactoryWitness> factories)
    {
        if(kept.Count == 0)
        {
            return signature;
        }

        var at = signature.IndexOf(name, StringComparison.Ordinal) + name.Length;
        var types = string.Join(", ", kept.Select(DependentCarrierNames.Parameter));
        var spliced = signature[at] == '<' ? signature.Insert(at + 1, $"{types}, ") : signature.Insert(at, $"<{types}>");
        var open = spliced.IndexOf('(', at) + 1;
        var hidden = string.Join(", ", kept.Select(parameter => $"{DependentCarrierNames.Parameter(parameter)} {KeptName(parameter)}")
            .Concat(ConstructorWitnesses.Parameters(factories)));

        return spliced.Insert(open, spliced[open] == ')' ? hidden : $"{hidden}, ");
    }

    private static string KeptName(TypeParameter parameter)
    {
        return Unspellable([DependentCarrierNames.Parameter(parameter), "Kept"]);
    }

    private static string KeptTypeArguments(List<string> kept, string forwarding)
    {
        return kept.Count == 0 ? forwarding : $"<{string.Join(", ", forwarding.Length == 0 ? kept : [.. kept, forwarding[1..^1]])}>";
    }

    private static string Joined(List<string> kept, string arguments)
    {
        return string.Join(", ", kept.Append(arguments).Where(argument => argument.Length > 0));
    }

    public static string RouteTypeArguments(string? name, string written)
    {
        return written.Length > 0 && routing is { } routes && Routed(name) is { } member && Kept(member, routes.Closing) is { Count: > 0 } kept
            ? KeptTypeArguments(kept.ConvertAll(TypeNameEmitter.Emit), written)
            : written;
    }

    private static Method? Routed(string? name)
    {
        return routing is { } routes && name is not null ? routes.Members.Find(member => RouteName(member, routes.Spelled) == name) : null;
    }
}