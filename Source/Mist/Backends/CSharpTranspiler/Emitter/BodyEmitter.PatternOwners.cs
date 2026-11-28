using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A pattern variable that owns what it binds (ownership-v3 Requirements 10.2 and 10.3) takes it from the holder's flag where
/// its region is entered, through <c>MistOwnership.Handing</c>, which leaves the holder owning nothing; until then the holder
/// still owns the value, so a test or guard that fails leaves it where it was. The variable releases what it still owns where
/// its region ends, clearing its flag first, since a loop enters the region again.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static HashSet<object>? enteredAhead;

    internal static void EmitEntered(object region, Action body, CSharpWriter writer)
    {
        var held = EnteredOwners(region, writer);
        _ = (enteredAhead ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(region);
        try
        {
            EmitWrapped(held, 0, body, writer);
        }
        finally
        {
            _ = enteredAhead.Remove(region);
        }
    }

    internal static bool EntersAt(object region)
    {
        return LifetimeLowering.Active.Bound.ContainsKey(region);
    }

    private static List<(string? Flag, string Release)> EnteredOwners(object region, CSharpWriter writer)
    {
        var plan = LifetimeLowering.Active;
        var held = new List<(string?, string)>();

        if(enteredAhead?.Contains(region) == true || !plan.Bound.TryGetValue(region, out var entering))
        {
            return held;
        }

        foreach(var binding in entering)
        {
            if(!plan.Taken.TryGetValue(binding, out var taken))
            {
                continue;
            }

            var from = LifetimeLowering.FlagOf(taken.Holder);
            var to = LifetimeLowering.Flag(binding, owned: false, writer);
            if(to is not null || from is not null)
            {
                writer.WriteLine($"{LifetimeLowering.Handing(to, from)};");
            }

            if(plan.ReleaseOf(binding) is not LifetimeRelease.None)
            {
                held.Add((to, OwnerRelease(to, LocalNames.Of(binding), binding)));
            }
        }

        return held;
    }

    private static string OwnerRelease(string? flag, string name, LocalVariable binding)
    {
        return (flag is null ? "" : $"{flag} = false; ") + CompletedFirst(binding) + Released(name, binding.Type);
    }

    private static string EnteringTests(object region)
    {
        var plan = LifetimeLowering.Active;
        if(!plan.Bound.TryGetValue(region, out var entering))
        {
            return "";
        }

        var tests = "";
        foreach(var binding in entering.Where(plan.Taken.ContainsKey))
        {
            var held = LifetimeLowering.HeldAs(binding);
            tests += held is null ? "" : $" && MistOwnership.Bound({LocalNames.Of(binding)}, out {held})";
            tests += $" && {LifetimeLowering.Handing(LifetimeLowering.FlagOf(binding), LifetimeLowering.FlagOf(plan.Taken[binding].Holder))}";
        }

        return tests;
    }

    private static void EmitEndingArm(SwitchArm arm, IMistType type, Action result, CSharpWriter writer)
    {
        var plan = LifetimeLowering.Active;
        var owners = plan.Bound.TryGetValue(arm, out var entering)
            ? entering.Where(binding => plan.Taken.ContainsKey(binding) && plan.ReleaseOf(binding) is not LifetimeRelease.None && LifetimeLowering.FlagOf(binding) is not null).ToList()
            : [];

        foreach(var binding in owners)
        {
            writer.Append($"MistOwnership.Ending<{TypeNameEmitter.Emit(type)}, {TypeNameEmitter.Emit(binding.Type)}>(");
        }

        result();

        for(var i = owners.Count - 1; i >= 0; i--)
        {
            var released = TemporaryName();
            writer.Append($", {LocalNames.Of(owners[i])}, ref {LifetimeLowering.FlagOf(owners[i])}, static {released} => {{ {Released(released, owners[i].Type)} }})");
        }
    }

    internal static void EmitLoweredArm(SwitchArm arm, Action result, CSharpWriter writer)
    {
        var plan = LifetimeLowering.Active;
        var held = plan.Bound.TryGetValue(arm, out var entering)
            ? entering.Where(binding => plan.Taken.ContainsKey(binding) && plan.ReleaseOf(binding) is not LifetimeRelease.None)
                .Select(binding => (LifetimeLowering.FlagOf(binding), OwnerRelease(LifetimeLowering.FlagOf(binding), LocalNames.Of(binding), binding))).ToList()
            : [];

        EmitWrapped(held, 0, result, writer);
    }
}