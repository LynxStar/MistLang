using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private static IEnumerable<CsMethod> Forwarders(Forwarder forward)
    {
        if(forward.Implicit && forward.Slot.Owner is not CsConstructed { Definition.Namespace: "System.Collections.Generic" })
        {
            yield break;
        }

        var slot = forward.Slot with { Attributes = [] };
        var method = Forward(forward with { Slot = slot });
        if(slot.Accessor is { } contractSlot)
        {
            yield return PropertyMethod(method, contractSlot with
            {
                Setter = contractSlot.WriteOnly ? forward.Target : forward.Setter,
                IndexerName = null,
                Attributes = [],
            });
            yield break;
        }

        if(slot.Owner is not CsConstructed { Definition.Namespace: "System.Collections.Generic" } contract)
        {
            yield return method;
            yield break;
        }

        var cursor = new CsNamed("System.Collections", "IEnumerator");
        switch(contract.Definition.Name, slot.Name)
        {
            case ("IEnumerable", "GetEnumerator"):
                if(!forward.Implicit)
                {
                    yield return method;
                }

                yield return method with { Implements = new CsNamed("System.Collections", "IEnumerable"), Signature = slot with { Result = cursor } };
                break;
            case ("IEnumerator", "Current"):
                if(!forward.Implicit)
                {
                    yield return method;
                }

                yield return method with { Implements = cursor, Signature = slot with { Result = ObjectType } };
                break;
            case ("IEnumerator", "MoveNext"):
                if(!forward.Implicit)
                {
                    yield return method with { Implements = cursor };
                }

                yield return new CsMethod(Accessibility.Public, slot with { Name = "Reset", Result = new CsVoid() }, [], null,
                    new CsBlock([new CsThrow(new CsNamed("System", "NotSupportedException"))]), Implements: cursor);
                yield return new CsMethod(Accessibility.Public, slot with { Name = "Dispose", Result = new CsVoid() }, [], null,
                    new CsBlock([]), Implements: new CsNamed("System", "IDisposable"));
                break;
            default:
                if(!forward.Implicit)
                {
                    yield return method;
                }

                break;
        }
    }
}