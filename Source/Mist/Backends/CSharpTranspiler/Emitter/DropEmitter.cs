using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The <c>Drop</c> a container never declared. See <see cref="DropSynthesis"/> for which types get one and why a struct
/// releases its bases' fields itself, which it does base first, as they are laid out.
/// </summary>
internal static class DropEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(anyEmitted)
        {
            writer.WriteBlankLine();
        }

        anyEmitted = true;

        var tracked = ConstructionLowering.TracksStructFields(type);
        var task = DropInsertion.TaskOfDrop(type);
        const string state = "ǀconstruction";
        if(tracked)
        {
            var name = ConstructionLowering.DropName("Drop");
            writer.WriteLine($"public void Drop() => {name}(true);");
            writer.WriteLine($"internal void {name}({ConstructionLowering.Runtime()}.State {state})");
        }
        else
        {
            writer.WriteLine($"public {DropInsertion.DropModifier(type)}{(task is null ? "void" : $"async {TypeNameEmitter.Emit(task)}")} Drop()");
        }

        using(writer.Block())
        {
            var releases = Released(type, tracked ? state : null, task is not null);
            var baseDrop = DropInsertion.BaseDrop(type, task is not null);
            if(baseDrop is not null && StoredLists.Is(type))
            {
                writer.WriteLine("try");
                using(writer.Block())
                {
                    writeReleases();
                }

                writer.WriteLine("finally");
                using(writer.Block())
                {
                    writer.WriteLine(baseDrop);
                }
            }
            else
            {
                writeReleases();
                if(baseDrop is not null)
                {
                    writer.WriteLine(baseDrop);
                }
            }

            void writeReleases()
            {
                foreach(var release in releases)
                {
                    writer.WriteLine(release);
                }
            }
        }
    }

    public static void EmitReturnStep(MemberType type, CSharpWriter writer)
    {
        var modifier = type is AbstractType ? "internal sealed" : "internal";
        var awaits = DropInsertion.AwaitsReturnStep(type);
        writer.WriteLine($"{modifier} {(awaits ? $"async {TypeNames.Of("System.Threading.Tasks.Task")}" : "void")} {DropInsertion.ReturnStep}()");
        using(writer.Block())
        {
            writer.WriteLine($"{DropInsertion.DropChain(ReceiverSpelling.This, type, awaits: awaits)};");
        }

        if(ConstructionLowering.TracksDeclaredDrop(type))
        {
            const string state = "ǀconstruction";
            writer.WriteBlankLine();
            writer.WriteLine($"internal void {ConstructionLowering.DropName(DropInsertion.ReturnStep)}({ConstructionLowering.Runtime()}.State {state})");
            using(writer.Block())
            {
                writer.WriteLine($"{DropInsertion.DropChain(ReceiverSpelling.This, type, construction: state)};");
            }
        }
    }

    private static IEnumerable<string> Released(ConcreteType type, string? state, bool awaits)
    {
        var own = DropInsertion.DroppableStorage(type).Select(slot => DropInsertion.StorageDrop(slot, state, awaits));
        if(type is not StructType)
        {
            return own;
        }

        var chain = new List<ConcreteType>();
        for(var current = ((type.BaseType as ConstructedType)?.Definition ?? type.BaseType) as StructType;
            current is not null && !ReferenceEquals(current, type) && !chain.Contains(current);
            current = ((current.BaseType as ConstructedType)?.Definition ?? current.BaseType) as StructType)
        {
            chain.Insert(0, current);
        }

        return chain.SelectMany(DropInsertion.DroppableStorage).Select(slot => DropInsertion.StorageDrop(slot, state)).Concat(own);
    }

    public static void ReportUnshared(ConcreteType type, DiagnosticBag diagnostics)
    {
        if(DropInsertion.UnsharedDrop(type) is { } unshared && type.DeclarationNode is { } node)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnsharedDrop, node, null, Declared(type), Declared(unshared));
        }
    }

    private static TypeValue Declared(ConcreteType type)
    {
        var name = TypeDisplay.Mist(type);
        return DiagnosticSnapshot.Type(type, type.TypeParametersList.Count == 0 ? name : $"{name}<{string.Join(", ", type.TypeParametersList.Select(parameter => parameter.Name))}>");
    }
}