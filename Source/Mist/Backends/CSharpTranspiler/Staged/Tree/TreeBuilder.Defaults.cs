using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static readonly CsNamed DefaultTag = new("System", "ValueTuple");

    private CsNew DefaultInstance(Construct creation)
    {
        var shape = representation.Layouts[creation.Type].Default!;
        return new CsNew(InstanceType(creation.Type), [.. Enumerable.Repeat(new CsDefault(DefaultTag), shape.Tags), .. Arguments(creation.Arguments)]);
    }

    private static CsMethod StorageConstructor(CsNamed owner, DefaultConstructor shape, IEnumerable<CsField> fields)
    {
        var storage = fields.ToDictionary(field => field.Name);
        var signature = new CsSignature(owner, owner.Name, null, false,
            [.. Enumerable.Repeat(DefaultTag, shape.Tags), .. shape.Fields.Select(name => storage[name].Type)]);
        var parameters = Parameters(signature);
        var writes = shape.Fields.Select((name, index) => new CsAssign(new CsMember(new CsThis(), storage[name].Property?.Storage ?? name), new CsVariable(parameters[index + shape.Tags])));
        return new CsMethod(Accessibility.Internal, signature, parameters, null, new CsBlock([.. writes]));
    }
}