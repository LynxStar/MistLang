using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Lowers <see cref="LifetimeOwners.Bind"/>'s hand-off: <c>MistOwnership.Handing</c> moves the holder's flag to the variable's,
/// and every release clears its flag first, since a loop enters the region again.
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
            var hoisted = LifetimeLowering.HeldAs(binding);
            var to = hoisted is null ? LifetimeLowering.Flag(binding, owned: false, writer) : LifetimeLowering.FlagOf(binding);
            if(to is not null || from is not null)
            {
                writer.WriteLine($"{LifetimeLowering.Handing(to, from)};");
            }

            if(plan.ReleaseOf(binding) is not LifetimeRelease.None)
            {
                held.Add((to, OwnerRelease(to, hoisted ?? LocalNames.Of(binding), binding)));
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

    private static string HoistingTests(IsPatternExpression test)
    {
        var tests = "";
        foreach(var site in PatternBindings.Sites([test]))
        {
            if(LifetimeLowering.HeldAs(site.Binding) is { } held && !(LifetimeLowering.Active.Bound.TryGetValue(test, out var entering) && entering.Contains(site.Binding)))
            {
                tests += $" && MistOwnership.Bound({LocalNames.Of(site.Binding)}, out {held})";
            }
        }

        return tests;
    }

    internal static string Spelled(LocalReferenceExpression reference)
    {
        return OwnerSpelling(reference, reference.Local) ?? CellEmitter.Read(reference.Local);
    }

    private static string? OwnerSpelling(Expression reference, LocalVariable local)
    {
        var plan = LifetimeLowering.Active;
        var name = LifetimeLowering.HeldAs(local);
        if(!plan.HandOffs.TryGetValue(reference, out var binding) || !plan.Taken.TryGetValue(binding, out var taken))
        {
            return name;
        }

        return LifetimeLowering.HandingRef(name ?? LocalNames.Of(binding), LifetimeLowering.FlagOf(binding), LifetimeLowering.FlagOf(taken.Holder));
    }

    private static void EmitKept(SwitchArm arm, Action guard, CSharpWriter writer)
    {
        var plan = LifetimeLowering.Active;
        var kept = plan.Bound.TryGetValue(arm, out var entering)
            ? entering.Where(binding => plan.HandOffs.Values.Contains(binding) && plan.ReleaseOf(binding) is not LifetimeRelease.None && LifetimeLowering.FlagOf(binding) is not null).ToList()
            : [];

        foreach(var binding in kept)
        {
            writer.Append("MistOwnership.Kept(");
        }

        guard();

        for(var i = kept.Count - 1; i >= 0; i--)
        {
            var released = TemporaryName();
            writer.Append($", {LocalNames.Of(kept[i])}, ref {LifetimeLowering.FlagOf(kept[i])}, static {released} => {{ {Released(released, kept[i].Type)} }})");
        }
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