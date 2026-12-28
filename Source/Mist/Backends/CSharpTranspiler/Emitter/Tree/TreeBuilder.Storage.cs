using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private CsNew StorageInstance(Construct creation, IReadOnlyList<string> fields)
    {
        var shape = representation.Layouts[creation.Type].Constructors.Single(item => item.Fields.SequenceEqual(fields));
        return new CsNew(InstanceType(creation.Type), StorageArguments(shape, Arguments(creation.Arguments)));
    }

    private static ImmutableArray<CsExpression> StorageArguments(StorageConstructor shape, IEnumerable<CsExpression> values)
    {
        return [.. shape.Signature.Parameters.Take(shape.Tags).Select(tag => new CsDefault(tag)), .. values];
    }

    internal static CsMethod StorageMethod(StorageConstructor shape, IReadOnlyDictionary<string, CsField> storage)
    {
        var parameters = Parameters(shape.Signature);
        CsVariable argument(string name)
        {
            return new CsVariable(parameters[shape.Tags + shape.Fields.IndexOf(name)]);
        }

        var chain = shape.Base is { } parent
            ? new CsDelegation(parent.Signature, StorageArguments(parent, parent.Fields.Select(argument))) : null;
        var writes = shape.Fields.Where(storage.ContainsKey).Select(name =>
            new CsAssign(new CsMember(new CsThis(), storage[name].Property?.Storage ?? name), argument(name)));
        return new CsMethod(Accessibility.Internal, shape.Signature, parameters, chain, new CsBlock([.. writes]));
    }

    private static CsMethod InitializeInstance(CsMethod method, CsAssign[] initial)
    {
        if(method.Signature is not { Result: null, Static: false })
        {
            return method;
        }

        var steps = method.Body.Statements;
        var chain = steps.OfType<CsDelegation>().FirstOrDefault();
        if(chain?.Target.Owner == method.Signature.Owner)
        {
            return method;
        }

        var start = chain is null ? 0 : steps.IndexOf(chain) + 1;
        return method with { Body = new CsBlock(steps.InsertRange(start, initial)) };
    }
}