using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Declarations;

internal sealed partial class CloseDeclarations
{
    private IEnumerable<ClosedType> Views(ClosedType concrete)
    {
        return concrete.IsView ? [] : declarations.Values.Where(candidate =>
            candidate.IsView && ConversionFacts.ImplementsView(concrete.Type, candidate.Type));
    }

    private void ReachViewSlot(ClosedType view, ClosedSignature signature)
    {
        var key = signature.Key;
        if(key.Declaration.Modifiers is { IsStatic: true } or { IsRef: true }
            || key.Declaration is Constructor || key.Declaration.ParametersList.Where((p, i) =>
                ProgramFacts.Passing(p, signature.Parameters[i]) != ArgumentPassing.Value).Any())
        {
            throw new UnsupportedConstructException($"generic view member {key.Declaration.Name}");
        }

        signatures.Add(new SignatureOnly(signature, null));
        foreach(var concrete in declarations.Values.Where(type =>
            !type.IsView && ConversionFacts.ImplementsView(type.Type, view.Type)).ToArray())
        {
            Reach(key with { Owner = concrete.Type });
        }
    }
}