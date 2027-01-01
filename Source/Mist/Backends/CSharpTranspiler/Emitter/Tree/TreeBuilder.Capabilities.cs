using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private CsMember Runtime(string name, string operation)
    {
        return new CsMember(new CsTypeName(new CsNamed(representation.Capabilities.Name, name)), operation);
    }

    private CsExpression AdaptCapability(Call call, CsSignature method, CsMember target, CsCall invocation)
    {
        var arguments = invocation.Arguments;
        switch(method.Adaptation)
        {
            case CallAdaptation.ParseNumber:
                var owner = Backing(call.Target.Owner)?.Type ?? call.Target.Owner;
                return new CsCall(Runtime("NumericParsing", "Parse" + owner.Name), arguments);

            case CallAdaptation.TextIndex:
                return new CsCall(Runtime("ArrayOperations", "Index"), [invocation]);

            case CallAdaptation.TextComparison:
                var comparison = new CsTypeName(new CsNamed("System", "StringComparison"));
                return invocation with { Arguments = arguments.Add(new CsMember(comparison, "InvariantCulture")) };

            case CallAdaptation.TextSequence:
                var values = new CsCall(Runtime("TextOperations", "Strings"), [arguments[^1]]);
                return new CsCall(target with { TypeArguments = [] }, arguments.SetItem(arguments.Length - 1, values));

            case CallAdaptation.TextFormat:
                var provider = new CsCall(Runtime("TextOperations", "Provider"), [arguments[0]]);
                return invocation with { Arguments = arguments.SetItem(0, provider) };

            default:
                return AdaptText(method.Adaptation, target, invocation);
        }
    }

    private static CsLambda Map(CsType input, Func<CsVariable, CsExpression> convert)
    {
        var parameter = new CsLocal("item", input, false);
        return new CsLambda([parameter], new CsBlock([new CsReturn(convert(new CsVariable(parameter)))]), false);
    }

    private CsExpression WrapClone(Call call, CsExpression result)
    {
        if(Backing(call.Type) is not null)
        {
            return new CsNew(representation.Types[call.Type], [result]);
        }

        var element = TypeClasses.Payload(call.Type) ?? TypeClasses.ArrayElement(call.Type);
        if(element is null || Backing(element) is not { } field)
        {
            return result;
        }

        var source = representation.Types[field.Type];
        var clone = representation.Types[element];
        var convert = Map(source, item => new CsNew(clone, [item]));
        var helper = TypeClasses.ArrayElement(call.Type) is not null
            ? new CsMember(new CsTypeName(new CsNamed("System", "Array")), "ConvertAll")
            : Runtime("NumericParsing", "Wrap");
        return new CsCall(helper with { TypeArguments = [source, clone] }, [result, convert]);
    }

    private CsExpression ArrayCall(Call call, CsMember target)
    {
        var arguments = Arguments(call.Arguments, true).Insert(0, target.Receiver);
        var method = Runtime("ArrayOperations", target.Name);
        if(target.Name != "Find")
        {
            return new CsCall(method, arguments);
        }

        var element = TypeClasses.ArrayElement(call.Target.Owner)!;
        var input = Representation.Stored(representation.Types[element]);
        var result = Representation.Stored(representation.Types[call.Type]);
        var type = TypeClasses.Unaliased(call.Type);
        var union = Union(type) ? (UnionType)type : null;
        var (present, absent) = FindResult(input, result, union, representation.Optionals.GetValueOrDefault(type));
        return new CsCall(method with { TypeArguments = [input, result] }, [.. arguments, present, absent]);
    }

    internal static (CsLambda Present, CsExpression Absent) FindResult(CsType input, CsType result, UnionType? union, OptionalStorage? optional)
    {
        var same = Representation.SameType(input, result);
        if(union is not null)
        {
            var unit = union.Constituents.First(OptionalUnion.IsVoid);
            var convert = Map(input, item => same ? item : new CsNew(result, [new CsMember(item, "Tag"), new CsMember(item, "Payload")]));
            return (convert, new CsNew(result, [TagOf(unit), new CsDefault(ObjectType)]));
        }

        var present = optional is not null && !same ? Map(input, optional.Present) : Map(input, item => item);
        return (present, new CsDefault(result));
    }
}