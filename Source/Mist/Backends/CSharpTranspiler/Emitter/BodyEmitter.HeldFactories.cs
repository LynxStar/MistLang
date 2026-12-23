using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static (string Text, IReadOnlyList<string> Values) FromKey(IMistType product, Func<int, string> item, Func<string> render)
    {
        var enclosing = storedValues;
        var stored = new Dictionary<IMistType, string>(ReferenceEqualityComparer.Instance);
        var values = new List<string>();

        foreach(var (slot, argument) in KeyedValues(product))
        {
            if(stored.TryAdd(argument, item(values.Count)))
            {
                values.Add($"({SlotRoutes.Keyword(slot)})({ReadValue(argument, EmissionDiagnostics.Ambient, FactoryCapture)})");
            }
        }

        storedValues = stored;

        try
        {
            return (render(), values);
        }
        finally
        {
            storedValues = enclosing;
        }
    }

    private static IEnumerable<SlotCapture> HeldCaptures(IMistType element)
    {
        return StructStamp.Refused(element).SelectMany(supply => KeyedValues(supply.Named)).Select(keyed => keyed.Argument)
            .OfType<CapturedValue>().Select(captured => captured.Capture);
    }

    private static IEnumerable<(TypeParameter Slot, IMistType Argument)> KeyedValues(IMistType product)
    {
        var layout = new WitnessLayout();
        layout.Walk(product);

        foreach(var part in layout.Parts)
        {
            if(part is { Slot: { } slot, Argument: CapturedValue or LiftedType or TypeParameter { IsDependent: true } })
            {
                yield return (slot, part.Argument);
            }
        }
    }
}