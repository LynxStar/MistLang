using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal static class SignatureModifiers
{
    public static bool ReadonlyReceiver(MethodKey key, Func<Method, bool>? inferred)
    {
        return TypeClasses.Declaration(key.Owner) is StructType owner && !TypeLayout.ReadonlyType(owner)
            && key.Declaration is not Constructor && !key.Declaration.Modifiers.IsStatic
            && key.Declaration.DeclaringBlock is null && (inferred?.Invoke(key.Declaration) ?? key.Declaration.Modifiers.IsReadonly);
    }

    public static bool Collection(ClosedSignature signature)
    {
        var method = signature.Key.Declaration;
        var receiver = ProgramFacts.ExtensionReceiver(method) is null ? 0 : 1;
        return method.ParametersList is [.., { IsFlattened: true, Modifier.IsRef: false }]
            && signature.Parameters.Length == method.ParametersList.Count + receiver
            && ParamsCollection.ElementOf(signature.Parameters[^1]) is not null;
    }
}