using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Writes the value a <c>with</c> installs into <paramref name="bound"/> and answers the type it holds there: the box a
    /// context binding already holds, a value filed under a union key entered into that union, since a reader casts to the key
    /// it asks for, or the value itself, boxed where the context holds it in place.
    /// </summary>
    private static IMistType EmitInstalled(
        WithBlockStatement withBlock, string bound, bool located, string? keyed, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(CellEmitter.Reinstalled(withBlock) is { } box)
        {
            writer.WriteLine($"object {bound} = {LocalNames.Of(box)};");
            return withBlock.Value.Type;
        }

        if(!located && keyed is null && UnionMembers.Of(withBlock.KeyType) is not null)
        {
            EmitSequenced(withBlock.Value, $"{TypeNameEmitter.Emit(withBlock.KeyType)} {bound} = ", writer, diagnostics, slot: withBlock.KeyType);
            return withBlock.KeyType;
        }

        EmitSequenced(withBlock.Value, located ? $"object {bound} = " : $"var {bound} = ", writer, diagnostics);
        return withBlock.Value.Type;
    }
}