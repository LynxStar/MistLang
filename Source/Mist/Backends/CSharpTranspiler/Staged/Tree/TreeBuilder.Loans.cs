using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static CsLocal ParameterLocal(string name, CsType type, ArgumentPassing passing, ImmutableArray<CsType> parts, Held storage = default)
    {
        return new CsLocal(name, type, false)
        {
            Storage = storage,
            Passing = parts.IsEmpty ? passing : ArgumentPassing.Value,
            Loans = [.. parts.Select(part => new CsLocal(name + "Part", part, false) { Passing = ArgumentPassing.Reference })],
        };
    }

    private IEnumerable<CsExpression> Expand(LoweredArgument argument, bool supplied)
    {
        var source = argument.Value;
        var parts = ProgramFacts.LentParts(argument.Parameter, argument.Slot);
        if(parts.Count == 0)
        {
            yield return supplied && representation.Analysis.WaitingFunctions.Contains(source.Type)
                ? Callback(source) : Argument(Value(source), argument.Passing);
            yield break;
        }

        var slot = TypeClasses.Unaliased(argument.Slot);
        var whole = Defaultability.ClosingComparer.Equals(slot, TypeClasses.Unaliased(source.Type));
        var optional = representation.Optionals.GetValueOrDefault(slot);
        var value = Value(source);
        yield return whole ? value : optional?.Present(value)
            ?? new CsNew(representation.Types[slot], [TagOf(source.Type), new CsCast(ObjectType, value)]);
        foreach(var (index, part) in parts.Index())
        {
            var location = whole ? Address(source, value, optional, part, index)
                : Defaultability.ClosingComparer.Equals(part, source.Type) ? value : Missing(representation.Types[part]);
            yield return new CsReference(location, ArgumentPassing.Reference);
        }
    }

    private CsExpression Address(Operand source, CsExpression value, OptionalStorage? optional, IMistType part, int index)
    {
        if(source is LocalPlace local && Local(local.Local).Loans is { Length: > 0 } loans)
        {
            return new CsVariable(loans[index]);
        }

        if(optional is not null)
        {
            return optional.Unwrap(value);
        }

        var type = representation.Types[part];
        var payload = new CsMember(value, "Payload");
        return new CsChoose(new CsIs(payload, type), UnsafeCall("Unbox", type, [payload]), Missing(type));
    }

    private static CsExpression Missing(CsType type)
    {
        return UnsafeCall("NullRef", type, []);
    }

    private static CsCall UnsafeCall(string name, CsType type, ImmutableArray<CsExpression> arguments)
    {
        var runtime = new CsTypeName(new CsNamed("System.Runtime.CompilerServices", "Unsafe"));
        return new CsCall(new CsMember(runtime, name) { TypeArguments = [type] }, arguments);
    }
}