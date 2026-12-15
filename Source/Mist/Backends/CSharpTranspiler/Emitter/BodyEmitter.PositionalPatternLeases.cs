using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private readonly record struct PatternLocationBinding(LocalVariable Local, IMistType Type, string Path);

    private static IEnumerable<PatternLocationBinding> PositionalLocationBindings(Pattern pattern, IMistType source, string path)
    {
        if(path.Length > 0 && pattern.Binding is { } binding)
        {
            yield return new PatternLocationBinding(binding, source, path);
        }

        var nested = pattern switch
        {
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(part => PositionalLocationBindings(part, source, path)),
            TuplePattern { OpenPack: null, TestedType: null, MovesScrutinee: false } tuple
                when TypeNameEmitter.TupleSlots(source) is { } slots && slots.Count == tuple.Elements.Count =>
                tuple.Elements.SelectMany((part, i) => PositionalLocationBindings(part, slots[i], path + "." + ValueTupleNesting.Path(i))),
            _ => [],
        };

        foreach(var location in nested)
        {
            yield return location;
        }
    }
}