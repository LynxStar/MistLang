using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ParameterEmitter
{
    /// <param name="spell">
    /// The name each parameter is declared under, where it is not its own: a local function's
    /// parameter may have been renamed apart from an enclosing local, and the body's references were
    /// renamed with it. A method's parameters are spelled as written.
    /// </param>
    public static string Emit(
        IReadOnlyList<Parameter> parameters, DiagnosticBag diagnostics, Func<Parameter, string>? spell = null)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        if(parameters.Count == 0)
        {
            return "";
        }

        var parts = new List<string>(parameters.Count);
        foreach(var parameter in parameters)
        {
            var name = spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name);
            if(PendingTasks.InCell(parameter))
            {
                parts.Add(AttributeEmitter.Inline(parameter.DeclaredAttributesList, diagnostics) + $"{CellEmitter.Type(parameter.Type)} {name}");
                continue;
            }

            parts.Add(
                AttributeEmitter.Inline(parameter.DeclaredAttributesList, diagnostics)
                + (LendingConvention.ByLocation(parameter) ? "scoped ref " : PendingTasks.ByValue(parameter) ? "" : RefKeywords.For(parameter.Modifier.IsRef, parameter.Modifier.IsReadonly))
                + Collects(parameter)
                + $"{SpelledType(parameter, NativeSlotNullability.Declares(parameter))} {name}");
        }

        return string.Join(", ", parts);
    }

    internal static string SpelledType(Parameter parameter, bool slotDeclaresNullable)
    {
        var closed = TypeNameEmitter.Closed(parameter.Type);

        if(slotDeclaresNullable && !parameter.Modifier.IsRef)
        {
            if(TypeNameEmitter.IsReferenceKind(closed))
            {
                return TypeNameEmitter.EmitOptional(closed);
            }

            if(closed is TypeParameter && !TypeNameEmitter.IsValueKind(closed) && !TypeNameEmitter.IsOblivious())
            {
                return $"{TypeNameEmitter.Emit(parameter.Type)}?";
            }
        }

        return TypeNameEmitter.Emit(parameter.Type);
    }

    /// <summary>
    /// The C# <c>params</c> modifier, for the homogeneous form alone. A value PACK is flattened too
    /// but collects into a tuple, which C# cannot declare that way -- the call site packs its
    /// arguments instead, so declaring it would make the same list flatten twice.
    /// <para>
    /// Position is not checked here. That a params array comes last is a rule of the LANGUAGE --
    /// see <see cref="ProgramModelDiagnostics.ParamsArrayNotLast"/> -- so a
    /// declaration reaching emission has already satisfied it.
    /// </para>
    /// </summary>
    private static string Collects(Parameter parameter)
    {
        return parameter.IsFlattened && parameter.Type is not (TupleType or NamedTupleType)
            ? "params "
            : "";
    }
}