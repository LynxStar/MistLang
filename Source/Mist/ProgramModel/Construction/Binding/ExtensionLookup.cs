using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// VISIBILITY IS A PROPERTY OF THE CALL SITE, not of the program. A block is reachable only from a
/// file that is in its namespace or imports it, so the same receiver answers differently in two
/// files and the scope chain of the USE is what decides.
/// </summary>
internal static class ExtensionLookup
{
    public static LookupResult Find(
        IMistType receiver,
        string memberName,
        MemberVisibility visibility,
        Scope callSite,
        bool allowProperties,
        ProgramModelClass programModel)
    {
        if(receiver is ErrorType or NotProjectedType)
        {
            return new NotFoundResult();
        }

        var applicable = new List<ExtensionBlock>();
        var closures = new Dictionary<ExtensionBlock, IReadOnlyList<IMistType>>();

        foreach(var namespaceName in VisibleNamespaces(callSite))
        {
            if(!programModel.Namespaces.TryGetValue(namespaceName, out var ns))
            {
                continue;
            }

            foreach(var (blockReceiver, blocks) in ns.Extensions)
            {
                foreach(var block in blocks)
                {
                    // Per BLOCK rather than per receiver key, because a generic block's own
                    // parameters are what its receiver has to be read against and two blocks filed
                    // under one key need not agree on them.
                    if(!Accepts(blockReceiver, receiver, block, visibility, programModel.TypeInterner))
                    {
                        continue;
                    }

                    // NAME FIRST, RANK SECOND. Ranking the blocks and then looking for the member
                    // inside the winners loses every universal member the moment a concrete block
                    // exists for the same receiver: the concrete one is more specific, wins the
                    // tier, and declares none of the names the universal one does.
                    if(Declares(block, memberName, visibility))
                    {
                        applicable.Add(block);

                        if(Closed(blockReceiver, receiver, block, visibility, programModel.TypeInterner) is { } arguments)
                        {
                            closures[block] = arguments;
                        }
                    }
                }
            }
        }

        if(applicable.Count == 0)
        {
            return new NotFoundResult();
        }

        var winners = MostSpecific(applicable, programModel.TypeInterner);
        var methods = methodsOf(winners);

        if(methods.Count > 0)
        {
            var enclosing = EnclosingNamespaces(callSite);
            var beaten = methodsOf(applicable.Except(winners));
            var lessSpecific = beaten.Count == 0
                ? beaten
                : WithoutOutranked([.. methods, .. beaten], enclosing, programModel.TypeInterner).FindAll(beaten.Contains);

            return new MethodGroupResult(WithoutOutranked(methods, enclosing, programModel.TypeInterner), LessSpecific: lessSpecific);
        }

        // Answered only where the caller can RECLASSIFY the access into a call to the carrier's
        // getter. A caller that cannot -- a conditional access, whose short-circuit has no lowering
        // here -- gets a miss instead, so the site reports unresolved rather than being typed from a
        // member no emitted call reaches.
        if(allowProperties)
        {
            var properties = new List<ExtensionPropertyResult>();

            foreach(var block in winners)
            {
                foreach(var property in block.PropertiesList)
                {
                    if(property.Name == memberName && Permits(visibility, property.Modifiers.IsStatic))
                    {
                        var closing = closures.TryGetValue(block, out var arguments)
                            ? TypeSubstitution.ForParameters(block.TypeParametersList, arguments)
                            : null;
                        properties.Add(new ExtensionPropertyResult(property, block, closing));
                    }
                }
            }

            var tied = properties.FindAll(property => !properties.Exists(other => Beats(other, property, programModel.TypeInterner)));

            if(tied is [var chosen, .. var others])
            {
                return EnclosingNamespaces(callSite).Contains(chosen.Block.NamespaceName)
                    || others.TrueForAll(other => other.Block.NamespaceName == chosen.Block.NamespaceName || !CloseAlike(chosen, other, programModel.TypeInterner))
                        ? chosen
                        : new AmbiguousResult(tied, Depth: 0);
            }
        }

        return new NotFoundResult();

        List<Method> methodsOf(IEnumerable<ExtensionBlock> blocks)
        {
            return [.. blocks.SelectMany(block => block.MethodsList
                .Where(method => method.Name == memberName && Permits(visibility, method.Modifiers.IsStatic))
                .Select(method => closures.TryGetValue(block, out var arguments)
                    ? ExtensionSpecialization.Close(method, block, arguments, programModel.TypeInterner)
                    : method))];
        }
    }

    private static List<Method> WithoutOutranked(List<Method> methods, HashSet<string> enclosing, TypeInterner interner)
    {
        bool outranks(Method other, Method method)
        {
            var closer = encloses(other, method);
            return (closer || ExtensionRanking.Beats(other, method, interner))
                && (ExtensionRanking.SameSignature(other, method, interner)
                    || (closer && other is { ConstraintOverloadName: null, EnclosingConditions.Count: 0 } && ExtensionRanking.SameParameters(other, method, interner)));
        }

        bool encloses(Method other, Method method)
        {
            return ExtensionRanking.InDifferentNamespaces(other, method) && enclosing.Contains(other.ReceiverBlock!.NamespaceName)
                && methods.IndexOf(other) < methods.IndexOf(method) && !ExtensionRanking.Beats(method, other, interner);
        }

        return methods.FindAll(method => !methods.Exists(other => outranks(other, method)));
    }

    private static bool Beats(ExtensionPropertyResult candidate, ExtensionPropertyResult incumbent, TypeInterner interner)
    {
        return ExtensionRanking.Beats(
            candidate.Block, candidate.BlockClosing ?? TypeSubstitution.Empty,
            incumbent.Block, incumbent.BlockClosing ?? TypeSubstitution.Empty, interner);
    }

    private static bool CloseAlike(ExtensionPropertyResult left, ExtensionPropertyResult right, TypeInterner interner)
    {
        return ExtensionRanking.CloseAlike(
            left.Block, left.BlockClosing ?? TypeSubstitution.Empty,
            right.Block, right.BlockClosing ?? TypeSubstitution.Empty, interner);
    }

    public static IReadOnlyList<string> NamespacesOffering(
        IMistType receiver, string methodName, MemberVisibility visibility, ProgramModelClass programModel)
    {
        var offering = new SortedSet<string>(StringComparer.Ordinal);

        foreach(var (namespaceName, ns) in programModel.Namespaces)
        {
            foreach(var (blockReceiver, blocks) in ns.Extensions)
            {
                foreach(var block in blocks)
                {
                    if(Accepts(blockReceiver, receiver, block, visibility, programModel.TypeInterner)
                        && block.MethodsList.Exists(method => method.Name == methodName && Permits(visibility, method.Modifiers.IsStatic)))
                    {
                        _ = offering.Add(namespaceName);
                    }
                }
            }
        }

        return [.. offering];
    }

    public static MethodGroupResult FindUniversalToString(Scope callSite, ProgramModelClass programModel)
    {
        var methods = new List<Method>();

        foreach(var namespaceName in VisibleNamespaces(callSite))
        {
            if(!programModel.Namespaces.TryGetValue(namespaceName, out var ns))
            {
                continue;
            }

            foreach(var (blockReceiver, blocks) in ns.Extensions)
            {
                if(blockReceiver is not UnknownType)
                {
                    continue;
                }

                foreach(var block in blocks)
                {
                    if(block.TypeParametersList.Count == 0)
                    {
                        methods.AddRange(block.MethodsList.Where(IsParameterlessToString));
                    }
                }
            }
        }

        return new MethodGroupResult(WithoutOutranked(methods, EnclosingNamespaces(callSite), programModel.TypeInterner));
    }

    internal static bool IsParameterlessToString(Method method)
    {
        return method is { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0 };
    }

    /// <summary>
    /// The namespaces a use site can see: every namespace it is written inside, everything its file
    /// or its project imports, and the global one. Walked outward from the use rather than read off
    /// the enclosing type, so a block declared beside a caller is reachable without an import.
    /// </summary>
    internal static HashSet<string> VisibleNamespaces(Scope callSite)
    {
        var visible = EnclosingNamespaces(callSite);

        for(var scope = callSite; scope is not null; scope = scope.Parent)
        {
            if(scope is ImportingScope importing)
            {
                foreach(var import in importing.Imports)
                {
                    _ = visible.Add(import);
                }
            }
        }

        return visible;
    }

    internal static HashSet<string> EnclosingNamespaces(Scope callSite)
    {
        var enclosing = new HashSet<string>(StringComparer.Ordinal) { "" };

        for(var scope = callSite; scope is not null; scope = scope.Parent)
        {
            if(scope is NamespaceScope namespaceScope)
            {
                _ = enclosing.Add(namespaceScope.NamespaceName);
            }
        }

        return enclosing;
    }

    /// <summary>
    /// <c>unknown</c> accepts everything, which is what makes a universal extension universal, and
    /// is also why it must lose every ranking it takes part in.
    /// </summary>
    private static bool Accepts(
        IMistType blockReceiver, IMistType receiver, ExtensionBlock block, MemberVisibility visibility, TypeInterner interner)
    {
        return blockReceiver is UnknownType
            || Fits(receiver, blockReceiver)
            || Closed(blockReceiver, receiver, block, visibility, interner) is not null
            || (UnsizedArray.Of(receiver, interner) is { } unsized && Accepts(blockReceiver, unsized, block, visibility, interner));
    }

    private static bool Fits(IMistType receiver, IMistType declared)
    {
        return ConversionRelation.IsIdentity(receiver, declared) || ConversionRelation.IsWithinAsItself(receiver, declared);
    }

    /// <summary>
    /// The type arguments that make a GENERIC block's receiver the actual one, or null where it has
    /// none or they cannot be read off. Only the receiver can say what they are: an extension's own
    /// arguments are bound after the member is found, so they cannot help.
    /// </summary>
    private static IReadOnlyList<IMistType>? Closed(
        IMistType blockReceiver, IMistType receiver, ExtensionBlock block, MemberVisibility visibility, TypeInterner interner)
    {
        if(block.TypeParametersList.Count == 0)
        {
            return null;
        }

        // AGAINST THE SUPERTYPES TOO, not the receiver alone. `Count()` is declared for
        // IEnumerable<TSource> and called on an int[], so what unifies is not the receiver but the
        // interface it reaches -- which is also where TSource is found.
        foreach(var candidate in Reachable(receiver, interner))
        {
            if(TypeArgumentInference.Unify(blockReceiver, candidate, block.TypeParametersList, interner.Emitted) is { } closed
                && TypeSubstitution.ForParameters(block.TypeParametersList, closed) is var closing
                && closing.Apply(blockReceiver, interner) is var taken
                && (taken is not ITupleType || (Fits(candidate, taken) && ExtensionRanking.Admits(block, closing, interner, CloneDerivation.Empty)))
                && !HoldsStructsAsAbstract(candidate, taken)
                && (visibility == MemberVisibility.StaticOnly || !ReceiverVariance.Refuses(candidate, taken)))
            {
                return closed;
            }
        }

        return UnsizedArray.Of(receiver, interner) is { } unsized ? Closed(blockReceiver, unsized, block, visibility, interner) : null;
    }

    /// <summary>
    /// Inference reads a type argument through its bases, but the elements of a <c>B[]</c> are no <c>IShape[]</c>'s when
    /// <c>B</c> is a struct: covariance covers reference types only.
    /// </summary>
    private static bool HoldsStructsAsAbstract(IMistType receiver, IMistType closed)
    {
        return closed is ConstructedType taken && TypeArgumentInference.Construction(receiver, taken.Definition) is { } given
            && given.TypeArguments.Zip(taken.TypeArguments).Any(pair =>
                (IsStruct(pair.First) && IsAbstract(pair.Second)) || HoldsStructsAsAbstract(pair.First, pair.Second));
    }

    private static bool IsStruct(IMistType type)
    {
        return ConversionRelation.Unrefined(type) is StructType or ConstructedType { Definition: StructType };
    }

    private static bool IsAbstract(IMistType type)
    {
        return ConversionRelation.Unrefined(type) is AbstractType or ConstructedType { Definition: AbstractType };
    }

    /// <summary>
    /// The receiver and everything it IS, with its own type arguments carried down in place of the
    /// parameters each base is declared over.
    /// </summary>
    private static List<IMistType> Reachable(IMistType receiver, TypeInterner interner)
    {
        var found = new List<IMistType>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<IMistType>();
        pending.Enqueue(receiver);

        while(pending.Count > 0)
        {
            var current = pending.Dequeue();

            if(!seen.Add(current.FullyQualifiedName))
            {
                continue;
            }

            found.Add(current);

            var constructed = current as ConstructedType;
            var substitution = TypeSubstitution.ForReceiver(constructed);

            if((constructed?.Definition ?? current) is not MemberType member)
            {
                continue;
            }

            foreach(var baseType in member.BaseAbstractTypes)
            {
                pending.Enqueue(substitution.Apply(baseType, interner));
            }

            if(member is ConcreteType { BaseType: { } concreteBase })
            {
                pending.Enqueue(substitution.Apply(concreteBase, interner));
            }
        }

        return found;
    }

    private static bool Permits(MemberVisibility visibility, bool isStatic)
    {
        return visibility switch
        {
            MemberVisibility.InstanceAndStatic => true,
            MemberVisibility.StaticOnly => isStatic,
            MemberVisibility.InstanceOnly => !isStatic,
            _ => false,
        };
    }

    private static bool Declares(ExtensionBlock block, string memberName, MemberVisibility visibility)
    {
        foreach(var method in block.MethodsList)
        {
            if(method.Name == memberName && Permits(visibility, method.Modifiers.IsStatic))
            {
                return true;
            }
        }

        foreach(var property in block.PropertiesList)
        {
            if(property.Name == memberName && Permits(visibility, property.Modifiers.IsStatic))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The blocks no other block beats, pairwise. A block loses when another's receiver is strictly
    /// contained in its own -- <c>Dog</c> beats <c>Animal</c>, and anything beats <c>unknown</c>.
    /// <para>
    /// Pairwise rather than a two-tier concrete-versus-universal split, because the split gets a
    /// base and a derived receiver wrong in a way that does not report: both survive, the binder
    /// records one overload and C# resolves the other, and the disagreement only surfaces if their
    /// return types differ.
    /// </para>
    /// </summary>
    private static List<ExtensionBlock> MostSpecific(List<ExtensionBlock> blocks, TypeInterner interner)
    {
        var winners = new List<ExtensionBlock>();

        foreach(var block in blocks)
        {
            var beaten = false;

            foreach(var other in blocks)
            {
                if(!ReferenceEquals(block, other) && Beats(other, block, interner))
                {
                    beaten = true;
                    break;
                }
            }

            if(!beaten)
            {
                winners.Add(block);
            }
        }

        return winners;
    }

    private static bool Beats(ExtensionBlock candidate, ExtensionBlock incumbent, TypeInterner interner)
    {
        if(candidate.ResolvedReceiverType is not { } mine || incumbent.ResolvedReceiverType is not { } theirs)
        {
            return false;
        }

        if(mine is UnknownType)
        {
            return false;
        }

        if(theirs is UnknownType)
        {
            return true;
        }

        return IsNarrower(mine, theirs, interner) && !IsNarrower(theirs, mine, interner);
    }

    private static bool IsNarrower(IMistType from, IMistType to, TypeInterner interner)
    {
        return ConversionRelation.IsNarrower(from, to)
            || (UnsizedArray.Of(from, interner) is { } unsized && ConversionRelation.IsNarrower(unsized, to));
    }
}