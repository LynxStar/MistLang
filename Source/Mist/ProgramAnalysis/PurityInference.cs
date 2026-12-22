using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Handling;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal readonly record struct Promise(bool Readonly, bool Local, bool Pure)
{
    public static Promise None => default;

    public static Promise All => new(true, true, true);

    public bool Readonly { get; init; } = Readonly || Pure;

    public bool RequiresFrozenReceiver { get; init; }

    public string Display => this switch
    {
        { Pure: true } => "pure",
        { Local: true, Readonly: true } => "local readonly",
        { Local: true } => "local",
        { Readonly: true } => "readonly",
        _ => "unmarked",
    };

    public static Promise Declared(MemberModifiers modifiers)
    {
        return new(modifiers.IsReadonly || modifiers.IsPure, modifiers.IsLocal, modifiers.IsPure);
    }

    public Promise Meet(Promise other)
    {
        return new(Readonly && other.Readonly, Local && other.Local, Pure && other.Pure)
        {
            RequiresFrozenReceiver = RequiresFrozenReceiver || other.RequiresFrozenReceiver,
        };
    }

    public Promise Join(Promise other)
    {
        return new(Readonly || other.Readonly, Local || other.Local, Pure || other.Pure)
        {
            RequiresFrozenReceiver = RequiresFrozenReceiver || other.RequiresFrozenReceiver,
        };
    }
}

/// <summary>
/// Purity Requirement 8 uses a greatest fixed point. Rebuild <see cref="ReadonlyInference"/>
/// each round with that round's local answers (Requirement 11), and expose the final round.
/// Trust declared promises: the analyzer judges their bodies, so rejecting callers too would
/// duplicate findings. Undeclared abstract promises meet all implementations and default
/// bodies, except CLR-projectable slots and Standard enumerables whose implementers are unseen.
/// An implementation's extra ambient inputs erase pure/local promises through its slot.
/// Discovered callees join the fixed point. Constructors include the initializers they run;
/// sibling chains delegate them. Implicit constructors key by type and use its initializers.
/// </summary>
internal sealed partial class PurityInference(
    AnalysisScope seeded, TypeInterner interner, CloneDerivation? clones = null, Signatures? signatures = null,
    IReadOnlySet<object>? constructorDeclarations = null)
{
    private readonly Dictionary<object, Promise> inferred = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<object>> roots = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> memberOfRoot = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> closureOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> enclosingOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(object Scope, ScopeKind Kind, bool ExternalThis), Origins> origins = [];
    private readonly Dictionary<PropertyAccessor, AccessorOwner> accessors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, IReadOnlyList<object>> implementations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ConcreteType, List<ConformanceAnalyzer.Filler>> fillers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Promise> settled = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> shadowed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> answeringBodiless = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<Action> pendingBodies = new();
    private readonly IReadOnlySet<object> constructors = constructorDeclarations ?? ConstructorSignatures.Declarations(seeded.Types, seeded.Bodies.Select(root => root.Root));
    private readonly ConstructorSignatures publishedConstructors = constructorDeclarations is null ? FlowGraphs.Shared.Constructors : ConstructorSignatures.Empty;
    private Func<object, bool> constructorRetention = _ => false;
    private ReadonlyInference readonlyInference = new();
    private bool built;
    private bool running;
    private bool dirty;

    public PurityInference(AnalysisContext context)
        : this(context.Program, context.Model.TypeInterner, context.Model.Clones)
    {
    }

    public FormattingCallbacks Formatting { get; } = new(interner);

    public HandlingSignatures Handling => field ??= new HandlingSignatures(this, Clones);

    public HandlingPromises Promises => field ??= new HandlingPromises(seeded, this);

    private CloneDerivation Clones { get; } = clones ?? new CloneDerivation(seeded.Types);

    public Promise Of(object member)
    {
        return Settled(() => Answer(member));
    }

    public bool KeepsAllocation(object member)
    {
        if(publishedConstructors.Of(member) is { } published)
        {
            return published.KeepsReceiver;
        }

        var declaration = ConstructorSignatures.DeclarationOf(member);
        return constructorRetention(declaration) || DeclaredOf(declaration).Pure || inferred.GetValueOrDefault(declaration).Pure;
    }

    public ConstructorSignatures PublishConstructors()
    {
        Prepare();
        return new ConstructorSignatures(constructors.ToDictionary(
            constructor => constructor,
            constructor => new ConstructorSignature(KeepsAllocation(constructor), Answer(constructor)),
            ReferenceEqualityComparer.Instance));
    }

    public bool IsReadonly(Method method)
    {
        return Settled(() => Answer(method).Readonly);
    }

    public bool IsReadonlyGetter(Property property)
    {
        return Settled(() => readonlyInference.IsReadonlyGetter(property));
    }

    public bool IsReadonlyGetter(Indexer indexer)
    {
        return Settled(() => readonlyInference.IsReadonlyGetter(indexer));
    }

    public void Prepare()
    {
        if(!built)
        {
            built = true;
            constructorRetention = ThisEscapes.ConstructorRetention(constructors.Where(constructor => publishedConstructors.Of(constructor) is null)
                .ToHashSet(ReferenceEqualityComparer.Instance));
            Seed();
            Settle();
        }
    }

    private T Settled<T>(Func<T> query)
    {
        Prepare();
        var answer = query();

        while(dirty && !running)
        {
            Settle();
            answer = query();
        }

        return answer;
    }

    private void Settle()
    {
        running = true;
        settled.Clear();
        var changed = true;

        while(changed || dirty)
        {
            changed = false;
            dirty = false;
            while(pendingBodies.TryDequeue(out var register))
            {
                register();
            }

            origins.Clear();
            readonlyInference = new ReadonlyInference(Answer, Formatting, Clones, KeepsAllocation, ConstructorIsReadonly);

            foreach(var member in inferred.Keys.ToList())
            {
                if(member is Constructor or ConcreteType && publishedConstructors.Of(member) is not null)
                {
                    continue;
                }

                var current = inferred[member];

                if(current.Readonly && !ReadonlyBy(member))
                {
                    current = current with { Readonly = false, Pure = false };
                    changed = true;
                }

                if(current.Pure && Refused(member, ScopeKind.Pure))
                {
                    current = current with { Pure = false };
                    changed = true;
                }

                if(current.Local && Refused(member, current.Readonly ? ScopeKind.LocalReadonly : ScopeKind.Local))
                {
                    current = current with { Local = false };
                    changed = true;
                }

                // A frozen level also describes loans used only to read stable storage.
                if(!current.RequiresFrozenReceiver && (current.Pure || DeclaredOf(member).Pure)
                    && member is Method { Modifiers.IsStatic: false, DeclaredThisTier: null, DeclaringType: not null } method
                    && Origins.ReceiverLevel(method, signatures) == ThisTier.Frozen && Refused(member, ScopeKind.Pure, externalThis: true))
                {
                    current = current with { RequiresFrozenReceiver = true };
                    changed = true;
                }

                inferred[member] = current;
            }
        }

        running = false;
    }

    private bool ConstructorIsReadonly(object constructor)
    {
        return publishedConstructors.Of(constructor)?.Promise.Readonly
            ?? (ConstructorSignatures.Declared(constructor).Readonly || inferred.GetValueOrDefault(ConstructorSignatures.DeclarationOf(constructor)).Readonly);
    }

    private bool Refused(object member, ScopeKind kind, bool externalThis = false)
    {
        var description = ScopeDescription.Of(kind, closureOf.TryGetValue(member, out var closure) ? closure : member);

        if(closure is not null)
        {
            return PurityJudge.Judge(closure, kind, description, OriginsFor(closure, kind, externalThis), Answer).Any();
        }

        if(member is Constructor or ConcreteType && PurityJudge.JudgeChain(member, kind, description, Answer) is not null)
        {
            return true;
        }

        return roots[member].Exists(root => PurityJudge.Judge(root, kind, description, OriginsFor(root, kind, externalThis), Answer).Any());
    }

    private Origins OriginsFor(object scope, ScopeKind kind, bool externalThis)
    {
        if(origins.TryGetValue((scope, kind, externalThis), out var known))
        {
            return known;
        }

        var made = scope switch
        {
            LambdaExpression lambda when enclosingOf.TryGetValue(lambda, out var outer) =>
                new Origins(lambda, lambda, kind, OriginsFor(outer, kind, externalThis), capturesAreInputs: kind is ScopeKind.Pure),
            LocalFunctionStatement function when enclosingOf.TryGetValue(function, out var outer) =>
                new Origins(function, function.Function, kind, OriginsFor(outer, kind, externalThis), capturesAreInputs: kind is ScopeKind.Pure),
            _ => new Origins(scope, OriginsMember(memberOfRoot.GetValueOrDefault(scope)), kind, keepsReceiver: KeepsAllocation, signatures: signatures, assumeExternalThis: externalThis),
        };

        origins[(scope, kind, externalThis)] = made;
        return made;
    }

    private Promise Answer(object member)
    {
        if(member is Method extension && (shadowed.Contains(extension) || (extension.ClosedBlock is not null && RunsTheObjectsOwn(extension))))
        {
            return Promise.None;
        }

        if(member is Method { SourceDeclaration: { } declaration })
        {
            return Answer(declaration);
        }

        if(member is Constructor or ConcreteType && publishedConstructors.Of(member) is { } published)
        {
            return published.Promise;
        }

        if(inferred.TryGetValue(member, out var current))
        {
            var declared = DeclaredOf(member);
            var kept = declared.Join(current);

            return member is Method { DeclaringType: AbstractType abstractType, Modifiers.IsStatic: false } slot
                ? ImplementationsOf(slot, abstractType).Select(filler => Through(slot, filler)).Aggregate(kept, (left, right) => left.Meet(right)).Join(declared)
                : kept;
        }

        if(settled.TryGetValue(member, out var known))
        {
            return known;
        }

        var answer = member switch
        {
            Method { Body: { } body } method => Discover(method, body),
            PropertyAccessor { Body: not null } accessor => Discover(accessor),
            PropertyAccessor { ExpressionBody: not null } accessor => Discover(accessor),
            ConcreteType type => Discover(type),
            TypeInitializer initializer => Discover(initializer),
            Method method => Bodiless(method),
            PropertyAccessor accessor => Bodiless(accessor),
            LambdaExpression lambda => Promise.Declared(new MemberModifiers { IsPure = lambda.IsPure, IsReadonly = lambda.IsPure, IsLocal = lambda.IsLocal }),
            _ => Promise.None,
        };

        // Recursive bodiless answers are provisional until the outermost promise finishes.
        if(!running && !dirty && answeringBodiless.Count == 0)
        {
            settled[member] = answer;
        }

        return answer;
    }

    private Promise Discover(Method method, object body)
    {
        Schedule(method, () =>
        {
            if(method is Constructor constructor)
            {
                RegisterConstructor(constructor, body);
            }
            else
            {
                Register(method, body);
            }
        });

        return Answer(method);
    }

    private Promise Discover(PropertyAccessor accessor)
    {
        Schedule(accessor, () =>
        {
            if(accessor.Body is { } body)
            {
                Register(accessor, body);
            }

            if(accessor.ExpressionBody is { } expression)
            {
                Register(accessor, expression);
            }
        });

        return Answer(accessor);
    }

    private Promise Discover(ConcreteType type)
    {
        Schedule(type, () =>
        {
            roots[type] = [];
            foreach(var initializer in ImplicitConstructorInitializers(type))
            {
                Register(type, initializer);
            }
        });

        return Answer(type);
    }

    private Promise Discover(TypeInitializer initializer)
    {
        Schedule(initializer, () =>
        {
            roots[initializer] = [];
            foreach(var root in initializer.Initializers())
            {
                Register(initializer, root);
            }
        });

        return Answer(initializer);
    }

    private void Schedule(object member, Action register)
    {
        if(!inferred.TryAdd(member, Promise.All))
        {
            return;
        }

        dirty = true;
        if(running)
        {
            // Discover signatures during a proof and enter their bodies between rounds.
            pendingBodies.Enqueue(register);
        }
        else
        {
            register();
        }
    }

    private Promise Bodiless(Method method)
    {
        if(!answeringBodiless.Add(method))
        {
            return method.IsDerivedClone ? CopyPromise : Promise.All;
        }

        try
        {
            return PromiseWithoutBody(method);
        }
        finally
        {
            _ = answeringBodiless.Remove(method);
        }
    }

    private Promise PromiseWithoutBody(Method method)
    {
        if(method is CastOperator { CopiesClone: true })
        {
            return Promise.All;
        }

        if(method is { IsDerivedClone: true, DeclaringType: ConcreteType derived })
        {
            return Derived(derived);
        }

        var declared = Promise.Declared(method.Modifiers);

        if(method.DeclaringType is AbstractType abstractType && !method.Modifiers.IsStatic && declared == Promise.None && !ClrImplements(abstractType, method.Modifiers))
        {
            var promise = Promise.All;
            foreach(var filler in ImplementationsOf(method, abstractType))
            {
                promise = promise.Meet(Through(method, filler));
                if(promise == Promise.None)
                {
                    break;
                }
            }

            return promise;
        }

        return declared;
    }

    public Promise ThroughSlot(Method slot, object filler)
    {
        return Settled(() => Through(slot, filler));
    }

    private Promise Through(Method slot, object filler)
    {
        if(filler is ConcreteType receiver)
        {
            return SynthesizedDrop(slot, receiver);
        }

        var kept = Answer(filler);

        return filler is Method implementation
            && implementation.ContextBindingsList.Exists(needed => !slot.ContextBindingsList.Exists(binding => binding.ContextType.FullyQualifiedName == needed.ContextType.FullyQualifiedName))
                ? new Promise(kept.Readonly, false, false)
                : kept;
    }

    private Promise Bodiless(PropertyAccessor accessor)
    {
        if(!accessors.TryGetValue(accessor, out var owner))
        {
            return Promise.None;
        }

        var declared = Promise.Declared(accessor.OwnModifiers ?? owner.Modifiers);

        if(owner.DeclaringType is AbstractType abstractType && !owner.Modifiers.IsStatic)
        {
            return declared == Promise.None && !ClrImplements(abstractType, owner.Modifiers)
                ? ImplementationsOf(accessor, abstractType).Select(Answer).Aggregate(Promise.All, (left, right) => left.Meet(right))
                : declared;
        }

        if(!accessor.IsAuto || owner.Modifiers is { IsIntrinsic: true } or { IsClrProjected: true })
        {
            return declared;
        }

        if(owner.IsSetter)
        {
            return declared.Join(new Promise(false, true, false));
        }

        return declared.Join(StableStorage(owner) ? new Promise(true, false, true) : new Promise(true, true, false));
    }

    private static bool ClrImplements(AbstractType abstractType, MemberModifiers slot)
    {
        return slot.IsClrProjected
            || abstractType.FullyQualifiedName == WellKnownTypes.IEnumerable.FullyQualifiedName
            || abstractType.FullyQualifiedName == WellKnownTypes.IEnumerator.FullyQualifiedName;
    }

    private static bool StableStorage(AccessorOwner owner)
    {
        var setter = owner.Property is { } property ? property.Setter : owner.Indexer!.Setter;

        return setter is null or { IsInit: true };
    }

    private Promise DeclaredOf(object member)
    {
        return member switch
        {
            Method method => Promise.Declared(method.Modifiers),
            PropertyAccessor accessor => accessors.TryGetValue(accessor, out var owner) ? Promise.Declared(accessor.OwnModifiers ?? owner.Modifiers) : Promise.None,
            LambdaExpression lambda => Promise.Declared(new MemberModifiers { IsPure = lambda.IsPure, IsReadonly = lambda.IsPure, IsLocal = lambda.IsLocal }),
            ConcreteType type => ConstructorSignatures.Declared(type),
            _ => Promise.None,
        };
    }

    private bool ReadonlyBy(object member)
    {
        return member switch
        {
            Method method => readonlyInference.IsReadonly(method),
            PropertyAccessor accessor => accessors.TryGetValue(accessor, out var owner) && ReadonlyAccessor(accessor, owner),
            LambdaExpression lambda => lambda.IsPure || readonlyInference.IsReadonly(lambda),
            ConcreteType type => readonlyInference.IsReadonly(type),
            TypeInitializer initializer => readonlyInference.IsReadonly(initializer),
            _ => false,
        };
    }

    private bool ReadonlyAccessor(PropertyAccessor accessor, AccessorOwner owner)
    {
        if(owner.IsSetter)
        {
            return (accessor.OwnModifiers ?? owner.Modifiers).IsReadonly || readonlyInference.IsReadonlySetter(accessor);
        }

        return owner.Property is { } property ? readonlyInference.IsReadonlyGetter(property) : readonlyInference.IsReadonlyGetter(owner.Indexer!);
    }

    private sealed record AccessorOwner(MemberModifiers Modifiers, MemberType? DeclaringType, bool IsSetter, Property? Property, Indexer? Indexer);
}