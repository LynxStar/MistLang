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
/// A closure reached through substitution is deliberately NOT recorded. An <c>Outer of T</c> that
/// constructs an inner generic must itself carry the constraint for the program to type-check, so
/// the concrete type reaches the inner one only by closing the OUTER, and that closure is a source
/// site already recorded here.
/// </para>
/// </summary>
internal sealed class ConstraintClosureRegistry
{
    private readonly Dictionary<(IMistType, string), ConstraintClosure> closures = [];
    private readonly List<TypeClosing> typeClosings = [];
    private readonly List<MemberClosing> memberClosings = [];
    private readonly List<ConstructionDependency> constructionDependencies = [];
    private readonly List<TypeArgumentClosing> closings = [];
    private readonly List<TypeArgumentClosing> openClosings = [];
    private readonly Dictionary<SyntaxNode, (ClosingSite Site, MistType Subject)> sites = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Scope, (SyntaxNode? Target, List<SubstitutionTypeApplication> Applications)> substitutionTargets = [];

    public IEnumerable<ConstraintClosure> Closures => closures.Values;

    public IReadOnlyList<TypeClosing> TypeClosings => typeClosings;

    public IReadOnlyList<MemberClosing> MemberClosings => memberClosings;

    public IReadOnlyList<ConstructionDependency> ConstructionDependencies => constructionDependencies;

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
        var location = SiteAt(node, isQualifier);

        if(boundIn is not null && substitutionTargets.TryGetValue(boundIn, out var capture))
        {
            capture.Applications.Add(new SubstitutionTypeApplication(
                new ConstructedType(definition, typeArguments, enclosing), !isQualifier && ReferenceEquals(node, capture.Target)));
        }

        if(definition is ConcreteType or TypeAlias
            && (enclosing is not null || typeArguments.Any(argument => argument is not ErrorType)))
        {
            typeClosings.Add(new TypeClosing(definition, typeArguments, enclosing, node, boundIn, location.Site, location.Subject));
        }

        if(definition is TypeAlias alias)
        {
            var aliasClosing = TypeSubstitution.ForReceiver(enclosing)
                .Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, typeArguments));
            Record(alias.TypeParametersList, typeArguments, aliasClosing, node, boundIn, location);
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
        ConstructedType? adaptedStorage = null)
    {
        if(adaptedStorage is not null)
        {
            typeClosings.Add(new TypeClosing(adaptedStorage.Definition, adaptedStorage.TypeArguments, adaptedStorage.Enclosing, node, boundIn));
        }

        var substitution = method.BlockClosing.Extend(closing);
        RecordCallable(method, substitution, node, boundIn, adaptedStorage is not null);
        Record(method.TypeParametersList, typeArguments, substitution, node, boundIn, SiteAt(node));
    }

    public void RecordCallable(Method method, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn, bool hasAdaptedStorage = false)
    {
        RecordMember(method.Scope, substitution, node, boundIn, hasAdaptedStorage);
        if(method.Modifiers.IsStatic && method.DeclaringType is ConcreteType owner)
        {
            RecordTypeInitialization(owner, substitution, node, boundIn);
        }
    }

    public void RecordStorageMember(LookupResult member, TypeSubstitution substitution, SyntaxNode node, Scope boundIn)
    {
        switch(member)
        {
            case FieldResult field:
                RecordMember(field.Field.Scope, substitution, node, boundIn);
                if(field.Field.Modifiers.IsStatic && field.Field.DeclaringType is ConcreteType fieldOwner)
                {
                    RecordTypeInitialization(fieldOwner, substitution, node, boundIn);
                }

                break;

            case PropertyResult property:
                RecordMember(property.Property.Scope, substitution, node, boundIn);
                if(property.Property.Modifiers.IsStatic && property.Property.DeclaringType is ConcreteType propertyOwner)
                {
                    RecordTypeInitialization(propertyOwner, substitution, node, boundIn);
                }

                break;

            case ExtensionPropertyResult property:
                RecordMember(property.Property.Scope, property.BlockClosing ?? substitution, node, boundIn);
                break;
        }
    }

    public void RecordParameterConstruction(TypeParameter parameter, IReadOnlyList<IMistType> arguments, SyntaxNode node, Scope boundIn)
    {
        constructionDependencies.Add(ConstructionDependency.Bind(parameter, arguments, node, boundIn));
    }

    public void RecordDefaultUse(IMistType type, SyntaxNode node, Scope boundIn)
    {
        if(type is TypeParameter)
        {
            constructionDependencies.Add(new ConstructionDependency(type, null, null, node, boundIn));
        }
        else if(Defaultability.DeclarationOf(type) is { } definition)
        {
            RecordDefaultConstruction(definition, TypeSubstitution.ForReceiver(type as ConstructedType), node, boundIn);
        }
    }

    public void RecordStorageDefaults(ConcreteType type)
    {
        foreach(var (slot, source) in ConstructionScopes.StorageDefaults(type))
        {
            if((slot.DeclarationNode ?? type.DeclarationNode) is { } at)
            {
                constructionDependencies.Add(new ConstructionDependency(source, null, null, at, type.DefaultInitializers));
            }
        }
    }

    public void RecordDefaultConstruction(ConcreteType type, TypeSubstitution substitution, SyntaxNode node, Scope boundIn)
    {
        foreach(var scope in ConstructionScopes.Initializers(type, usesDefault: true))
        {
            var hasStorageDefaults = ReferenceEquals(scope, type.DefaultInitializers) && ConstructionScopes.StorageDefaults(type).Any();
            RecordMember(scope, substitution, node, boundIn, includeUnsubstituted: hasStorageDefaults);
        }
    }

    public void RecordConstructionInitializers(ConcreteType type, TypeSubstitution substitution, SyntaxNode node, Scope boundIn)
    {
        foreach(var scope in ConstructionScopes.Initializers(type, usesDefault: false))
        {
            RecordMember(scope, substitution, node, boundIn);
        }
    }

    private void RecordTypeInitialization(ConcreteType type, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn)
    {
        foreach(var scope in ConstructionScopes.Static(type))
        {
            RecordMember(scope, substitution, node, boundIn);
        }
    }

    public void RecordMember(
        Scope? target, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn, bool hasAdaptedStorage = false, bool includeUnsubstituted = false)
    {
        if(target is null)
        {
            return;
        }

        // An unqualified call or a local function can forward outer parameters without a receiver expression.
        var lexical = TypeSubstitution.Empty;
        for(var scope = target.Parent; scope is not null; scope = scope.Parent)
        {
            var parameters = scope switch
            {
                TypeScope { Type: IHasTypeParameters type } => type.TypeParametersList,
                ExtensionScope { Block: { } block } => block.TypeParametersList,
                MemberScope member => member.TypeParameters,
                _ => Array.Empty<TypeParameter>(),
            };

            if(parameters.Count > 0 && Contains(scope, boundIn))
            {
                lexical = lexical.Extend(TypeSubstitution.ForParameters(parameters, parameters));
            }
        }

        var closing = lexical.Extend(substitution);
        if(includeUnsubstituted || closing.Bindings.Values.Any(argument => argument is not ErrorType))
        {
            memberClosings.Add(new MemberClosing(target, closing, node, boundIn, hasAdaptedStorage));
        }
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
        (ClosingSite Site, MistType? Subject) location)
    {
        var (site, subject) = location;

        for(var i = 0; i < parameters.Count && i < typeArguments.Count; i++)
        {
            var recorded = new TypeArgumentClosing(parameters[i], typeArguments[i], node, closing, boundIn, site, subject);
            (typeArguments[i] is TypeParameter ? openClosings : closings).Add(recorded);

            foreach(var signature in Parameterized(parameters[i]))
            {
                var argument = typeArguments[i];

                // An argument that is still a type parameter closes nothing -- it is the enclosing
                // declaration's own constraint being forwarded, and that declaration's closures are
                // recorded where IT is closed.
                if(argument is TypeParameter)
                {
                    continue;
                }

                var closed = signature.Select(type => closing.Apply(type, interner: null)).ToList();

                _ = closures.TryAdd(
                    (argument, $"{Key(signature)}|{Key(closed)}"), new ConstraintClosure(argument, signature, closed, node));
            }
        }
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
            ConcreteType concrete => interner?.GetOrCreateConstructedType(concrete, Arguments, Enclosing)
                ?? new ConstructedType(concrete, Arguments, Enclosing),
            _ => null,
        };
    }
}

internal sealed record MemberClosing(
    Scope Target, TypeSubstitution Substitution, SyntaxNode Node, Scope? BoundIn = null, bool HasAdaptedStorage = false);

internal sealed record ConstraintClosure(
    IMistType TypeArgument, IReadOnlyList<IMistType> Signature, IReadOnlyList<IMistType> Closed, SyntaxNode Node);

/// <param name="Closing">
/// The whole site's substitution rather than this one pair, because a constraint may name a sibling
/// parameter, the receiver's or an enclosing declaration's -- <c>where U : T</c>, <c>where T : IRank of T</c> --
/// and is only judged once every parameter it names is replaced by what this site closed it with.
/// </param>
internal sealed record TypeArgumentClosing(
    TypeParameter Parameter, IMistType Argument, SyntaxNode Node, TypeSubstitution Closing, Scope? BoundIn = null,
    ClosingSite Site = ClosingSite.Written, MistType? Subject = null);

internal enum ClosingSite
{
    Written,
    ImplementsList,
    Conformance,
    ConstraintBound,
}