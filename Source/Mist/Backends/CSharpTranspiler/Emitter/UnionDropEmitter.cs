using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A union carrier's own release, which asks the tag which member it holds and releases that one as the
/// member would be released alone. The carrier's <c>Drop</c> releases every member that has a drop, as a
/// <c>with</c> block does; <see cref="ScopeExit"/> is the narrower release a scope's end owes, which leaves an
/// affine member to be forgotten, and <see cref="Held"/> a container's, which leaves
/// <see cref="DropSynthesis.InheritsDisposal"/>'s.
/// </summary>
internal static class UnionDropEmitter
{
    public const string ScopeExit = "DropAtScopeExit";

    public const string Held = "DropHeld";

    public const string AwaitAtScopeExit = "AwaitAtScopeExit";

    public static UnionType? Carrier(IMistType type)
    {
        return UnionMembers.Union(TypeNameEmitter.Closed(type)) is { } union && !OptionalUnion.IsOptional(union)
            && union.Constituents.Any(member => DropInsertion.ExitAction(member) is not null || TaskResult.IsTask(member))
            ? union
            : null;
    }

    public static bool NarrowsAtScopeExit(UnionType union)
    {
        return union.Constituents.Any(member => DropInsertion.ExitAction(member) is not null && !DropInsertion.DropsAtScopeExit(member));
    }

    public static bool NarrowsWhenHeld(UnionType union)
    {
        return union.Constituents.Any(DropSynthesis.InheritsDisposal);
    }

    public static void Emit(UnionType union, CSharpWriter writer)
    {
        if(Carrier(union) is null)
        {
            return;
        }

        EmitRelease("Drop", union, member => true, writer);

        if(NarrowsAtScopeExit(union))
        {
            EmitRelease(ScopeExit, union, DropInsertion.DropsAtScopeExit, writer);
        }

        if(NarrowsWhenHeld(union))
        {
            EmitRelease(Held, union, member => !DropSynthesis.InheritsDisposal(member), writer);
        }

        if(union.Constituents.Any(TaskResult.IsTask) || DropInsertion.AwaitsDrop(union))
        {
            EmitRelease(AwaitAtScopeExit, union, DropInsertion.DropsAtScopeExit, writer, awaits: true);
        }

        if(ConstructionLowering.NeedsTrackedRelease && ConstructionLowering.Tracks(union))
        {
            writer.WriteBlankLine();
            ConstructionLowering.EmitTrackedRelease(union, writer);
        }
    }

    private static void EmitRelease(string name, UnionType union, Func<IMistType, bool> releases, CSharpWriter writer, bool awaits = false)
    {
        writer.WriteBlankLine();
        var tracked = !awaits && ConstructionLowering.Tracks(union) && ConstructionLowering.CarriesFieldState(union);
        const string state = "ǀconstruction";
        if(tracked)
        {
            var hidden = ConstructionLowering.DropName(name);
            writer.WriteLine($"public void {name}() => {hidden}(true);");
            writer.WriteLine($"internal void {hidden}({ConstructionLowering.Runtime()}.State {state})");
        }
        else
        {
            writer.WriteLine(awaits ? $"public async {TypeNames.Of("System.Threading.Tasks.ValueTask")} {name}()" : $"public void {name}()");
        }

        using(writer.Block())
        {
            foreach(var entry in UnionStorage.Members(union))
            {
                var member = entry.Member;
                var task = TaskResult.IsTask(member);
                if((DropInsertion.ExitAction(member) is null && !task) || !releases(member))
                {
                    continue;
                }

                var value = $"(({TypeNameEmitter.EmitErased(member)})_value)";
                writer.WriteLine($"if (_tag == {entry.Tag})");
                using(writer.Block())
                {
                    if(awaits && !task)
                    {
                        writer.WriteLine(DropInsertion.Release(value, member, awaits));
                        continue;
                    }

                    writer.WriteLine(task ? TaskReleases.Completion(value, member, blocking: !awaits) : $"{DropInsertion.DropChain(value, member, construction: tracked ? state : null)};");
                }
            }
        }
    }
}