using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ParameterEmitter
{
    /// <param name="spell">
    /// The name each parameter is declared under, where it is not its own: a local function's
    /// parameter may have been renamed apart from an enclosing local, and the body's references were
    /// renamed with it.
    /// </param>
    public static string Emit(
        IReadOnlyList<Parameter> parameters, DiagnosticBag diagnostics, Func<Parameter, string>? spell = null,
        Method? method = null, bool isIndexer = false, bool trackConstruction = false, bool acceptsNull = false,
        IReadOnlyDictionary<Parameter, string>? erased = null, bool collects = true)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        if(parameters.Count == 0)
        {
            return "";
        }

        var parts = new List<string>(parameters.Count);
        foreach(var parameter in parameters)
        {
            var type = erased?.GetValueOrDefault(parameter) ?? SpelledType(parameter, acceptsNull || NativeSlotNullability.Declares(parameter));
            if(AsyncLentLocations.TakesCell(method, parameter))
            {
                AsyncLentLocations.CheckCellType(method!, parameter, diagnostics);
            }
            else if(!isIndexer && BorrowMarker.Name(parameter, method) is { } marker)
            {
                BorrowMarker.Used = true;
                parts.Add($"{BorrowMarker.Type} {marker}");
            }

            (var passing, type) = Passed(parameter, method, type, isIndexer, erased?.ContainsKey(parameter) == true);
            parts.Add(AttributeEmitter.Inline(parameter.DeclaredAttributesList, diagnostics) + passing + (erased?.ContainsKey(parameter) == true ? "" : Collects(parameter, collects))
                + $"{type} {spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name)}");
            if(trackConstruction && ConstructionLowering.RefParameter(parameter) is { } flag)
            {
                var scope = method is not null && (method.Modifiers.IsRef || ReachesRefStruct(method)) ? "scoped " : "";
                parts.Add($"{scope}ref {ConstructionLowering.Runtime()}.State {flag}");
            }
        }

        return string.Join(", ", parts);
    }

    public static IReadOnlyList<string> Signature(Method method)
    {
        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        using var signing = TypeNameEmitter.Signing();
        var parts = new List<string>(method.ParametersList.Count);
        foreach(var parameter in method.ParametersList)
        {
            if(BorrowMarker.Name(parameter, method) is not null)
            {
                parts.Add(BorrowMarker.Type);
            }

            var (passing, type) = Passed(parameter, method, SpelledType(parameter, slotDeclaresNullable: false), isIndexer: false);
            parts.Add(passing.Contains("ref ", StringComparison.Ordinal) ? $"ref {type}" : type);
        }

        return parts;
    }

    private static (string Passing, string Type) Passed(Parameter parameter, Method? method, string type, bool isIndexer, bool isErased = false)
    {
        if(AsyncLentLocations.TakesCell(method, parameter))
        {
            return ("", BodyEmitter.AsyncLoanProjection.Of(method, parameter)?.Type() ?? AsyncLentLocations.CellType(type));
        }

        if(!isIndexer && !isErased && BorrowedCarrier.PassesLoan(parameter, method))
        {
            return (GenericReadonlyLoan.CanReturn(parameter, method!) ? "" : "scoped ", GenericReadonlyLoan.Applies(parameter, method)
                ? GenericReadonlyLoan.Type(parameter.Type)
                : BorrowedCarrier.Type(parameter.Type, BorrowedCarrier.IsReadonly(parameter)));
        }

        return (!isIndexer && ArgumentKeywords.BorrowsByRef(parameter, method)
            ? "scoped ref " : RefKeywords.For(parameter.Modifier.IsRef, parameter.Modifier.IsReadonly), type);
    }

    private static bool ReachesRefStruct(Method method)
    {
        return RefStructs.Is(TypeNameEmitter.Closed(method.ReturnType))
            || method.DeclaringType is StructType { IsRef: true }
            || method.ParametersList.Exists(parameter => parameter.Modifier is { IsRef: true, IsReadonly: false }
                && RefStructs.Is(TypeNameEmitter.Closed(parameter.Type)));
    }

    internal static string SpelledType(Parameter parameter, bool slotDeclaresNullable)
    {
        var closed = TypeNameEmitter.Closed(parameter.Type);

        if(slotDeclaresNullable && !parameter.Modifier.IsRef)
        {
            if(TypeNameEmitter.IsReferenceKind(closed))
            {
                return TypeNameEmitter.EmitOptionalSlot(parameter.Type);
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
    private static string Collects(Parameter parameter, bool collects)
    {
        return !parameter.IsFlattened || parameter.Type is TupleType or NamedTupleType ? ""
            : collects ? "params "
            : RefStructs.Is(parameter.Type) ? "scoped "
            : "";
    }
}