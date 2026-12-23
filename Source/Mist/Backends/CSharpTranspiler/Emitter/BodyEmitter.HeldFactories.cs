using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static (string Text, IReadOnlyList<string> Values) FromKey(IMistType product, Func<int, int, string> item, Func<string> render)
    {
        var enclosing = storedValues;
        var keyed = KeyedValues(product).DistinctBy(value => value.Argument, ReferenceEqualityComparer.Instance).ToList();
        var values = keyed.ConvertAll(value => $"({SlotRoutes.Keyword(value.Slot)})({ReadValue(value.Argument, EmissionDiagnostics.Ambient, FactoryCapture)})");
        storedValues = new Dictionary<IMistType, string>(ReferenceEqualityComparer.Instance);

        foreach(var (index, value) in keyed.Index())
        {
            storedValues.Add(value.Argument, item(index, keyed.Count));
        }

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