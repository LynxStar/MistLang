using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    internal static bool SpecializeAll { get; } = Environment.GetEnvironmentVariable("MIST_SPIKE_SPECIALIZE_ALL") == "1";

    /// <summary>A second switch for the spike: a copy leaves out the methods of a generic type that no emitted body names.</summary>
    internal static bool FollowsUse { get; } = SpecializeAll && Environment.GetEnvironmentVariable("MIST_SPIKE_USED_MEMBERS") == "1";

    private HashSet<Method>? unused;

    internal static IDisposable Outside()
    {
        var (type, method) = (current, currentMethod);
        (current, currentMethod) = (null, null);
        return new Scope(() => (current, currentMethod) = (type, method));
    }

    internal static bool IsUnused(Method method)
    {
        return active?.unused?.Contains(method) == true;
    }

    // Named nowhere is weaker than unreachable from the entry point: a method only an unused method calls is still kept.
    private static HashSet<Method> Unused(ProgramModelClass model)
    {
        var named = EmittedSources.Bodies(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root))
            .Select(node => node switch
            {
                ProgramModel.Model.Expressions.InvocationExpression call => call.Method,
                ProgramModel.Model.Expressions.MethodReferenceExpression reference => reference.Method,
                ProgramModel.Model.Expressions.FunctionReferenceExpression function => function.Method,
                _ => null,
            })
            .OfType<Method>().Select(method => method.SourceDeclaration ?? method).ToHashSet<Method>(ReferenceEqualityComparer.Instance);
        string[] implicitlyCalled = ["Main", "ToString", "Equals", "GetHashCode", "Drop", "Clone", "Dispose"];

        // The backend writes calls of its own into Standard (a Result's Success and Failure), which no body in the model names.
        return EmittedSources.Types(model).OfType<ConcreteType>().Where(type => type.TypeParametersList.Count > 0 && !type.FullyQualifiedName.StartsWith("Standard.", StringComparison.Ordinal))
            .SelectMany(type => type.MethodsList.Where(method => method.DeclarationNode is not null && !named.Contains(method)
                && method.ImplementedClosing is null && !implicitlyCalled.Contains(method.Name) && !FillsSlot(method, type)))
            .ToHashSet<Method>(ReferenceEqualityComparer.Instance);
    }

    internal static bool HasKnownCopies(TypeParameter parameter)
    {
        if(!SpecializeAll || SlotRoutes.IsValueRouted(parameter))
        {
            return false;
        }

        // Signatures and callers query the same family even when no copy is in scope.
        return TypeParameterReach.Declared(parameter) is { DeclaringMethod: null, DeclaringType: MemberType owner }
            && InstancesOf(owner) is { Count: > 0 } copies && copies.All(Known);
    }

    internal static bool KnowsKey(Method method, IMistType key)
    {
        if(!SpecializeAll || TypeParameterReach.Collect(key) is not { Count: > 0 } parameters)
        {
            return false;
        }

        return parameters.All(parameter => HasKnownCopies(parameter)
            || (ParametersOf(method).Contains(parameter) && !SlotRoutes.IsValueRouted(parameter)
                && InstancesOf(method) is { Count: > 0 } copies && copies.All(arguments => arguments.All(Known))));
    }

    /// <summary>
    /// Whether a method copy belongs in the receiver copy being written. Arguments are planned per method, so every
    /// receiver copy would otherwise get every one of them, including those a bound over the receiver's own parameter refuses.
    /// </summary>
    internal static bool FitsReceiver(Method method, IReadOnlyList<IMistType> arguments)
    {
        if(!SpecializeAll || !IsClosed(arguments))
        {
            return true;
        }

        var owners = new List<TypeParameter>();
        for(MistType? owner = method.DeclaringType; owner is not null; owner = owner.DeclaringType)
        {
            owners.AddRange(((IHasTypeParameters)owner).TypeParametersList);
        }

        var closing = TypeSubstitution.ForParameters(owners, owners.ConvertAll(TypeNameEmitter.Closed)).Extend(Closing(method, arguments));
        return ParametersOf(method).Zip(arguments).All(pair => pair.First.IsPack || pair.First.ConstraintsList.OfType<TypeConstraint>().All(bound =>
            TypeParameterReach.Collect(closing.Apply(bound.ConstraintType, interner: null)).Count > 0
            || ProgramAnalysis.Rules.ConstraintAnalyzer.Admits(pair.Second, bound, closing, new TypeInterner(), FlowGraphs.Shared.Clones)));
    }

    private static bool Known(IMistType argument)
    {
        return !TypeParameterOccurrences.BearsUnknown(argument) && !TypeParameterOccurrences.BearsCapture(argument)
            && !SlotSensitivity.MentionsRouted(argument) && TypeParameterReach.Collect(argument).Count == 0;
    }

    internal static ILookup<Method, IReadOnlyList<IMistType>> ReportCalls(ProgramModelClass model)
    {
        return Calls(model, [.. active!.methods.Keys])
            .ToLookup(call => call.Method.SourceDeclaration ?? call.Method, call => (IReadOnlyList<IMistType>)[.. call.BlockArguments, .. call.Arguments]);
    }

    private static void SeedSourceCopies(ProgramModelClass model, HashSet<MemberType> declarations, HashSet<Method> members)
    {
        var roots = EmittedSources.Bodies(model).Select(root => root.Root).ToList();
        var routed = SlotSensitivity.Closings(model, roots)
            .Where(closing => closing.Arguments.Any(SlotSensitivity.MentionsRouted))
            .Select(closing => closing.Definition is Method method ? method.SourceDeclaration ?? method : closing.Definition)
            .ToHashSet();

        bool canCopy(IHasTypeParameters declaration)
        {
            // The generated clone helper tests and builds the open contract at run time, so it stays one C# generic.
            return !routed.Contains(declaration) && declaration.TypeParametersList.Any(parameter => !SlotRoutes.IsValueRouted(parameter))
                && (declaration as MistType)?.FullyQualifiedName != ProgramModel.WellKnownTypes.IClonable.FullyQualifiedName;
        }

        foreach(var type in EmittedSources.Types(model).OfType<MemberType>().Where(TypeEmitter.ProducesDeclaration))
        {
            if(canCopy(type))
            {
                _ = declarations.Add(type);
            }

            members.UnionWith(type.MethodsList.Where(canCopy));
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            members.UnionWith(block.MethodsList.Where(canCopy));
        }
    }
}