using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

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
            var body = InvariantBody(work(new CsVariable(parameters[0])));
            invariantMethods.Add(name, new CsMethod(Accessibility.Internal, signature, parameters, null, body));
        }

        return new CsCall(new CsMember(new CsTypeName(representation.Text), name), [input]);
    }

    internal static CsBlock InvariantBody(CsStatement work)
    {
        var current = new CsMember(new CsTypeName(CultureType), "CurrentCulture");
        var saved = new CsLocal("saved", CultureType, false);
        return new CsBlock([
            new CsDeclarationStatement(saved, current),
            new CsTry(new CsBlock([new CsAssign(current, InvariantCulture), work]),
                new CsBlock([new CsAssign(current, new CsVariable(saved))]))]);
    }

    internal static CsExpression ClosingText(ConstructedType closing, Func<IMistType, CsType> represent)
    {
        var declaration = (StructType)closing.Definition;
        var name = MistType.StripArity(declaration.FullyQualifiedName);
        var arguments = declaration.TypeParametersList.Zip(closing.TypeArguments)
            .Where(pair => !pair.First.IsDependent).Select(pair => pair.Second).ToArray();
        if(arguments.Length == 0)
        {
            return new CsLiteral(name, TextType);
        }

        CsExpression text = new CsLiteral($"{name}`{arguments.Length}[", TextType);
        foreach(var (index, argument) in arguments.Index())
        {
            if(index > 0)
            {
                text = new CsBinary(CsBinaryKind.Add, text, new CsLiteral(",", TextType));
            }

            text = new CsBinary(CsBinaryKind.Add, text, new CsTypeOf(represent(argument)));
        }

        return new CsBinary(CsBinaryKind.Add, text, new CsLiteral("]", TextType));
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