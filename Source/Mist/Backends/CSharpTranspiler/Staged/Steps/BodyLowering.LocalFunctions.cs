using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private LoweredLocal FunctionName(Method declaration)
    {
        if(locals.TryGetValue(declaration, out var local))
        {
            return local;
        }

        if(declaration.TypeParametersList.Count > 0 || declaration.ContextBindingsList.Count > 0 || declaration.Modifiers.IsRef)
        {
            throw new UnsupportedConstructException("local function with a closing, context or reference return");
        }

        var type = new FunctionType([.. declaration.ParametersList.Select(parameter => Close(parameter.Type))], Close(declaration.ReturnType));
        local = new LoweredLocal(declaration.Name, type, LoweredLocalKind.Declared, declaration);
        locals.Add(declaration, local);
        return local;
    }

    private Constant FunctionTarget(object site, Method declaration)
    {
        var name = FunctionName(declaration);
        return new Constant(site, name, name.Type, ConstantKind.LocalFunction);
    }

    private void DeclareFunction(LocalFunctionStatement statement)
    {
        var declaration = statement.Function;
        var name = FunctionName(declaration);
        var parameters = new List<LoweredLocal>();
        foreach(var (index, parameter) in declaration.ParametersList.Index())
        {
            CheckParameter(parameter);
            var type = Close(parameter.Type);
            var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter) { Passing = Passing(parameter, type) };
            locals[parameter] = local;
            locals[statement.Parameters[index]] = local;
            parameters.Add(local);
        }

        var body = (Block)facts.Content.Of(statement).Activation!.Body!;
        var result = Close(declaration.ReturnType);
        if(declaration.Modifiers.IsAsync)
        {
            result = TypeClasses.Awaited(result) ?? result;
        }

        var function = Function(declaration, parameters, result, () => LowerStatements(body.Statements));
        Emit(new Declare(statement, name, new MakeFunction(statement, function, name.Type)));
    }
}