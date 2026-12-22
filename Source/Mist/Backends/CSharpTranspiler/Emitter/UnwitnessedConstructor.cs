using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The constructor CLR code finds on a type that takes a closing witness only on account of array lengths: the declared
/// one without the witness, passing the shared witness, which holds no length. Every construction Mist writes passes a
/// witness, and the lower priority keeps such a call from choosing this one where a parameter would admit the witness.
/// </summary>
internal static class UnwitnessedConstructor
{
    public static void Emit(
        ConcreteType? type, string modifiers, string name, IEnumerable<string> parameters, IEnumerable<string> arguments, CSharpWriter writer, string? marker = null)
    {
        if(!ClosingWitnesses.ConstructsPlain(type))
        {
            return;
        }

        var witnesses = ClosingWitnesses.Stored(type).Select(parameter => $"{ClosingWitnesses.Type(parameter)}.Plain");
        var supplied = marker is null ? witnesses : witnesses.Prepend(marker);

        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.OverloadResolutionPriority")}(-1)]");
        writer.WriteLine($"{modifiers}{name}({string.Join(", ", parameters)}) : this({string.Join(", ", supplied.Concat(arguments))})");

        using(writer.Block())
        {
        }

        writer.WriteBlankLine();
    }
}