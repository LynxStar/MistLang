using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
        IReadOnlyList<Parameter> parameters, DiagnosticBag diagnostics, Func<Parameter, string>? spell = null, Method? method = null, bool valueClosing = false)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        if(parameters.Count == 0)
        {
            return "";
        }

        var parts = new List<string>(parameters.Count);
        foreach(var parameter in parameters)
        {
            var type = SpelledType(parameter, NativeSlotNullability.Declares(parameter));
            var passing = RefKeywords.For(parameter.Modifier.IsRef, parameter.Modifier.IsReadonly);
            if(valueClosing && LendingConvention.HasValueClosing(parameter))
            {
                passing = "";
            }
            else if(AsyncLentLocations.TakesCell(method, parameter))
            {
                AsyncLentLocations.CheckCellType(method!, parameter, diagnostics);
                type = AsyncLentLocations.CellType(type);
                passing = "";
            }
            else if(LendingConvention.ByLocation(parameter))
            {
                passing = "scoped ref ";
            }

            parts.Add(AttributeEmitter.Inline(parameter.DeclaredAttributesList, diagnostics) + passing + Collects(parameter)
                + $"{type} {spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name)}");
        }

        foreach(var parameter in parameters.Where(slot => TakesAccessor(method, slot)))
        {
            LifetimeLowering.RequireAccessor();
            parts.Add($"global::MistLender<{TypeNameEmitter.Emit(parameter.Type)}> {Accessor(parameter)} = null!");
        }

        return string.Join(", ", parts);
    }

    internal static bool TakesAccessor(Method? method, Parameter parameter)
    {
        return method is { ReturnType: IFunctionType } and not (Operator or CastOperator) && LendingConvention.AllowsPrivateCopy(parameter)
            && !AsyncPromotion.EmitsAsync(method) && !RefStructs.Is(parameter.Type)
            && !method.ParametersList.Exists(slot => slot.IsFlattened);
    }

    internal static string Accessor(Parameter parameter)
    {
        return IdentifierSpelling.Generated("__lend", parameter.Name);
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