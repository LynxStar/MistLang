using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// The matches found for a name within one unit of lookup -- a scope, or a type together with its
/// bases -- before deciding between them. Collecting first is what lets a genuine conflict be
/// reported instead of resolving to whichever store happened to be probed first.
/// <para>
/// Candidates carry the depth they were found at: 0 for the type itself, 1 for its immediate bases,
/// and so on. Depth decides shadowing, and the two kinds of member shadow differently. A field,
/// property or type name is answered by the nearest of its kind, and a name answered at one depth is
/// not in conflict with another kind's at a greater one. Methods do not shadow by name at all -- they
/// accumulate into one overload set spanning every depth, and only an identical signature resolves to
/// a single declaration, the one <see cref="MergeMethods"/> keeps.
/// </para>
/// </summary>
internal sealed class CandidateSet(bool closesSignatures = false)
{
    private readonly List<Candidate> candidates = [];

    private readonly record struct Candidate(LookupResult Result, int Depth);
    private readonly record struct MethodCandidate(Method Method, int Depth, IReadOnlyList<ConstructedType>? Path);

    private enum CandidateKind
    {
        Type,
        Method,
        Field,
        Property,
        Other,
    }

    public bool IsEmpty => candidates.Count == 0;

    public void Add(LookupResult candidate)
    {
        Add(candidate, depth: 0);
    }

    public void Add(LookupResult candidate, int depth)
    {
        candidates.Add(new Candidate(candidate, depth));
    }

    /// <summary>
    /// Neither a nested type nor a type parameter is instance or static state, so member visibility
    /// does not apply.
    /// </summary>
    public void AddTypeNames(Dictionary<string, IMistType> table, LookupRequest request)
    {
        if(table.TryGetValue(request.Name, out var type))
        {
            Add(new TypeResult(type));
        }
    }

    /// <summary>
    /// Ambiguity is per unit, not global: an inner scope's single answer beats an outer scope's
    /// conflict, because the outer scope is never asked.
    /// </summary>
    public LookupResult Resolve(IMistType? receiver = null, TypeInterner? nativeSlotInterner = null)
    {
        if(candidates.Count == 0)
        {
            return new NotFoundResult();
        }

        var (methods, paths) = MergeMethods(receiver, nativeSlotInterner);
        var survivors = new List<(LookupResult Result, int Depth)>();

        if(methods.Count > 0)
        {
            survivors.Add((new MethodGroupResult(methods, paths), DepthOf(CandidateKind.Method)));
        }

        foreach(var kind in new[] { CandidateKind.Type, CandidateKind.Field, CandidateKind.Property, CandidateKind.Other })
        {
            var nearest = NearestOfKind(kind);
            foreach(var candidate in nearest)
            {
                survivors.Add((candidate, DepthOf(kind)));
            }
        }

        if(survivors.Count == 0)
        {
            return new NotFoundResult();
        }

        var closest = new List<LookupResult>();
        var nearestDepth = survivors.Min(survivor => survivor.Depth);

        foreach(var survivor in survivors.Where(survivor => survivor.Depth == nearestDepth))
        {
            closest.Add(survivor.Result);
        }

        return closest.Count == 1 ? closest[0] : new AmbiguousResult(closest, nearestDepth);
    }

    /// <summary>
    /// Every method candidate as one overload set, and one declaration per signature. WHICH one it
    /// keeps is the language's: a conformer's implementation answers an abstract's slot at any depth.
    /// Among the remaining declarations the nearer one wins, except between two CLASSES where
    /// nothing may hide, so the inherited declaration is
    /// the one that stands and the nearer one, which DeclarationShapeAnalyzer refuses where it is written,
    /// answers nothing. A derived <c>Clone</c> is the exception: every deriving class has its own, returning that class
    /// and copying the actual class, so the nearer one stands, as does the one a struct declares over the one its base derives.
    /// Same name and a different signature is another overload
    /// and both are kept, as is a signature naming a type that did not resolve, which has no identity to coincide with -- dropping
    /// one would answer a call with "no such member" on top of the unresolved type already reported.
    /// </summary>
    private (List<Method> Methods, Dictionary<Method, IReadOnlyList<ConstructedType>>? Paths) MergeMethods(
        IMistType? receiver, TypeInterner? nativeSlotInterner)
    {
        var standing = new Dictionary<(string Signature, int? Closing, string? Alternate), (Method Method, int Depth, IReadOnlyList<ConstructedType>? Path)>();
        var order = new List<(string Signature, int? Closing, string? Alternate)>();
        var signatures = new Dictionary<Method, HashSet<string?>>(ReferenceEqualityComparer.Instance);
        var unresolved = 0;

        var methods = Ordered(CandidateKind.Method).SelectMany(candidate =>
        {
            var group = (MethodGroupResult)candidate.Result;
            return group.Methods.Select(method => new MethodCandidate(method, candidate.Depth, group.Paths?.GetValueOrDefault(method)));
        }).ToList();
        if(nativeSlotInterner is not null && methods.Exists(candidate => candidate.Method.SlotKind != NativeSlotKind.None))
        {
            var slotByFiller = NativeSlotsByFiller(methods, nativeSlotInterner);
            var superseded = slotByFiller.Values.ToHashSet();
            foreach(var candidate in methods)
            {
                superseded.UnionWith(NativeSlotFills.HiddenProjectedMethods(candidate.Method, nativeSlotInterner));
                if(candidate.Method.NativeOverride is not null
                    && NativeSlotFills.OverriddenMethod(candidate.Method, nativeSlotInterner) is { } overridden)
                {
                    _ = superseded.Add(overridden);
                }
            }

            var keptSlots = new HashSet<Method>();
            _ = methods.RemoveAll(candidate => superseded.Contains(candidate.Method)
                || (slotByFiller.TryGetValue(candidate.Method, out var slot) && !keptSlots.Add(slot)));
        }

        var fills = FilledSignatures(receiver, methods);
        var defaults = DefaultOverloadClosings(receiver, methods, fills, keepsRivals: nativeSlotInterner is null);
        var competes = nativeSlotInterner is null && (receiver is null ? null : DefaultSlots.ConcreteReceiver(receiver)) is TypeParameter or AbstractType or ConstructedType { Definition: AbstractType };

        foreach(var candidate in methods)
        {
            var (method, depth, path) = candidate;
            if(fills.Count > 0 && IsAbstractInstance(method)
                && ClosedSignature(candidate, receiver) is { } closed && fills.Contains(closed))
            {
                continue;
            }

            var signature = OverloadSignature.Of(method, TypeSubstitution.Empty, null, exactPassing: nativeSlotInterner is not null)
                ?? $"#{unresolved++}";
            if(methods.Exists(other => (InheritedConditions.SetApart(method, other.Method) || InheritedConditions.ApartFromDefault(method, other.Method))
                && signature == OverloadSignature.Of(other.Method, TypeSubstitution.Empty, null, exactPassing: nativeSlotInterner is not null)))
            {
                signature += string.Join("|", OverloadSignature.Conditions(method, TypeSubstitution.ForPath(receiver as ConstructedType, path, interner: null)));
            }
            else if(method.ConstraintOverloadName is not null)
            {
                signature += string.Join("|", OverloadSignature.Conditions(method));
            }

            (string Signature, int? Closing, string? Alternate) key = (signature, null, null);
            if(defaults is not null && defaults.TryGetValue(candidate, out var origin))
            {
                key.Closing = origin.Index;
                method = method.AtDefaultClosing(origin.Closing);
            }
            else if(closesSignatures && path is { Count: > 0 })
            {
                if(!signatures.TryGetValue(method, out var reached))
                {
                    reached = [];
                    signatures[method] = reached;
                }

                var closedSignature = OverloadSignature.Of(method, TypeSubstitution.ForPath(null, path, null), null);
                if(reached.Add(closedSignature))
                {
                    key.Alternate = reached.Count == 1 ? null : closedSignature ?? $"#{unresolved++}";
                }
                else if(competes && IsConditioned(method))
                {
                    key.Alternate = $"#{unresolved++}";
                }
                else
                {
                    continue;
                }
            }

            if(competes && standing.ContainsKey(key) && order.Where(other => other.Signature == key.Signature).All(other => Competes(standing[other].Method, method)))
            {
                key.Alternate = $"#{unresolved++}";
            }

            if(!standing.TryGetValue(key, out var kept))
            {
                order.Add(key);
                standing[key] = (method, depth, path);
                continue;
            }

            if(depth > kept.Depth && method.DeclaringType is not AbstractType && kept.Method.DeclaringType is not AbstractType
                && !(method.IsDerivedClone && (kept.Method.IsDerivedClone || kept.Method.DeclaringType is StructType)))
            {
                standing[key] = (method, depth, path);
            }
        }

        var merged = new List<Method>(order.Count);
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);
        var seen = new HashSet<Method>(ReferenceEqualityComparer.Instance);

        foreach(var key in order)
        {
            var (method, _, path) = standing[key];
            if(!seen.Add(method))
            {
                method = method.ForConstraintPath();
            }

            merged.Add(method);

            if(path is not null)
            {
                paths[method] = path;
            }
        }

        return (merged, paths.Count == 0 ? null : paths);
    }

    private static Dictionary<Method, Method> NativeSlotsByFiller(List<MethodCandidate> methods, TypeInterner interner)
    {
        var visible = methods.Select(candidate => candidate.Method).ToHashSet();
        return methods.Select(candidate => candidate.Method)
            .Where(method => method.DeclarationNode is not null)
            .Select(method => method.DeclaringType).OfType<ConcreteType>().Distinct()
            .SelectMany(type => NativeSlotFills.Of(type, interner))
            .Where(fill => fill.Filler.Member is Method method && visible.Contains(method))
            .ToDictionary(fill => (Method)fill.Filler.Member, fill => (Method)fill.Slot.Member);
    }

    private static Dictionary<MethodCandidate, (IMistType Closing, int? Index)>? DefaultOverloadClosings(
        IMistType? receiver, List<MethodCandidate> methods, HashSet<string> fills, bool keepsRivals)
    {
        if(receiver is null || !methods.Exists(candidate => IsAbstractInstance(candidate.Method) && candidate.Method.Body is not null)
            || DefaultSlots.ConcreteReceiver(receiver) is not { } concrete || concrete is not (ConcreteType or ConstructedType { Definition: ConcreteType }))
        {
            return null;
        }

        var result = new Dictionary<MethodCandidate, (IMistType Closing, int? Index)>();
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        var closings = new List<IMistType>();
        foreach(var candidate in methods)
        {
            var method = candidate.Method;
            if(!IsAbstractInstance(method) || method.Body is null
                || ClosedSignature(candidate, receiver) is not { } signature || fills.Contains(signature))
            {
                continue;
            }

            var closing = candidate.Path is { Count: > 0 } path && ReferenceEquals(path[^1].Definition, method.DeclaringType)
                ? TypeSubstitution.ForPath(receiver as ConstructedType, path, interner: null).Apply(path[^1], interner: null)
                : method.DeclaringType!;
            _ = signatures.Add(signature);
            var index = closings.FindIndex(other => ContextKeys.Same(other, closing));
            if(index < 0)
            {
                index = closings.Count;
                closings.Add(closing);
            }

            result[candidate] = (closing, index);
        }

        if(closings.Count != 1)
        {
            if(signatures.Count != 1 || !keepsRivals || !result.Keys.Any(candidate => IsConditioned(candidate.Method)))
            {
                return signatures.Count > 1 ? result : null;
            }

            var first = methods.Find(result.ContainsKey);
            if(DefaultSlots.Answering(CloneDerivation.Empty, concrete, first.Method).Count < 2)
            {
                _ = result.Remove(first);
            }

            return result;
        }

        var overloaded = result.Keys.Where(candidate => ConformerOverloads(concrete, candidate.Method, closings[0])
            || AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, candidate.Method, concrete).Count > 0).ToList();
        return overloaded.Count == 0 ? null : overloaded.ToDictionary(candidate => candidate, _ => (closings[0], (int?)null));
    }

    /// <summary>
    /// A class that declares its own overload of a default at the same arity exposes that overload alone under the
    /// name, so a call that selects the default has to say which closing answers it even where only one is left. So does a
    /// call on any type whose own members answer the default's other closings, since the slot alone names all of them.
    /// </summary>
    private static bool ConformerOverloads(IMistType concrete, Method slot, IMistType closing)
    {
        var arity = ValuePack.Expand(slot.ParametersList, TypeSubstitution.ForReceiver(closing as ConstructedType), interner: null).Count;
        var conformer = ConformanceAnalyzer.ReceiverChain(concrete).FirstOrDefault(link =>
            AbstractInheritance.Reached(link.Type.BaseAbstractTypes, interner: null)
                .Any(reached => ContextKeys.Same(link.Substitution.Apply(reached.Type, interner: null), closing)));

        return conformer.Type is ClassType type && type.MethodsList.Exists(member =>
            member.ImplementedClosing is null && member.Name == slot.Name && member.ParametersList.Count == arity);
    }

    private static HashSet<string> FilledSignatures(IMistType? receiver, List<MethodCandidate> methods)
    {
        var fills = new HashSet<string>(StringComparer.Ordinal);
        if(receiver is null || !methods.Exists(candidate => candidate.Method.DeclaringType is ConcreteType))
        {
            return fills;
        }

        var abstracts = methods.Where(candidate => IsAbstractInstance(candidate.Method))
            .Select(candidate => ClosedSignature(candidate, receiver)).ToHashSet();
        if(abstracts.Count == 0)
        {
            return fills;
        }

        var concrete = DefaultSlots.ConcreteReceiver(receiver);
        foreach(var candidate in methods)
        {
            if(candidate.Method.DeclaringType is ConcreteType && ClosedSignature(candidate, receiver) is { } signature
                && abstracts.Contains(signature) && !fills.Contains(signature) && ConformanceAnswers.FillsSlot(CloneDerivation.Empty, concrete, candidate.Method))
            {
                _ = fills.Add(signature);
            }
        }

        return fills;
    }

    private static bool Competes(Method standing, Method candidate)
    {
        return IsAbstractInstance(standing) && IsAbstractInstance(candidate) && (IsConditioned(standing) || IsConditioned(candidate))
            && !ReferenceEquals(standing.DeclaringType, candidate.DeclaringType)
            && !OverloadResolution.Related(standing.DeclaringType, candidate.DeclaringType);
    }

    private static bool IsConditioned(Method method)
    {
        return OverloadSignature.Conditions(method).Any();
    }

    private static bool IsAbstractInstance(Method method)
    {
        return method is { DeclaringType: AbstractType, Modifiers.IsStatic: false };
    }

    private static string? ClosedSignature(MethodCandidate candidate, IMistType? receiver)
    {
        var substitution = TypeSubstitution.ForPath(receiver as ConstructedType, candidate.Path, interner: null);
        return OverloadSignature.Of(candidate.Method, substitution, interner: null);
    }

    private List<LookupResult> NearestOfKind(CandidateKind kind)
    {
        var nearestDepth = int.MaxValue;
        foreach(var candidate in candidates)
        {
            if(KindOf(candidate.Result) == kind && candidate.Depth < nearestDepth)
            {
                nearestDepth = candidate.Depth;
            }
        }

        var nearest = new List<LookupResult>();
        foreach(var candidate in candidates)
        {
            if(KindOf(candidate.Result) == kind && candidate.Depth == nearestDepth)
            {
                nearest.Add(candidate.Result);
            }
        }

        return nearest;
    }

    private int DepthOf(CandidateKind kind)
    {
        var nearest = int.MaxValue;

        foreach(var candidate in candidates.Where(candidate => KindOf(candidate.Result) == kind))
        {
            nearest = Math.Min(nearest, candidate.Depth);
        }

        return nearest;
    }

    private List<Candidate> Ordered(CandidateKind kind)
    {
        var ofKind = new List<Candidate>();
        foreach(var candidate in candidates)
        {
            if(KindOf(candidate.Result) == kind)
            {
                ofKind.Add(candidate);
            }
        }

        ofKind.Sort((left, right) => left.Depth.CompareTo(right.Depth));
        return ofKind;
    }

    private static CandidateKind KindOf(LookupResult result)
    {
        return result switch
        {
            TypeResult => CandidateKind.Type,
            MethodGroupResult => CandidateKind.Method,
            FieldResult => CandidateKind.Field,
            PropertyResult => CandidateKind.Property,
            _ => CandidateKind.Other,
        };
    }

}