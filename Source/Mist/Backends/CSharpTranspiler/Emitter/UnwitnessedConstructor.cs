using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The constructor CLR code finds on a type that takes a closing witness only on account of array lengths: the declared
/// one without the witness, passing the shared witness, which holds no length. It alone carries the declared
/// accessibility and attributes, because a library that reflects over constructors chooses by both, and the one that
/// takes the witness (<see cref="Hidden"/>) keeps only the attributes the C# compiler reads at a construction. Every
/// construction Mist writes passes a witness, and the lower priority keeps such a call from choosing this one where a
/// parameter would admit the witness.
/// </summary>
internal static class UnwitnessedConstructor
{
    private const string Priority = "System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute";

    private static readonly HashSet<string> CompilerReadNames =
    [
        Priority,
        "System.ObsoleteAttribute",
        "System.Diagnostics.CodeAnalysis.ExperimentalAttribute",
        "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute",
    ];

    public static string LowerPriority => $"[{TypeNames.Attribute("System.Runtime.CompilerServices.OverloadResolutionPriority")}(-1)]";

    public static string Hidden(ConcreteType? type, string modifiers)
    {
        return !ClosingWitnesses.ConstructsPlain(type) ? modifiers : modifiers switch
        {
            "public " => "internal ",
            "protected " => "private protected ",
            _ => modifiers,
        };
    }

    public static IReadOnlyList<DeclaredAttribute> CompilerRead(IReadOnlyList<DeclaredAttribute> attributes)
    {
        return [.. attributes.Where(attribute => CompilerReadNames.Contains(attribute.AttributeType.FullyQualifiedName))];
    }

    public static void Emit(
        ConcreteType? type, string modifiers, string name, IEnumerable<string> parameters, IEnumerable<string> arguments, CSharpWriter writer,
        DiagnosticBag diagnostics, string? marker = null, IReadOnlyList<DeclaredAttribute>? attributes = null)
    {
        if(!ClosingWitnesses.ConstructsPlain(type))
        {
            return;
        }

        AttributeEmitter.EmitLines([.. (attributes ?? []).Where(attribute => attribute.AttributeType.FullyQualifiedName != Priority)], writer, diagnostics);
        var witnesses = ClosingWitnesses.Stored(type).Select(parameter => $"{ClosingWitnesses.Type(parameter)}.Plain");
        var supplied = marker is null ? witnesses : witnesses.Prepend(marker);

        writer.WriteLine(LowerPriority);
        writer.WriteLine($"{modifiers}{name}({string.Join(", ", parameters)}) : this({string.Join(", ", supplied.Concat(arguments))})");

        using(writer.Block())
        {
        }

        writer.WriteBlankLine();
    }
}