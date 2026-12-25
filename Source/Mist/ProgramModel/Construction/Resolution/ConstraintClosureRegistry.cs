using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Every type used to close a PARAMETERIZED constructor constraint, paired with the signature it
/// closes and a node to report against.
/// <para>
/// Separate from <see cref="TypeInterner"/> because the interner cannot see half of them: a generic
/// TYPE closure interns a ConstructedType, but a generic METHOD call's type arguments live on the
/// expression that denotes the callee and are never interned.
/// </para>
/// <para>
/// A closure reached through substitution is normally covered by its generic declaration. An <c>Outer of T</c> that
/// constructs an inner generic must itself carry the constraint for the program to type-check, so
/// the concrete type reaches the inner one only by closing the OUTER, and that closure is a source
/// site already recorded here. An erased alias needs witnesses for the constructed types in its
/// resolved target because the alias itself has no emitted constraint clause.
/// </para>
/// </summary>
internal sealed class ConstraintClosureRegistry
{
    private readonly Dictionary<(IMistType, string), ConstraintClosure> closures = [];
    private readonly List<TypeClosing> typeClosings = [];
    private readonly List<MemberClosing> memberClosings = [];
    private readonly List<TypeArgumentClosing> closings = [];
    private readonly List<TypeArgumentClosing> openClosings = [];
    private readonly Dictionary<TypeAlias, SyntaxNode> namedAliases = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SyntaxNode, (ClosingSite Site, MistType Subject)> sites = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Scope, (SyntaxNode? Target, List<SubstitutionTypeApplication> Applications)> substitutionTargets = [];

    public IEnumerable<ConstraintClosure> Closures => closures.Values.Concat(AliasTargetClosures()).GroupBy(Key)
        .Select(same => same.First() with { Parameters = [.. same.SelectMany(closure => closure.Parameters)] });

    public IReadOnlyList<TypeClosing> TypeClosings => typeClosings;

    public IReadOnlyList<MemberClosing> MemberClosings => memberClosings;

    /// <summary>
    /// Every type argument written or inferred in source against the parameter it closes, whatever
    /// that parameter's constraints. The constructor closures above are the subset emission needs a
    /// witness for; a rule judging the closing itself needs all of them, and the node each was closed at.
    /// </summary>
    public IReadOnlyList<TypeArgumentClosing> Closings => closings;

    /// <summary>
    /// The closings whose argument is itself a type parameter: an enclosing declaration forwarding its
    /// own, which a rule about what a closing lets through has to follow to that declaration's closings.
    /// </summary>
    public IReadOnlyList<TypeArgumentClosing> OpenClosings => openClosings;

    public IEnumerable<TypeArgumentClosing> StampableOpenClosings => openClosings.Where(closing =>
        closing.Parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable));

    /// <summary>
    /// Marks the node a declaration's implements list, a conformance or a constraint bound is written at,
    /// before it is resolved, so the closing of the named type carries the site and subject. Its
    /// qualifiers can share the same diagnostic node but are ordinary uses, as are its nested arguments.
    /// </summary>
    public void MarkSite(SyntaxNode node, ClosingSite site, MistType subject)
    {
        sites[node] = (site, subject);
    }

    public void RecordType(
        IMistType definition, IReadOnlyList<IMistType> typeArguments, SyntaxNode node, ConstructedType? enclosing = null, Scope? boundIn = null,
        bool isQualifier = false)
    {
        (definition, typeArguments) = ClassType.Project(definition, typeArguments);
        var location = SiteAt(node, isQualifier);

        if(boundIn is not null && substitutionTargets.TryGetValue(boundIn, out var capture))
        {
            capture.Applications.Add(new SubstitutionTypeApplication(
                new ConstructedType(definition, typeArguments, enclosing), !isQualifier && ReferenceEquals(node, capture.Target)));
        }

        if(definition is MemberType or TypeAlias or Newtype or EnumType
            && (enclosing is not null || typeArguments.Any(argument => argument is not ErrorType)))
        {
            typeClosings.Add(new TypeClosing(definition, typeArguments, enclosing, node, boundIn, location.Site, location.Subject));
        }

        if(definition is TypeAlias alias)
        {
            // An alias no declaration names is never spelled in C#, so its target closes nothing there.
            if(alias.TypeParametersList.Count == 0 && boundIn is not TypeScope { Type: TypeAlias })
            {
                _ = namedAliases.TryAdd(alias, node);
            }

            var aliasClosing = TypeSubstitution.ForReceiver(enclosing)
                .Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, typeArguments));
            RecordArguments(alias.TypeParametersList, typeArguments, aliasClosing, node, boundIn, location);
            return;
        }

        if(definition is Newtype newtype)
        {
            Record(newtype.TypeParametersList, typeArguments, TypeSubstitution.ForParameters(newtype.TypeParametersList, typeArguments), node, boundIn, location);
            return;
        }

        if(definition is not MemberType member)
        {
            return;
        }

        var closing = TypeSubstitution.ForReceiver(enclosing)
            .Extend(TypeSubstitution.ForParameters(member.TypeParametersList, typeArguments));

        Record(member.TypeParametersList, typeArguments, closing, node, boundIn, location);
    }

    public IMistType BindSubstitutionTarget(DeclaredType definition, Scope scope, SyntaxNode? target, Func<IMistType> bind)
    {
        // Resolving a transparent alias can erase applications that still need checking when the declaration is closed.
        var applications = new List<SubstitutionTypeApplication>();
        substitutionTargets.Add(scope, (target, applications));

        try
        {
            var type = bind();
            definition.SubstitutionApplications = applications;
            return type;
        }
        finally
        {
            _ = substitutionTargets.Remove(scope);
        }
    }

    public void RecordSubstitutionTargetComposite(IMistType type, Scope scope)
    {
        if(substitutionTargets.TryGetValue(scope, out var capture))
        {
            capture.Applications.Add(new SubstitutionTypeApplication(type, IsTarget: false));
        }
    }

    public void RecordMethod(
        Method method, IReadOnlyList<IMistType> typeArguments, TypeSubstitution closing, SyntaxNode node, Scope? boundIn = null,
        ConstructedType? adaptedStorage = null, IMistType? source = null)
    {
        if(adaptedStorage is not null)
        {
            typeClosings.Add(new TypeClosing(adaptedStorage.Definition, adaptedStorage.TypeArguments, adaptedStorage.Enclosing, node, boundIn));
        }

        var substitution = method.BlockClosing.Extend(closing);
        RecordCallable(method, substitution, node, boundIn, adaptedStorage is not null);
        Record(method.TypeParametersList, typeArguments, substitution, node, boundIn, SiteAt(node), Filling(method, source, substitution));
    }

    private static SlotFilling? Filling(Method method, IMistType? source, TypeSubstitution substitution)
    {
        return method is { Body: not null, DeclaringType: AbstractType definition }
            && method.TypeParametersList.Exists(parameter => Parameterized(parameter).Exists(signature => signature.Any(TypeSlots.IsApplied)))
            && TypeSubstitution.Conformer(source) is { } conformer
                ? new SlotFilling(definition.TypeParametersList.Count == 0 ? definition
                    : new ConstructedType(definition, [.. definition.TypeParametersList.Select(parameter => substitution.Apply(parameter, interner: null))]), conformer)
                : null;
    }

    public void RecordCallable(Method method, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn, bool hasAdaptedStorage = false)
    {
        RecordMember(method.Scope, substitution, node, boundIn, hasAdaptedStorage);
    }

    public void RecordStorageMember(LookupResult member, TypeSubstitution substitution, SyntaxNode node, Scope boundIn)
    {
        switch(member)
        {
            case FieldResult field:
                RecordMember(field.Field.Scope, substitution, node, boundIn);
                break;

            case PropertyResult property:
                RecordMember(property.Property.Scope, substitution, node, boundIn);
                break;

            case ExtensionPropertyResult property:
                RecordMember(property.Property.Scope, property.BlockClosing ?? substitution, node, boundIn);
                break;
        }
    }

    public void RecordMember(
        Scope? target, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn, bool hasAdaptedStorage = false)
    {
        if(target is null)
        {
            return;
        }

        // An unqualified call or a local function can forward outer parameters without a receiver expression.
        var lexical = TypeSubstitution.Empty;
        for(var scope = target.Parent; scope is not null; scope = scope.Parent)
        {
            var parameters = Declared(scope);

            if(parameters.Count > 0 && Contains(scope, boundIn))
            {
                lexical = lexical.Extend(TypeSubstitution.ForParameters(parameters, parameters));
            }
        }

        var closing = lexical.Extend(substitution);
        if(closing.Bindings.Values.Any(argument => argument is not ErrorType))
        {
            memberClosings.Add(new MemberClosing(target, closing, node, boundIn, hasAdaptedStorage));
        }
    }

    internal static IReadOnlyList<TypeParameter> Declared(Scope scope)
    {
        return scope switch
        {
            TypeScope { Type: IHasTypeParameters type } => type.TypeParametersList,
            ExtensionScope { Block: { } block } => block.TypeParametersList,
            MemberScope member => member.TypeParameters,
            _ => [],
        };
    }

    public void Absorb(ConstraintClosureRegistry attempted)
    {
        foreach(var (key, closure) in attempted.closures)
        {
            Add(key, closure);
        }

        foreach(var (node, site) in attempted.sites)
        {
            sites[node] = site;
        }

        foreach(var (alias, node) in attempted.namedAliases)
        {
            _ = namedAliases.TryAdd(alias, node);
        }

        typeClosings.AddRange(attempted.typeClosings);
        memberClosings.AddRange(attempted.memberClosings);
        closings.AddRange(attempted.closings);
        openClosings.AddRange(attempted.openClosings);
    }

    private static bool Contains(Scope scope, Scope? inner)
    {
        for(var current = inner; current is not null; current = current.Parent)
        {
            if(ReferenceEquals(current, scope))
            {
                return true;
            }
        }

        return false;
    }

    private (ClosingSite Site, MistType? Subject) SiteAt(SyntaxNode node, bool isQualifier = false)
    {
        return !isQualifier && sites.TryGetValue(node, out var marked) ? marked : (ClosingSite.Written, null);
    }

    private void Record(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> typeArguments, TypeSubstitution closing, SyntaxNode node, Scope? boundIn,
        (ClosingSite Site, MistType? Subject) location, SlotFilling? filling = null)
    {
        RecordArguments(parameters, typeArguments, closing, node, boundIn, location, filling);

        foreach(var witness in ConstructorClosures(parameters, typeArguments, closing, node, filling))
        {
            Add(Key(witness), witness);
        }
    }

    private void Add((IMistType, string) key, ConstraintClosure closure)
    {
        closures[key] = closures.TryGetValue(key, out var recorded)
            ? recorded with { Parameters = [.. recorded.Parameters.Union(closure.Parameters)] } : closure;
    }

    private void RecordArguments(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> typeArguments, TypeSubstitution closing, SyntaxNode node, Scope? boundIn,
        (ClosingSite Site, MistType? Subject) location, SlotFilling? filling = null)
    {
        var (site, subject) = location;

        for(var i = 0; i < parameters.Count && i < typeArguments.Count; i++)
        {
            var recorded = new TypeArgumentClosing(parameters[i], typeArguments[i], node, closing, boundIn, site, subject, filling);
            (typeArguments[i] is TypeParameter ? openClosings : closings).Add(recorded);
        }
    }

    private IEnumerable<ConstraintClosure> AliasTargetClosures()
    {
        foreach(var closing in typeClosings)
        {
            if(closing.Definition is TypeAlias && (closing.Arguments.Count > 0 || closing.Enclosing is not null)
                && closing.Resolve(interner: null) is { } target)
            {
                foreach(var witness in TargetClosures(target, closing.Node))
                {
                    yield return witness;
                }
            }
        }

        foreach(var (alias, node) in namedAliases)
        {
            foreach(var witness in alias.AliasedType is { } aliased ? TargetClosures(aliased, node) : [])
            {
                yield return witness;
            }
        }
    }

    internal static IEnumerable<ConstraintClosure> TargetClosures(IMistType type, SyntaxNode node)
    {
        return type switch
        {
            ConstructedType { Definition: IHasTypeParameters definition } constructed =>
                ConstructorClosures(definition.TypeParametersList, constructed.TypeArguments, TypeSubstitution.ForReceiver(constructed), node)
                    .Concat(constructed.TypeArguments.SelectMany(argument => TargetClosures(argument, node)))
                    .Concat(constructed.Enclosing is { } enclosing ? TargetClosures(enclosing, node) : []),
            ITupleType tuple => tuple.ElementTypes.SelectMany(element => TargetClosures(element, node)),
            UnionType union => union.Constituents.SelectMany(element => TargetClosures(element, node)),
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType).SelectMany(part => TargetClosures(part, node)),
            RefinedType refined => TargetClosures(refined.BaseType, node),
            _ => [],
        };
    }

    private static IEnumerable<ConstraintClosure> ConstructorClosures(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, TypeSubstitution closing, SyntaxNode node, SlotFilling? filling = null)
    {
        for(var i = 0; i < parameters.Count && i < arguments.Count; i++)
        {
            if(arguments[i] is TypeParameter or ErrorType)
            {
                continue;
            }

            foreach(var signature in Parameterized(parameters[i]))
            {
                var closed = signature.Select(type => filling is not null && TypeSlots.IsApplied(type)
                    ? TypeSlots.Applied(closing.Apply(type, interner: null), filling.Closing, filling.Conformer) : closing.Apply(type, interner: null)).ToList();
                var bounds = signature.Select(type => closing.Apply(TypeSlots.Bound(type) ?? type, interner: null)).ToList();
                yield return new ConstraintClosure(arguments[i], signature, closed, bounds, node, [parameters[i]]);
            }
        }
    }

    private static (IMistType, string) Key(ConstraintClosure closure)
    {
        return (closure.TypeArgument, $"{Key(closure.Signature)}|{Key(closure.Closed)}");
    }

    private static string Key(IReadOnlyList<IMistType> signature)
    {
        return string.Join(",", signature.Select(type => type.FullyQualifiedName));
    }

    public static List<IReadOnlyList<IMistType>> Parameterized(TypeParameter parameter)
    {
        var signatures = new List<IReadOnlyList<IMistType>>();

        foreach(var constraint in parameter.ConstraintsList)
        {
            if(constraint is ConstructorConstraint { ParameterTypes.Count: > 0 } constructorConstraint)
            {
                signatures.Add(constructorConstraint.ParameterTypes);
            }
        }

        return signatures;
    }
}

internal sealed record TypeClosing(
    IMistType Definition, IReadOnlyList<IMistType> Arguments, ConstructedType? Enclosing, SyntaxNode Node, Scope? BoundIn,
    ClosingSite Site = ClosingSite.Written, MistType? Subject = null)
{
    public IMistType? Resolve(TypeInterner? interner)
    {
        return Definition switch
        {
            TypeAlias { AliasedType: { } aliased } alias => TypeSubstitution.ForReceiver(Enclosing)
                .Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, Arguments)).Apply(aliased, interner),
            MemberType or Newtype or EnumType => interner?.GetOrCreateConstructedType(Definition, Arguments, Enclosing)
                ?? new ConstructedType(Definition, Arguments, Enclosing),
            _ => null,
        };
    }
}

internal sealed record MemberClosing(
    Scope Target, TypeSubstitution Substitution, SyntaxNode Node, Scope? BoundIn = null, bool HasAdaptedStorage = false);

/// <param name="Bounds">The closed signature with each slot that has type parameters as its bound, which is how C# spells one.</param>
internal sealed record ConstraintClosure(
    IMistType TypeArgument, IReadOnlyList<IMistType> Signature, IReadOnlyList<IMistType> Closed, IReadOnlyList<IMistType> Bounds, SyntaxNode Node,
    IReadOnlyList<TypeParameter> Parameters);

/// <param name="Closing">
/// The whole site's substitution rather than this one pair, because a constraint may name a sibling
/// parameter, the receiver's or an enclosing declaration's -- <c>where U : T</c>, <c>where T : IRank of T</c> --
/// and is only judged once every parameter it names is replaced by what this site closed it with.
/// </param>
internal sealed record TypeArgumentClosing(
    TypeParameter Parameter, IMistType Argument, SyntaxNode Node, TypeSubstitution Closing, Scope? BoundIn = null,
    ClosingSite Site = ClosingSite.Written, MistType? Subject = null, SlotFilling? Filling = null);

internal sealed record SlotFilling(IMistType Closing, IMistType Conformer);

internal enum ClosingSite
{
    Written,
    ImplementsList,
    Conformance,
    ConstraintBound,
}