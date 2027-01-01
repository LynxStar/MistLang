using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal static class SignatureNullability
{
    internal static ILookup<MethodKey, Method> Slots(ClosedProgram program)
    {
        var contracts = program.Declarations.SelectMany(type => type.Table.Bindings)
            .Where(binding => TypeClasses.NativeContract(binding.Slot.Owner))
            .Select(binding => (binding.Target, Slot: binding.Slot.Declaration));
        var overrides = program.Declarations.SelectMany(type => type.Overrides
            .Where(pair => pair is { Key: Method, Value: Method })
            .Select(pair => (Target: new MethodKey((Method)pair.Key, type.Type, []), Slot: (Method)pair.Value)));
        return contracts.Concat(overrides).ToLookup(pair => pair.Target, pair => pair.Slot);
    }

    internal static CsType Parameter(IMistType type, CsType storage, int index, Method declaration, IEnumerable<Method> slots)
    {
        bool nullable(Method method)
        {
            return index < method.ParametersList.Count && method.ParametersList[index] is { ClrDeclaresNullable: true, Modifier.IsRef: false };
        }

        return (nullable(declaration) || slots.Any(nullable)) && Representation.Holds(type) == Held.ByReference
            ? storage.NullableReference() : storage;
    }
}