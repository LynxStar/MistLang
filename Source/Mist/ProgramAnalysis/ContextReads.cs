using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis;

internal sealed record ContextCapture(Expression At, string Closure, string Lender, ThisTier Tier, ContextRead Read);

/// <summary>
/// The one answer to what each member reads from context, and the one place that answer becomes a call's implicit Lease
/// argument (ownership-v3 Requirement 20). A call of a reading member passes the value in force there as a Lease of the
/// tier its reads need: the installation of the innermost <c>with</c> of the calling member's own body, or the lease that
/// member holds from its own caller, its clause binding or, for a member with no clause, a lender standing for it. Every rule
/// that reads a call's arguments reads these through <see cref="CallArguments.WithContext"/> and knows nothing of context.
/// The walk is <see cref="ContextCalls"/>', so a call is every operation it records, and dispatch reaches every member it
/// answers a slot with, of any type, because a reader need not be owned to read an owned value. A held lease lasts its
/// member's whole call, so a task holding one is awaited inside that call or refused, and the lowering need not complete it.
/// </summary>
internal sealed partial class ContextReads
{
    private static readonly CloneDerivation NoClones = new([]);

    public static readonly ContextReads Empty = new(new Dictionary<object, List<ContextRead>>(ReferenceEqualityComparer.Instance), NoClones);

    private readonly Dictionary<object, List<ContextRead>> reads;
    private readonly Dictionary<object, List<CallArgument>> arguments = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, ContextCapture> captures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(object Member, IMistType Key), LocalVariable> heldBy = [];
    private readonly HashSet<LocalVariable> held = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, ContextRead> implicitArguments = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, ContextRead> installedThrough = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, WithBlockStatement> released = new(ReferenceEqualityComparer.Instance);
    private readonly CloneDerivation clones;

    private ContextReads(Dictionary<object, List<ContextRead>> reads, CloneDerivation clones)
    {
        this.reads = reads;
        this.clones = clones;
    }

    public static ContextReads Of(ProgramModelClass model)
    {
        var program = new AnalysisScope([.. SourceTypes.Of(model)], [.. SourceBodies.Of(model)], [.. SourceTypes.ExtensionsOf(model)], []);
        var members = program.Types.OfType<MemberType>().SelectMany(type => type.EnumerateDelegates()).Concat(program.Extensions.SelectMany(block => block.MethodsList))
            .Concat(program.Bodies.SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root).OfType<LocalFunctionStatement>().Select(function => function.Function)));
        return members.Any(method => method.ContextBindingsList.Exists(binding => Lendable(binding.ContextType, model.Clones)))
            ? Of(program, model.TypeInterner, model.Clones)
            : new ContextReads(new Dictionary<object, List<ContextRead>>(ReferenceEqualityComparer.Instance), model.Clones);
    }

    [field: ThreadStatic]
    public static ContextReads? Provisional { get; private set; }

    /// <summary>
    /// A clause binding's tier is read from its uses, and a use may be a <c>with</c> whose own reads need <c>borrowed</c> or a call
    /// whose <c>this</c> an installation inside it raises, both of which this answer decides. So the answer is repeated, each round's
    /// uses seeing the last round's leases as <see cref="Provisional"/>, until no tier rises; a tier once raised is kept, so the
    /// rounds end.
    /// </summary>
    public static ContextReads Of(AnalysisScope program, TypeInterner interner, CloneDerivation clones)
    {
        var outer = Provisional;
        try
        {
            ContextReads? answer = null;
            while(true)
            {
                var next = Once(program, interner, clones, answer);
                if(answer is not null && next.SameTiers(answer))
                {
                    return next;
                }

                Provisional = answer = next;
            }
        }
        finally
        {
            Provisional = outer;
        }
    }

    private bool SameTiers(ContextReads other)
    {
        return reads.Count == other.reads.Count && reads.All(pair => other.reads.TryGetValue(pair.Key, out var known) && known.Count == pair.Value.Count
            && pair.Value.All(read => known.Exists(prior => ContextKeys.Same(prior.Key, read.Key) && prior.Tier == read.Tier)));
    }

    private static ContextReads Once(AnalysisScope program, TypeInterner interner, CloneDerivation clones, ContextReads? prior)
    {
        var calls = new ContextCalls(program, interner);
        var bindings = new HashSet<LocalVariable>(program.Bodies.SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).OfType<WithBlockStatement>()
            .Select(scope => scope.Binding).OfType<LocalVariable>(), ReferenceEqualityComparer.Instance);
        var facts = new Dictionary<object, (List<ContextRead> Clauses, List<ReadSite> Sites)>(ReferenceEqualityComparer.Instance);
        var tiers = new ThisTiers();
        (List<ContextRead> Clauses, List<ReadSite> Sites) factsOf(object member)
        {
            if(!facts.TryGetValue(member, out var known))
            {
                facts[member] = known = ([.. ClauseReads(member, clones, tiers, prior)], []);
            }

            return known;
        }

        foreach(var site in calls.Sites)
        {
            if((site.Closure ?? site.Within ?? site.Home) is { } owner)
            {
                factsOf(owner).Sites.Add(new ReadSite(site.Callee, InForce(site, bindings)) { IsValue = site.About is FunctionReferenceExpression, Closing = site.Keys });
            }
        }

        foreach(var (slot, filler) in calls.Dispatch())
        {
            factsOf(slot).Sites.Add(new ReadSite(filler, []));
        }

        var solved = Solve(facts.ToDictionary(pair => pair.Key, pair => new ReadFacts(pair.Value.Clauses, pair.Value.Sites), ReferenceEqualityComparer.Instance),
            callee => [.. ClauseReads(callee, clones, tiers, prior)]);
        var answer = new ContextReads(solved, clones);
        answer.Lend(calls, bindings);
        return answer;
    }

    public IReadOnlyList<ContextRead> ReadsOf(object callable)
    {
        var declared = ContextCalls.DeclarationOf(callable);
        return reads.TryGetValue(declared, out var known) ? known : [.. ClauseReads(declared, clones, tiers: null, prior: null)];
    }

    public IReadOnlyList<CallArgument> ArgumentsOf(object node)
    {
        return arguments.TryGetValue(node, out var found) ? found : [];
    }

    public ContextCapture? CaptureAt(object node)
    {
        return captures.GetValueOrDefault(node);
    }

    public bool HoldsForItsCall(Expression argument)
    {
        return implicitArguments.ContainsKey(argument) && argument is LocalReferenceExpression { Local: var local } && held.Contains(local);
    }

    public WithBlockStatement? ReleasedAt(Block body)
    {
        return released.GetValueOrDefault(body);
    }

    public ContextRead? InstalledThrough(object member)
    {
        return installedThrough.GetValueOrDefault(ContextCalls.DeclarationOf(member));
    }

    public ContextRead? ReadOf(Expression? argument)
    {
        return argument is not null && implicitArguments.TryGetValue(argument, out var read) ? read : null;
    }

    public IEnumerable<ContextRead> OwnedReadsOf(object callable)
    {
        return ReadsOf(callable).Where(read => OwnedTypes.IsOwnedValue(read.Key, clones));
    }

    public IEnumerable<ContextRead> OwnedReadsAt(Expression call, object callable)
    {
        var closing = call is InvocationExpression invocation ? invocation.ContextTypes : [];
        return Closed(ReadsOf(callable), ContextCalls.DeclarationOf(callable), closing).Where(read => OwnedTypes.IsOwnedValue(read.Key, clones));
    }

    private static IReadOnlyList<(IMistType Key, ReadScope Scope)> InForce(ContextSite site, HashSet<LocalVariable> bindings)
    {
        var inForce = new List<(IMistType, ReadScope)>();
        for(var entry = site.Held; entry is not null; entry = entry.Outer)
        {
            if(Own(site, entry))
            {
                inForce.Add((entry.Key, entry.Scope is not { } scope ? ReadScope.Held : Relays(scope, bindings) ? ReadScope.Relayed : ReadScope.Installed));
            }
        }

        return inForce;
    }

    private static bool Own(ContextSite site, ContextHeld entry)
    {
        return ReferenceEquals(entry.Owner, site.Within) && (site.Closure is null ? entry.Closure is null : ReferenceEquals(entry.Closure, site.Closure) && entry.Scope is not null);
    }

    private static bool Relays(WithBlockStatement scope, HashSet<LocalVariable> bindings)
    {
        return scope.Binding is null && OwnershipAnalyzer.Unwrapped(scope.Value) is LocalReferenceExpression { Local: { IsContextBound: true } local } && !bindings.Contains(local);
    }

    private static IEnumerable<ContextRead> ClauseReads(object member, CloneDerivation clones, ThisTiers? tiers, ContextReads? prior)
    {
        if(member is not Method method)
        {
            yield break;
        }

        var declared = method.SourceDeclaration ?? method;
        foreach(var binding in declared.ContextBindingsList.Where(binding => Lendable(binding.ContextType, clones)))
        {
            var local = ClauseLocal(declared, binding);
            var raised = prior?.reads.GetValueOrDefault(declared)?.Exists(read => ContextKeys.Same(read.Key, binding.ContextType) && read.Tier == ThisTier.Borrowed) == true;
            yield return new ContextRead(binding.ContextType, raised || (local is not null && Changes(declared.Body, local, tiers ?? new ThisTiers())) ? ThisTier.Borrowed : ThisTier.Frozen, NameOf(declared));
        }
    }

    private static bool Lendable(IMistType key, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(key, clones) || ContextKeys.IsOpen(key);
    }

    public static string NameOf(Method method)
    {
        return method is Constructor ? $"the constructor of {TypeDisplay.Mist(method.DeclaringType!)}" : method.Name;
    }

    private static LocalVariable? ClauseLocal(Method method, ContextBinding binding)
    {
        if(method.Body is null)
        {
            return null;
        }

        var nodes = BodyWalker.DescendantsAndSelf(method.Body).ToList();
        var withs = nodes.OfType<WithBlockStatement>().Select(scope => scope.Binding).OfType<LocalVariable>().ToHashSet(ReferenceEqualityComparer.Instance);
        return nodes.OfType<LocalReferenceExpression>().Select(reference => reference.Local)
            .FirstOrDefault(local => local.IsContextBound && local.Name == binding.Identifier && !withs.Contains(local));
    }
}