using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The constructors a chain clause reaches while it still holds a value to end. C# runs nothing of the
/// chaining constructor when the chained one throws, so each of these is also written with a hidden last
/// parameter carrying that end, which it runs where its own body or a constructor it chains to throws. That
/// overload is never more accessible than the original, whose parameter types need be no wider than it is. A field
/// initializer runs ahead of that body and can read no parameter, so the clause also leaves the end on the thread
/// for exactly as many initializers as the constructed type guards. A static constructor would run between the two,
/// so it is made to run first.
/// <para>
/// A constructor that owns a parameter has the same gap ahead of its own initializers, so it is reached through one
/// more overload, which can name the parameter and leaves its end on the thread the same way.
/// </para>
/// </summary>
internal sealed partial class ChainGuards : IDisposable
{
    public const string Ends = "ǀends";
    private const string Entered = "ǀentered";

    [ThreadStatic]
    private static HashSet<Constructor>? guarded;

    [ThreadStatic]
    private static HashSet<Constructor>? owning;

    [ThreadStatic]
    private static Dictionary<ConcreteType, HashSet<object>>? initializers;

    [ThreadStatic]
    private static HashSet<object>? initializing;

    private readonly HashSet<Constructor>? outer = guarded;
    private readonly HashSet<Constructor>? outerOwning = owning;
    private readonly Dictionary<ConcreteType, HashSet<object>>? outerInitializers = initializers;

    public static string Type
    {
        get
        {
            LifetimeLowering.RequireRuntime(lentEnds: true);
            return $"{TypeNames.Of("MistOwnership")}.LentEnds";
        }
    }

    public static IDisposable Enter(IEnumerable<ConcreteType> declared)
    {
        var types = declared.ToList();
        var scope = new ChainGuards();
        var found = new HashSet<Constructor>(ReferenceEqualityComparer.Instance);
        var reached = new Stack<Constructor>(types.SelectMany(type => type.ConstructorsList)
            .Where(constructor => !constructor.Modifiers.IsStatic && !AsyncConstruction.Applies(constructor) && Holds(constructor, _ => true))
            .Select(Next).OfType<Constructor>());

        while(reached.TryPop(out var constructor))
        {
            if(CanGuard(constructor) && found.Add(constructor) && Next(constructor) is { } next)
            {
                reached.Push(next);
            }
        }

        EnterOutside(types.SelectMany(type => type.ConstructorsList), found);
        guarded = found;
        owning = types.SelectMany(type => type.ConstructorsList).Where(OwnsAheadOfInitializers).ToHashSet<Constructor>(ReferenceEqualityComparer.Instance);
        initializers = new Dictionary<ConcreteType, HashSet<object>>(ReferenceEqualityComparer.Instance);
        foreach(var type in found.Where(RunsInitializers).Concat(owning).Select(constructor => constructor.DeclaringType).OfType<ConcreteType>())
        {
            _ = initializers.TryAdd(type, ThrowingInitializers(type));
        }

        return scope;
    }

    public static IDisposable Initializing(ConcreteType? type)
    {
        var scope = new InitializerScope(initializing);
        initializing = type is null ? null : initializers?.GetValueOrDefault(type);
        return scope;
    }

    public static string? InitializerCall(object storage, string type)
    {
        return initializing?.Contains(storage) == true ? $"{Type}.Initialized<{type}>(() => " : null;
    }

    public static string Entering(string ends, Constructor chained, IMistType? constructedBase)
    {
        var count = owning?.Contains(chained) == true ? 0 : Count(chained);
        var prepares = constructedBase is not null && (chained.DeclaringType as ConcreteType)?.ConstructorsList
            .Exists(constructor => constructor.Modifiers.IsStatic && !StaticHolders.IsHeld(constructor)) == true;

        return prepares
            ? $"{ends}.Entering({count}, () => {TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.RunClassConstructor(typeof({TypeNameEmitter.Emit(constructedBase!)}).TypeHandle))"
            : count > 0 ? $"{ends}.Entering({count})" : ends;
    }

    public static IEnumerable<(string Name, string Passed, string Accessibility)> Overloads(Constructor constructor)
    {
        if(Guards(constructor))
        {
            yield return (Ends, $"default({Type})", Accessibility(constructor));
        }

        var bare = Leaves(constructor) && LeavingArgument(constructor) is null;
        if(bare || owning?.Contains(constructor) == true)
        {
            yield return (Entered, $"{ChainOperands.EndsAtEntry(constructor)}.Entering({Count(constructor)}){(bare ? ".Leaving()" : "")}", "private ");
        }
    }

    public static bool InitializersMayThrow(ConcreteType type)
    {
        return DefaultSynthesis.FlattenedAssignments(type).Exists(assignment => MayThrow(assignment.Storage));
    }

    public static bool DefersThrowing(ConcreteType type, bool every)
    {
        return DefaultSynthesis.FlattenedAssignments(type).Exists(assignment => MayThrow(assignment.Storage)
            && (every || DefaultWitnesses.Deferred(assignment.Storage.Initializer!, DefaultWitnesses.Declaring(assignment.Storage))));
    }

    public static bool Guards(Constructor? constructor)
    {
        return constructor is not null && guarded?.Contains(constructor) == true;
    }

    public static string Accessibility(Constructor constructor)
    {
        return constructor.Modifiers.Accessibility switch
        {
            ProgramModel.Model.Enums.Accessibility.Private => "private ",
            ProgramModel.Model.Enums.Accessibility.Public or ProgramModel.Model.Enums.Accessibility.Internal => "internal ",
            _ => "private protected ",
        };
    }

    public void Dispose()
    {
        guarded = outer;
        owning = outerOwning;
        initializers = outerInitializers;
        created = outerCreated;
        carrying = outerCarrying;
    }

    private static bool RunsInitializers(Constructor constructor)
    {
        return constructor.ChainKind != ConstructorChainKind.This;
    }

    private static int Count(Constructor constructor)
    {
        return RunsInitializers(constructor) && constructor.DeclaringType is ConcreteType type ? initializers?.GetValueOrDefault(type)?.Count ?? 0 : 0;
    }

    private static bool OwnsAheadOfInitializers(Constructor constructor)
    {
        return constructor is { Body: not null, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsSupplied: false } type }
            && RunsInitializers(constructor) && !AsyncConstruction.Applies(constructor) && !StructFieldInitializers.Deferred(type)
            && ThrowingInitializers(type).Count > 0 && ChainOperands.OwedAtEntry(constructor).Any();
    }

    private static bool MayThrow(InstanceStorage slot)
    {
        return slot.Initializer is { } initializer && LocalLifetimes.ArgumentMayThrow(EmissionFlow.Graphs, initializer);
    }

    private static HashSet<object> ThrowingInitializers(ConcreteType type)
    {
        return DefaultSynthesis.FlattenedAssignments(type).Select(assignment => assignment.Storage)
            .Where(slot => MayThrow(slot) && !DefaultWitnesses.Deferred(slot.Initializer!, DefaultWitnesses.Declaring(slot)))
            .Select(slot => (object?)slot.Field ?? slot.Property).OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance);
    }

    private static bool KeepsClause(Constructor constructor)
    {
        return constructor is { ChainKind: not ConstructorChainKind.None, Modifiers.IsStatic: false, ChainedConstructor: not null }
            && (constructor.ChainKind == ConstructorChainKind.This || constructor.DeclaringType is ClassType) && !AsyncConstruction.Applies(constructor);
    }

    private static Constructor? Next(Constructor constructor)
    {
        return KeepsClause(constructor) ? constructor.ChainedConstructor
            : constructor is { ChainKind: ConstructorChainKind.None, DeclaringType: ClassType declaring } ? ImplicitChains.Of(declaring) as Constructor
            : null;
    }

    private static bool Holds(Constructor constructor, Func<IMistType, bool> counts)
    {
        var held = ChainLifetimes.Of(EmissionFlow.Graphs, constructor)?.AtBody;
        return (ChainCalls.Of(constructor) is { } call && LentValues.Of(EmissionFlow.Graphs, call).Select(found => found.Value).Concat(FreshReceivers.Within(EmissionFlow.Graphs, call)).Any(value => counts(value.Type)))
            || constructor.ParametersList.Exists(parameter => counts(parameter.Type) && (LifetimeOwners.Owns(EmissionFlow.Graphs, parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)
                ? LifetimeOwners.AutomaticallyDrops(EmissionFlow.Graphs, parameter) && held?.GetValueOrDefault(parameter, Holding.Owned) != Holding.Unowned
                : DropInsertion.ReleasedAheadOf(constructor, LifetimePlan.Empty).Exists(released => ReferenceEquals(released.Parameter, parameter))));
    }

    private static bool CanGuard(Constructor constructor)
    {
        return constructor is { Body: not null, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsSupplied: false, Assembly.HasMistSource: true } }
            && !AsyncConstruction.Applies(constructor)
            && (constructor.DeclaringType is ClassType || !ConstructionLowering.TracksConstructor(constructor));
    }

    private sealed class InitializerScope(HashSet<object>? outer) : IDisposable
    {
        public void Dispose()
        {
            initializing = outer;
        }
    }
}