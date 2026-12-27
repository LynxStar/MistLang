using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Chooses which overload a call or an index selects: filter by arity, keep the candidates every
/// argument can reach, then take the best of those. Reporting a failed choice belongs to
/// <see cref="OverloadFailure"/>.
/// <para>
/// <see cref="ConversionRelation"/> is partial and documents the obligation that comes with it: it may
/// narrow and rank, never refuse. That bars selection from reading an eliminated candidate as proof
/// the call is wrong, but it does not extend to choosing one regardless: with every candidate
/// eliminated there is nothing to choose ON, so the answer is
/// <see cref="OverloadChoice{T}.Unresolvable"/> and the caller reports it. The two refusals built on
/// the relation, that and <see cref="ProgramModelDiagnostics.AmbiguousOverload"/>, are safe for the
/// reasons recorded on each.
/// </para>
/// <para>
/// A single closed candidate is returned without consulting the relation to select it. There is
/// nothing to select between, so applicability could only serve to refuse, and whether an argument
/// suits the one candidate able to take it is a type check rather than a selection.
/// </para>
/// <para>
/// A generic candidate is closed before any of that. Closing precedes selection because an open
/// parameter has no conversion into it, so a candidate left open would be eliminated for being generic
/// rather than for being wrong.
/// </para>
/// </summary>
internal static partial class OverloadResolution
{
    /// <param name="typeArguments">
    /// Null means infer. Empty is not the same: it admits only non-generic candidates.
    /// </param>
    /// <param name="erasesLengths">
    /// False for a caller that leaves an unresolved choice to C#, which reads every sized array without its length.
    /// </param>
    /// <param name="retypesArrays">
    /// Whether an array literal may take its element type from the parameter, for a caller no candidate answered without that.
    /// </param>
    /// <param name="judgesLone">
    /// True for a caller that binds nothing to the answer, so that no later check sees whether the arguments suit a lone candidate.
    /// </param>
    public static OverloadChoice<T> Select<T>(
        IReadOnlyList<T> candidates,
        IReadOnlyList<Expression> arguments,
        ConstructedType? receiver,
        IReadOnlyList<IMistType>? typeArguments,
        TypeInterner interner,
        IReadOnlyList<bool>? argumentIsRef = null,
        IReadOnlyDictionary<T, IReadOnlyList<ConstructedType>>? paths = null,
        ILambdaTrials? lambdas = null,
        IContextualExpressionTrials? contextual = null,
        Func<IMistType, IMistType>? constructTask = null,
        Func<IOverload, IReadOnlyList<IMistType>?>? statedFor = null,
        ISlotInference? slots = null,
        IMistType? sourceReceiver = null,
        bool erasesLengths = true,
        bool retypesArrays = false,
        bool judgesLone = false,
        IReadOnlyList<TypeParameter>? callerConditions = null,
        bool readsEnums = false)
        where T : class, IOverload
    {
        var receiverSubstitution = TypeSubstitution.ForReceiver(receiver);

        TypeSubstitution substitutionFor(T candidate)
        {
            var substitution = paths is { } reached && reached.TryGetValue(candidate, out var path)
                ? TypeSubstitution.ForPath(receiver, path, interner)
                : receiverSubstitution;
            return substitution.WithAssociatedTypes(sourceReceiver, candidate, interner);
        }

        var byArity = new List<T>();
        foreach(var candidate in candidates)
        {
            var parameters = ValuePack.FlattenedSlot(candidate.ParametersList) is null
                ? candidate.ParametersList
                : ValuePack.Expand(candidate.ParametersList, substitutionFor(candidate), interner);

            if(ValuePack.AcceptsCount(parameters, arguments.Count))
            {
                byArity.Add(candidate);
            }
        }

        if(byArity.Count == 0)
        {
            return new OverloadChoice<T> { Selected = null, NoArityMatch = true };
        }

        if(typeArguments is not null)
        {
            var byTypeArity = byArity.FindAll(
                candidate => candidate.TypeParametersList.Count == (statedFor?.Invoke(candidate) ?? typeArguments).Count);

            if(byTypeArity.Count == 0)
            {
                // byArity, not every candidate: one that cannot take this many arguments has no
                // type parameter count worth offering the user.
                return new OverloadChoice<T> { Selected = null, TypeArgumentMismatch = byArity };
            }

            byArity = byTypeArity;
        }

        var closed = new List<Applicant<T>>();
        var open = new List<T>();
        TypeArgumentConflict? openConflict = null;

        foreach(var candidate in byArity)
        {
            var substitution = Close(
                candidate, arguments, substitutionFor(candidate), statedFor?.Invoke(candidate) ?? typeArguments, interner, lambdas, constructTask, slots, out var conflict);

            if(substitution is null)
            {
                openConflict = open.Count == 0 ? conflict : openConflict;
                open.Add(candidate);
            }
            else
            {
                closed.Add(new Applicant<T>(
                    candidate, substitution, FormOf(candidate, substitution, arguments, interner, retypesArrays),
                    StatedTypeArity: typeArguments?.Count, RetypesArrays: retypesArrays));
            }
        }

        var inapplicable = closed.Where(candidate => candidate.Method is Method method
            && BreaksOverload(method, candidate.Substitution, closed.Select(rival => ((IOverload)rival.Method, rival.Substitution)), interner, callerConditions)).ToList();
        if(inapplicable.Count > 0)
        {
            closed = [.. closed.Except(inapplicable)];
            if(closed.Count == 0)
            {
                return new OverloadChoice<T>
                {
                    Selected = null,
                    Unresolvable = [.. Methods(inapplicable).DistinctBy(method => method is Method slot ? Declared(slot) : (IOverload)method)],
                    RefusedEnum = inapplicable.Select(candidate => RefusedEnum((candidate.Method as Method)!, candidate.Substitution, interner)).FirstOrDefault(refusal => refusal is not null),
                };
            }
        }

        closed = WithoutDeferred(closed, arguments, interner, candidate => IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas, contextual, constructTask));
        closed = WithoutRefusedRivals(WithoutHidden(closed, interner), interner);

        if(closed.Count == 0)
        {
            return new OverloadChoice<T> { Selected = null, Uninferred = open, UninferredConflict = openConflict, RefusedEnum = refusedGroup() };
        }

        if(closed.Count == 1 && !judgesLone)
        {
            return Winner(closed[0]);
        }

        var applicable = closed.FindAll(candidate => IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas, contextual, constructTask));

        if(erasesLengths && arguments.Any(argument => HasLength(argument.Type, interner)))
        {
            closed = closed.ConvertAll(candidate => applicable.Contains(candidate) || DropsKeptLength(candidate, applicable, arguments, interner)
                ? candidate
                : ErasingLengths(candidate, arguments, interner));
            applicable = closed.FindAll(candidate => applicable.Contains(candidate)
                || (candidate.ErasesLengths && IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas, contextual, constructTask)));
        }

        if(applicable.Count == 0 && readsEnums && arguments.Any(argument => EnumNumber(argument.Type, interner) is not null))
        {
            applicable = closed.ConvertAll(candidate => candidate with { ReadsEnums = true })
                .FindAll(candidate => IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas, contextual, constructTask));
        }

        if(applicable.Count == 0)
        {
            // A lambda that binds under none of the candidates the other arguments admit is broken in
            // itself rather than evidence against one of them, so where those arguments leave exactly
            // one, it is chosen and binding the lambda against it reports what is wrong with the body.
            return (lambdas is not null || contextual is not null)
                && closed.FindAll(candidate => IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas: null, contextual: null, constructTask: null)) is [var only]
                    ? Winner(only)
                    : new OverloadChoice<T>
                    {
                        Selected = null,
                        Unresolvable = Methods(closed),
                        RefusedEnum = refusedGroup(),
                        FailedEarlier = contextual is not null && closed.Exists(
                            candidate => IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas, contextual.AdmittingPriorFailures, constructTask)),
                    };
        }

        applicable = ExtensionRanking.MostSpecific(applicable, candidate => candidate.Method as Method, interner);

        if(applicable.Count == 1)
        {
            return Winner(applicable[0]);
        }

        var maximal = Maximal(applicable, arguments, interner, lambdas);

        if(ExtensionRanking.HasRival(Methods(maximal), interner)
            && maximal.FindAll(candidate => candidate.Method is not Method method || AdmitsConstraints(method, candidate.Substitution.Extend(method.BlockClosing), interner)) is { Count: > 0 } admitted)
        {
            maximal = admitted;
        }

        var tied = Methods(maximal);
        if(maximal.Count == 1
            || (!AreDistinguishable(tied) && !ExtensionRanking.HasRival(tied, interner) && DefaultOverloads.TiedClosings(tied).Count < 2))
        {
            return Winner(maximal[0]);
        }

        return new OverloadChoice<T> { Selected = null, Ambiguous = tied };

        EnumBoundRefusal? refusedGroup()
        {
            var taught = from candidate in open
                         let substitution = Close(candidate, arguments, substitutionFor(candidate), typeArguments: null, interner, lambdas, constructTask, slots: null, out _, admitsRefusedEnum: true)
                         where substitution is not null
                         select new Applicant<T>(candidate, substitution, FormOf(candidate, substitution, arguments, interner, retypesArrays));
            return RefusedGroup(closed.Concat(taught), arguments,
                (candidate, admit) => IsApplicable(candidate, arguments, argumentIsRef, interner, lambdas, contextual, constructTask, admit));
        }
    }

    internal static bool AdmitsConstraintOverload(
        Method method, TypeSubstitution substitution, TypeInterner interner, IReadOnlyList<TypeParameter>? callerConditions = null, CloneDerivation? clones = null)
    {
        return (method.ConstraintOverloadName is null && method.EnclosingConditions.Count == 0) || AdmitsConstraints(method, substitution, interner, callerConditions, clones);
    }

    internal static bool BreaksOverload(
        Method method, TypeSubstitution substitution, IEnumerable<(IOverload Method, TypeSubstitution Substitution)> candidates, TypeInterner interner,
        IReadOnlyList<TypeParameter>? callerConditions = null)
    {
        return !AdmitsConstraintOverload(method, substitution, interner, callerConditions)
            || (candidates.Any(rival => (InheritedConditions.SetApart(method, rival.Method) || InheritedConditions.ApartFromDefault(method, rival.Method))
                    && OverloadSignature.Of(method, substitution, interner) == OverloadSignature.Of(rival.Method, rival.Substitution, interner))
                && !AdmitsConstraints(method, substitution, interner, callerConditions));
    }

    private static bool AdmitsConstraints(
        Method method, TypeSubstitution substitution, TypeInterner interner, IReadOnlyList<TypeParameter>? callerConditions = null, CloneDerivation? clones = null)
    {
        return method.DeclarationNode is null
            || method.TypeParametersList.Concat(method.EnclosingConditions).All(parameter => AdmitsCondition(parameter, substitution, interner, callerConditions, clones));
    }

    internal static bool AdmitsCondition(
        TypeParameter parameter, TypeSubstitution substitution, TypeInterner interner, IReadOnlyList<TypeParameter>? callerConditions = null, CloneDerivation? clones = null)
    {
        if(parameter is { EnclosingParameter.ProjectedOwnership: OwnershipKind.Owned, ConstraintsList: [{ Kind: TypeParameterConstraintKind.Owned }] })
        {
            return true;
        }

        var argument = substitution.Apply(parameter.EnclosingParameter ?? parameter, interner);
        argument = callerConditions?.FirstOrDefault(condition => ReferenceEquals(condition.EnclosingParameter, argument)) ?? argument;
        var closing = new TypeArgumentClosing(parameter, argument, null!, substitution);
        var derivation = clones ?? CloneDerivation.Empty;
        return parameter.ConstraintsList.All(constraint => (argument is TypeParameter
            ? ConstraintEntailment.Decide(closing, constraint, interner, derivation)
            : ConstraintAnalyzer.Decide(closing, constraint, interner, derivation)) is null);
    }

    private sealed record Applicant<T>(T Method, TypeSubstitution Substitution, CallForm Form = default, int? StatedTypeArity = null, bool ErasesLengths = false, bool RetypesArrays = false, bool ReadsEnums = false)
        where T : class, IOverload;

    /// <summary>
    /// One declaration per closed signature, and WHICH one is the language's rule rather than C#'s: a
    /// conformer's `Transform(Widget)` answers the slot it implements, `Transform(T)` at T = Widget, so
    /// a declaration beats an ABSTRACT's; but nothing may hide a class's member, so between two classes
    /// the INHERITED declaration stands and the deriving one -- which DeclarationShapeAnalyzer refuses where it
    /// is written -- answers nothing. Judged on the closed signatures, since two coincide only once the
    /// base's parameters are substituted. A later declaration repeating an earlier one's signature on
    /// the same type is likewise answered by the first.
    /// </summary>
    internal static List<Method> WithoutHidden(
        List<Method> candidates, Func<Method, TypeSubstitution> substitutionOf, TypeInterner interner)
    {
        var closed = candidates.ConvertAll(method => new Applicant<Method>(method, substitutionOf(method)));

        return WithoutHidden(closed, interner).ConvertAll(applicant => applicant.Method);
    }

    private static List<Applicant<T>> WithoutHidden<T>(List<Applicant<T>> closed, TypeInterner interner)
        where T : class, IOverload
    {
        if(closed.Count < 2)
        {
            return closed;
        }

        var keys = closed.ConvertAll(applicant => OverloadSignature.Of(applicant.Method, applicant.Substitution, interner));
        var kept = new List<Applicant<T>>();

        for(var i = 0; i < closed.Count; i++)
        {
            var hidden = false;

            for(var j = 0; j < closed.Count && !hidden; j++)
            {
                hidden = i != j
                    && keys[i] == keys[j]
                    && ((closed[i].Method.DeclaringType is AbstractType && Derives(closed[j].Method.DeclaringType, closed[i].Method.DeclaringType))
                        || (closed[j].Method.DeclaringType is not AbstractType && Derives(closed[i].Method.DeclaringType, closed[j].Method.DeclaringType)
                            && !InheritedConditions.SetApart(closed[i].Method, closed[j].Method))
                        || (j < i
                            && ReferenceEquals(closed[i].Method.DeclaringType, closed[j].Method.DeclaringType)
                            && !DifferentDefaultClosings(closed[i].Method, closed[j].Method)
                            && !ExtensionRanking.AreRivals(closed[i].Method, closed[j].Method, interner)
                            && OverloadSignature.Repeats(closed[i].Method, closed[j].Method)));
            }

            if(!hidden)
            {
                kept.Add(closed[i]);
            }
        }

        return kept;
    }

    internal static List<Method> WithoutRefusedRivals(
        List<Method> candidates, Func<Method, TypeSubstitution> substitutionOf, TypeInterner interner)
    {
        var closed = candidates.ConvertAll(method => new Applicant<Method>(method, substitutionOf(method)));

        return WithoutRefusedRivals(closed, interner).ConvertAll(applicant => applicant.Method);
    }

    /// <summary>
    /// Slots of unrelated abstracts that one call reaches at one signature compete only where the call meets their
    /// constraints. A tie that is left keeps the slot lookup found first, which Stage 5 refuses, except between defaults
    /// that carry their closings.
    /// </summary>
    private static List<Applicant<T>> WithoutRefusedRivals<T>(List<Applicant<T>> closed, TypeInterner interner)
        where T : class, IOverload
    {
        var slots = closed.Where(applicant => applicant.Method is Method { DeclaringType: AbstractType, Modifiers.IsStatic: false })
            .Select(applicant => (Applicant: applicant, Method: (applicant.Method as Method)!)).ToList();

        if(slots.Count < 2 || !slots.Exists(slot => OverloadSignature.Conditions(slot.Method).Any()))
        {
            return closed;
        }

        var signatures = slots.ConvertAll(slot => OverloadSignature.Of(slot.Method, slot.Applicant.Substitution, interner));
        var admitted = slots.ConvertAll(slot => MeetsConstraints(slot.Method, slot.Applicant.Substitution, interner));
        var refused = new HashSet<Applicant<T>>(ReferenceEqualityComparer.Instance);

        for(var i = 0; i < slots.Count; i++)
        {
            for(var j = 0; j < slots.Count; j++)
            {
                if(i != j && signatures[i] is not null && signatures[i] == signatures[j] && AreSeparateSlots(slots[i].Method, slots[j].Method)
                    && (admitted[i] == admitted[j] ? j < i && StandsFor(slots[j].Method, slots[i].Method, admitted[i]) : admitted[j]))
                {
                    _ = refused.Add(slots[i].Applicant);
                }
            }
        }

        return refused.Count == 0 ? closed : closed.FindAll(applicant => !refused.Contains(applicant));
    }

    private static bool MeetsConstraints(Method method, TypeSubstitution substitution, TypeInterner interner)
    {
        return method.DeclarationNode is not { } node || method.TypeParametersList.TrueForAll(parameter => ConstraintAnalyzer.Admits(
            new TypeArgumentClosing(parameter, substitution.Apply(parameter, interner), node, substitution), interner, CloneDerivation.Empty));
    }

    private static bool AreSeparateSlots(Method left, Method right)
    {
        return ReferenceEquals(Declared(left), Declared(right))
            || (!ReferenceEquals(left.DeclaringType, right.DeclaringType) && !Related(left.DeclaringType, right.DeclaringType));
    }

    private static bool StandsFor(Method first, Method later, bool admitted)
    {
        return first.ConstraintOverloadName is null && later.ConstraintOverloadName is null
            && (!admitted || first.DefaultClosing is null || later.DefaultClosing is null)
            && OverloadSignature.Of(first, TypeSubstitution.Empty, interner: null) == OverloadSignature.Of(later, TypeSubstitution.Empty, interner: null);
    }

    private static Method Declared(Method method)
    {
        return method.DefaultDeclaration ?? method.ConstraintDeclaration ?? method;
    }

    internal static bool Related(MemberType? left, MemberType? right)
    {
        return Derives(left, right) || Derives(right, left);
    }

    private static bool DifferentDefaultClosings(IOverload left, IOverload right)
    {
        return left is Method { DefaultClosing: { } first } && right is Method { DefaultClosing: { } second }
            && !ContextKeys.Same(first, second);
    }

    private static bool Derives(MemberType? derived, MemberType? ancestor)
    {
        if(derived is null || ancestor is null || ReferenceEquals(derived, ancestor))
        {
            return false;
        }

        var pending = new Queue<MistType>();
        var seen = new HashSet<MistType>();
        pending.Enqueue(derived);

        while(pending.Count > 0)
        {
            var current = pending.Dequeue();
            var definition = current is ConstructedType constructed ? constructed.Definition as MistType : current;

            if(definition is null || !seen.Add(definition))
            {
                continue;
            }

            if(ReferenceEquals(definition, ancestor))
            {
                return true;
            }

            if(definition is ConcreteType { BaseType: { } baseType })
            {
                pending.Enqueue(baseType);
            }

            if(definition is MemberType member)
            {
                foreach(var abstractBase in member.BaseAbstractTypes)
                {
                    pending.Enqueue(abstractBase);
                }
            }

            if(definition is ConcreteType concrete)
            {
                foreach(var conformance in concrete.ConformancesList)
                {
                    if(conformance.AbstractType is MistType conformed)
                    {
                        pending.Enqueue(conformed);
                    }
                }
            }
        }

        return false;
    }

    private static OverloadChoice<T> Winner<T>(Applicant<T> applicant)
        where T : class, IOverload
    {
        return new OverloadChoice<T> { Selected = applicant.Method, Substitution = applicant.Substitution };
    }

    private static List<T> Methods<T>(List<Applicant<T>> applicants)
        where T : class, IOverload
    {
        return applicants.ConvertAll(applicant => applicant.Method);
    }

    private static TypeSubstitution? Close<T>(
        T candidate,
        IReadOnlyList<Expression> arguments,
        TypeSubstitution receiver,
        IReadOnlyList<IMistType>? typeArguments,
        TypeInterner interner,
        ILambdaTrials? lambdas,
        Func<IMistType, IMistType>? constructTask,
        ISlotInference? slots,
        out TypeArgumentConflict? conflict,
        bool admitsRefusedEnum = false)
        where T : class, IOverload
    {
        conflict = null;

        if(candidate.TypeParametersList.Count == 0)
        {
            return receiver;
        }

        var own = typeArguments is null
            ? TypeSubstitution.ForMethod(candidate, TypeArgumentInference.Infer(candidate, arguments, receiver, interner, lambdas, out conflict, constructTask, slots, admitsRefusedEnum))
            : TypeSubstitution.ForMethod(candidate, typeArguments)
            ;

        var substitution = receiver.Extend(own);

        return substitution.Unbound(candidate.TypeParametersList).Count == 0 ? substitution : null;
    }

    /// <summary>
    /// Every candidate is compared against every other rather than against a running winner, because
    /// betterness is a partial order: A can beat the incumbent without beating the candidate it never
    /// met. A running scan would leave beaten candidates in the reported tie -- one <c>int</c> against
    /// <c>decimal</c>, <c>float</c> and <c>double</c> would name all three, though <c>float</c> beats
    /// <c>double</c>.
    /// </summary>
    private static List<Applicant<T>> Maximal<T>(
        List<Applicant<T>> applicable, IReadOnlyList<Expression> arguments, TypeInterner interner, ILambdaTrials? lambdas)
        where T : class, IOverload
    {
        var maximal = new List<Applicant<T>>();

        foreach(var candidate in applicable)
        {
            var beaten = false;

            foreach(var other in applicable)
            {
                if(!ReferenceEquals(other, candidate) && IsBetter(other, candidate, arguments, interner, lambdas))
                {
                    beaten = true;
                    break;
                }
            }

            if(!beaten)
            {
                maximal.Add(candidate);
            }
        }

        return maximal;
    }

    /// <summary>
    /// Whether the tied candidates can be told apart in a message. They cannot when two render
    /// identically and neither a parameter nor a constraint names two declarations that only share a simple name, which means
    /// <see cref="ConversionRelation.IsIdentity"/> failed to separate types that a fully qualified name
    /// does not distinguish -- a lifted value's type among them. Refusing a call on that basis would
    /// report a tie between two signatures the user sees as one, so the call is bound instead.
    /// </summary>
    private static bool AreDistinguishable<T>(List<T> tied)
        where T : class, IOverload
    {
        return !OverloadFailure.PrintAlike(tied, forResolution: true).Any(alike => alike.Index().Any(
            candidate => alike.Take(candidate.Index).Any(earlier => !TakeDistinctDeclarations(earlier, candidate.Item))));
    }

    private static bool TakeDistinctDeclarations(IOverload left, IOverload right)
    {
        return left.ParametersList.Zip(right.ParametersList).Any(pair => DistinctDeclarations.Among(pair.First.Type, pair.Second.Type))
            || InheritedConditions.SetApart(left, right)
            || (OverloadFailure.SpellsConditions(left) && !OverloadSignature.Conditions(left).SequenceEqual(OverloadSignature.Conditions(right)));
    }

    /// <summary>
    /// PASSING MODE IS PART OF APPLICABILITY, not decoration on top of it. A <c>ref</c> argument and a
    /// by-value one are different arguments even when their types agree, so a by-ref and a by-value
    /// overload of one name are only distinguishable here.
    /// <para>
    /// The modes must MATCH rather than merely be compatible: C# refuses a by-value argument to a
    /// <c>ref</c> parameter (CS1620) as firmly as the reverse, and Mist's own grammar makes the call
    /// site say which it means.
    /// </para>
    /// <para>
    /// Flags are optional because a caller without an argument list has nothing to read them from. A
    /// caller that omits them gets the type-only behaviour, which is what a lone candidate would have
    /// received anyway -- applicability is consulted only from two candidates up.
    /// </para>
    /// </summary>
    private static bool IsApplicable<T>(
        Applicant<T> candidate,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool>? argumentIsRef,
        TypeInterner interner,
        ILambdaTrials? lambdas,
        IContextualExpressionTrials? contextual,
        Func<IMistType, IMistType>? constructTask,
        Action<EnumBoundRefusal>? admitRefusal = null)
        where T : class, IOverload
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            var parameters = candidate.Method.ParametersList;
            var declared = parameters[ValuePack.SlotOf(parameters, arguments.Count, i)];
            if(argumentIsRef is not null
                && i < argumentIsRef.Count
                && argumentIsRef[i] != declared.Modifier.IsRef)
            {
                return false;
            }

            var parameter = ParameterType(candidate, i, arguments, interner);

            // A method group has no type to convert FROM, so applicability is the conversion itself.
            if(arguments[i] is MethodGroupExpression group)
            {
                if(!MethodGroupConversion.Accepts(group, parameter, interner, constructTask, admitRefusal))
                {
                    return false;
                }

                continue;
            }

            if(arguments[i] is UnboundContextualExpression expression)
            {
                if(contextual is not null && !contextual.Fits(expression, parameter))
                {
                    return false;
                }

                continue;
            }

            if(arguments[i] is UnboundLambdaExpression lambda)
            {
                if(lambdas is not null && !lambdas.Fits(lambda, parameter))
                {
                    return false;
                }

                continue;
            }

            if(arguments[i] is TupleLiteralExpression tuple && TupleArgumentConversion.HasDeferredType(tuple.Type))
            {
                if(!TupleArgumentConversion.Accepts(tuple, parameter, interner, new(lambdas, contextual, constructTask) { AdmitRefusal = admitRefusal },
                    targetIsFailed: lambdas is null && declared.IsFailed))
                {
                    return false;
                }

                continue;
            }

            if(TakesElements(arguments[i], parameter, interner, candidate.RetypesArrays))
            {
                continue;
            }

            if(arguments[i] is ArrayLiteralExpression { HasNoCommonType: true })
            {
                return false;
            }

            if(!ConversionRelation.IsImplicit(arguments[i].Type, parameter) && !ConstantConversion.Fits(arguments[i], parameter)
                && !OwesSlotProof(arguments[i].Type, parameter, interner)
                && !(candidate.ReadsEnums && !declared.Modifier.IsRef && TakesEnumNumber(arguments[i].Type, parameter, interner))
                && !(candidate.ErasesLengths && !declared.Modifier.IsRef && ErasesLength(arguments[i].Type, parameter, interner))
                && !(arguments[i] is TupleLiteralExpression literal
                    && TupleArgumentConversion.Accepts(literal, parameter, interner, new(lambdas, contextual, constructTask))))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A closing that differs only by <see cref="ConversionClassifier.AgreesUpToProof"/> applies, as it does to
    /// a lone candidate. Declining it here would let a second overload change which member a call reaches, and
    /// would set aside a member taking its own type's closing wherever the receiver's slot is read as a capture
    /// (Requirement 7.6). A closing that only erases a value, a sized array for an unsized one, owes no proof
    /// and is left to <see cref="ErasingLengths"/>.
    /// </summary>
    private static bool OwesSlotProof(IMistType argument, IMistType parameter, TypeInterner interner)
    {
        var from = ConversionClassifier.Normalized(ConversionRelation.Unrefined(argument), interner);
        var to = ConversionClassifier.Normalized(ConversionRelation.Unrefined(parameter), interner);

        return ConversionClassifier.AgreesUpToProof(from, to) && !ConversionClassifier.AgreesUpToUnknownValues(from, to);
    }

    private static bool IsBetter<T>(
        Applicant<T> left, Applicant<T> right, IReadOnlyList<Expression> arguments, TypeInterner interner, ILambdaTrials? lambdas)
        where T : class, IOverload
    {
        var strictlyBetterSomewhere = false;

        for(var i = 0; i < arguments.Count; i++)
        {
            var leftParameter = ParameterType(left, i, arguments, interner);
            var rightParameter = ParameterType(right, i, arguments, interner);
            var comparison = arguments[i] switch
            {
                TupleLiteralExpression tuple => TupleLiteralConversion.Compare(tuple, leftParameter, rightParameter, interner, lambdas),
                UnboundLambdaExpression lambda when lambdas is not null => lambdas.Compare(lambda, leftParameter, rightParameter),
                var argument when left.ReadsEnums => CompareEnumNumbers(argument.Type, leftParameter, rightParameter, interner),
                var argument => CompareConversions(argument.Type, leftParameter, rightParameter),
            };

            if(comparison == 0 && (left.ErasesLengths || right.ErasesLengths || left.RetypesArrays))
            {
                comparison = CompareErasures(arguments[i].Type, leftParameter, rightParameter, interner);
            }

            if(comparison > 0)
            {
                return false;
            }

            if(comparison < 0)
            {
                strictlyBetterSomewhere = true;
            }
        }

        return strictlyBetterSomewhere || BeatsOnSignature(left, right, arguments, interner);
    }

    /// <summary>
    /// Which of two parameter types is the better destination for the same argument. Negative for
    /// <paramref name="left"/>, positive for <paramref name="right"/>, zero when neither is better.
    /// <para>
    /// Exact beats converted. Otherwise the narrower target wins, established by asking which CONTAINS
    /// the other rather than which is reachable from it -- see <see cref="ConversionRelation.IsNarrower"/>.
    /// Two mutually uncontained targets tie, even where a user-declared operator converts between them,
    /// and so do a signed and an unsigned integral target (method-overloading Requirement 3.3).
    /// </para>
    /// </summary>
    internal static int CompareConversions(IMistType argument, IMistType left, IMistType right)
    {
        if(ConversionRelation.IsIdentity(left, right))
        {
            return 0;
        }

        var leftIsExact = ConversionRelation.IsIdentity(argument, left);
        var rightIsExact = ConversionRelation.IsIdentity(argument, right);

        if(leftIsExact != rightIsExact)
        {
            return leftIsExact ? -1 : 1;
        }

        var leftToRight = ConversionRelation.IsNarrower(left, right);
        var rightToLeft = ConversionRelation.IsNarrower(right, left);

        return leftToRight == rightToLeft ? 0 : leftToRight ? -1 : 1;
    }

    private static IMistType ParameterType<T>(Applicant<T> candidate, int index, IReadOnlyList<Expression>? arguments, TypeInterner interner)
        where T : class, IOverload
    {
        var parameters = ValuePack.Expand(candidate.Method.ParametersList, candidate.Substitution, interner);
        var count = arguments?.Count ?? parameters.Count;
        var parameter = parameters[ValuePack.SlotOf(parameters, count, index)];
        var target = ValuePack.ElementOf(parameter) is { } element && candidate.Form.Expanded ? element : parameter.Type;

        return ClrInboundLifting.Parameter(parameter, target, arguments is null || index >= arguments.Count ? null : arguments[index].Type, interner);
    }
}