using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static readonly CsNamed CultureType = new("System.Globalization", "CultureInfo");
    private static readonly CsMember InvariantCulture = new(new CsTypeName(CultureType), "InvariantCulture");

    private readonly OrderedDictionary<string, CsMethod> invariantMethods = [];

    private CsCall StandardCall(MethodKey key, CsSignature signature, CsMember target, CsCall call)
    {
        if(key.Declaration.DeclaringType?.Assembly.Kind != MistAssemblyKind.Standard)
        {
            return call;
        }

        return (key.Declaration.DeclaringType.NamespaceName, key.Declaration.DeclaringType.Name, target.Name) switch
        {
            ("Standard", "String", "ToUpper" or "ToLower") => call with { Target = target with { Name = target.Name + "Invariant" } },
            ("Standard", "Convert", "ToInt32") => call with { Arguments = call.Arguments.Add(InvariantCulture) },
            ("Standard", "Console", "WriteLine" or "Write") when call.Arguments is [var value] && signature.Parameters[0].RuntimeType != TextType =>
                call with { Arguments = [InvariantText(value)] },
            ("Standard", _, "Sort") when call.Arguments.IsEmpty => InvariantCall("Sort", target, new CsNamed("System", "Action"), new CsVoid(),
                action => new CsEvaluate(new CsCall(action, []))),
            _ => call,
        };
    }

    private CsCall InvariantText(CsExpression value)
    {
        return InvariantCall("Format", value, ObjectType, TextType, input =>
            new CsReturn(new CsCall(new CsMember(new CsTypeName(new CsNamed("System", "Convert")), "ToString"), [input, InvariantCulture])));
    }

    private CsCall InvariantCall(string name, CsExpression input, CsType parameter, CsType result, Func<CsVariable, CsStatement> work)
    {
        if(!invariantMethods.ContainsKey(name))
        {
            var signature = new CsSignature(representation.Text, name, result, true, [parameter]);
            var parameters = Parameters(signature);
            var current = new CsMember(new CsTypeName(CultureType), "CurrentCulture");
            var saved = new CsLocal("saved", CultureType, false);
            var body = new CsBlock([
                new CsDeclarationStatement(saved, current),
                new CsTry(new CsBlock([new CsAssign(current, InvariantCulture), work(new CsVariable(parameters[0]))]),
                    new CsBlock([new CsAssign(current, new CsVariable(saved))]))]);
            invariantMethods.Add(name, new CsMethod(Accessibility.Internal, signature, parameters, null, body));
        }

        return new CsCall(new CsMember(new CsTypeName(representation.Text), name), [input]);
    }

    private CsMethod WrapperText(CsNamed owner, string field)
    {
        var signature = new CsSignature(owner, "ToString", TextType, false, []);
        var text = InvariantText(new CsMember(new CsThis(), field));
        return new CsMethod(Accessibility.Public, signature, [], null, new CsBlock([new CsReturn(text)]), Override: true);
    }

    private CsFile TextFile()
    {
        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(representation.Text, Accessibility.Internal,
            CsKind.Class, true, false, [], [], [.. invariantMethods.Values]));
    }
}