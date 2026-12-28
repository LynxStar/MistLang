using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Declarations;

internal sealed partial class CloseDeclarations
{
    private IEnumerable<ClosedType> Views(ClosedType concrete)
    {
        return concrete.IsView ? [] : declarations.Values.Where(candidate =>
            candidate.IsView && ConversionFacts.ImplementsView(concrete.Type, candidate.Type));
    }

    private void ReachViewBody(ClosedSignature signature, ClosingPath? path)
    {
        if(signature.Key.Declaration is not MemberBody { Automatic: true })
        {
            pending.Enqueue((signature, path));
        }
    }

    private void ReachViewSlot(ref Admission? refusal, ClosedType view, ClosedSignature signature, ClosingPath? path)
    {
        var key = signature.Key;
        if(key.Declaration is Constructor)
        {
            pending.Enqueue((signature, path));
            if(!view.InstantiatedView)
            {
                declarations[view.Type] = view with { InstantiatedView = true };
                foreach(var slot in signatures.Where(slot => ClosingComparison.Copy.Equals(slot.Signature.Key.Owner, view.Type)))
                {
                    ReachViewBody(slot.Signature, path);
                }

                foreach(var field in view.Fields)
                {
                    if(field.Initializer is { } initializer)
                    {
                        Reach(ref refusal, initializer, path);
                    }
                }
            }

            return;
        }

        if(key.Declaration.Modifiers is { IsStatic: true } or { IsRef: true }
            || key.Declaration.ParametersList.Where((p, i) =>
                ProgramFacts.Passing(p, signature.Parameters[i]) != ArgumentPassing.Value).Any())
        {
            throw new UnsupportedConstructException($"generic view member {key.Declaration.Name}");
        }

        signatures.Add(new SignatureOnly(signature, null));
        if(view.InstantiatedView)
        {
            ReachViewBody(signature, path);
        }

        foreach(var concrete in declarations.Values.Where(type =>
            !type.IsView && ConversionFacts.ImplementsView(type.Type, view.Type)).ToArray())
        {
            Reach(ref refusal, key with { Owner = concrete.Type }, path);
        }
    }
}