using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The constructors a chain clause reaches while it still holds a value to end. C# runs nothing of the
/// chaining constructor when the chained one throws, so each of these is also written with a hidden last
/// parameter carrying that end, which it runs where its own body or a constructor it chains to throws. A base
/// from outside the program, and one C# must be passed hidden arguments of its own for, stay unguarded.
/// </summary>
internal sealed class ChainGuards : IDisposable
{
    public const string Ends = "ǀends";

    [ThreadStatic]
    private static HashSet<Constructor>? guarded;

    private readonly HashSet<Constructor>? outer = guarded;

    public static string Type
    {
        get
        {
            LifetimeLowering.RequireRuntime(lentEnds: true);
            return $"{TypeNames.Of("MistOwnership")}.LentEnds";
        }
    }

    public static IDisposable Enter(IEnumerable<ConcreteType> types)
    {
        var scope = new ChainGuards();
        var found = new HashSet<Constructor>(ReferenceEqualityComparer.Instance);
        var reached = new Stack<Constructor>(types.SelectMany(type => type.ConstructorsList)
            .Where(constructor => KeepsClause(constructor) && Holds(constructor)).Select(Next).OfType<Constructor>());

        while(reached.TryPop(out var constructor))
        {
            if(CanGuard(constructor) && found.Add(constructor) && Next(constructor) is { } next)
            {
                reached.Push(next);
            }
        }

        guarded = found;
        return scope;
    }

    public static bool Guards(Constructor? constructor)
    {
        return constructor is not null && guarded?.Contains(constructor) == true;
    }

    /// <summary>
    /// Never wider than the constructor it guards, whose parameter types need be no more accessible than it is.
    /// </summary>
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

    private static bool Holds(Constructor constructor)
    {
        var held = ChainLifetimes.Of(constructor)?.AtBody;
        return (ChainCalls.Of(constructor) is { } call && LentValues.Of(call).Any())
            || constructor.ParametersList.Exists(parameter => LifetimeOwners.Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)
                ? LifetimeOwners.AutomaticallyDrops(parameter) && held?.GetValueOrDefault(parameter, Holding.Owned) != Holding.Unowned
                : DropInsertion.ReleasedParameters(constructor, constructor.Body, LifetimePlan.Empty).Exists(released => ReferenceEquals(released.Parameter, parameter)));
    }

    private static bool CanGuard(Constructor constructor)
    {
        return constructor is { Body: not null, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsIntrinsic: false, Assembly.HasMistSource: true } declaring }
            && !constructor.ParametersList.Exists(parameter => parameter.IsFlattened)
            && !AsyncConstruction.Applies(constructor) && !ConstructionLowering.TracksConstructor(constructor) && OverloadNames.Marker(constructor) is null
            && DefaultWitnesses.Stored(declaring).Count == 0 && ConstructorWitnesses.Stored(declaring).Count == 0 && SlotRoutes.Carried(declaring).Count == 0
            && !ContextKeyWitnesses.Parameters(constructor).Any();
    }
}