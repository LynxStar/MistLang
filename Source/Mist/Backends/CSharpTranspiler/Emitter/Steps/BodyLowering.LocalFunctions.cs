using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private static bool IsLocalFunction(Method method)
    {
        return method is { DeclaringType: null, DeclaringBlock: null, Body: not null };
    }

    private LoweredLocal FunctionName(Method declaration)
    {
        if(locals.TryGetValue(declaration, out var local))
        {
            return local;
        }

        if(declaration.TypeParametersList.Count > 0)
        {
            throw new UnsupportedConstructException("local function with an open closing");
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

    private void DeclareFunction(StepScope frame, LocalFunctionStatement statement)
    {
        var declaration = statement.Function;
        var name = FunctionName(declaration);
        var parameters = new List<LoweredLocal>();
        foreach(var (index, parameter) in declaration.ParametersList.Index())
        {
            CheckParameter(parameter);
            var type = Close(parameter.Type);
            var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter) { Passing = ProgramFacts.Passing(parameter, type) };
            locals[parameter] = local;
            locals[statement.Parameters[index]] = local;
            parameters.Add(local);
        }

        var body = (Block)facts.Content.Of(statement).Activation!.Body!;
        var function = Function(frame, declaration, parameters, Delivered(declaration), nested =>
        {
            BindContexts(declaration);
            LowerStatements(nested, body.Statements);
        });
        Emit(new Declare(statement, name, new MakeFunction(statement, function, name.Type)));
    }
}