using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ClrCatchEmitter
{
    public static void Emit(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(call.CatchAdapter is not { } adapter || call.Arguments.Count == 0
            || DelegateShape.Of(TypeNameEmitter.Closed(call.Arguments[0].Type)) is not { } function)
        {
            writer.Append(Unsupported(call, diagnostics));
            return;
        }

        var inputs = ClrCatchArguments.Prepare(call);
        var prepared = BodyEmitter.TemporaryName();
        var inputTypes = new List<IMistType> { function };
        var arguments = new List<string>();
        foreach(var input in inputs.Skip(1))
        {
            var name = $"{prepared}.Item{inputTypes.Count + 1}";
            if(input.Spread)
            {
                inputTypes.Add(input.Type);
                arguments.AddRange(Enumerable.Range(0, input.Width).Select(i => $"{name}.Item{i + 1}"));
            }
            else
            {
                inputTypes.Add(function.ParameterTypes[arguments.Count]);
                arguments.Add(name);
            }
        }

        var preparedType = inputTypes.Count == 1 ? TypeNameEmitter.Emit(function) : $"({string.Join(", ", inputTypes.Select(TypeNameEmitter.Emit))})";
        var signature = $"{preparedType}, {TypeNameEmitter.Emit(call.Type)}";
        var operation = inputTypes.Count == 1 ? prepared : $"{prepared}.Item1";
        var invocation = $"{operation}({string.Join(", ", arguments)})";

        // Passing prepared values into the adapter leaves their evaluation outside its try, including for async adapters.
        writer.Append($"(({TypeNames.Of("System.Func")}<{signature}>)({(adapter.Awaits ? "async " : "")}({prepared}) =>");
        writer.AppendLine();
        WriteAdapter(writer, invocation, adapter.Result, adapter.Awaits);

        writer.Append(inputs.Count == 1 ? "))(" : "))((");
        for(var i = 0; i < inputs.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            BodyEmitter.EmitCoerced(inputs[i].Value, inputTypes[i], writer, diagnostics);
        }

        writer.Append(inputs.Count == 1 ? ")" : "))");
    }

    public static string Reference(FunctionReferenceExpression reference, DiagnosticBag diagnostics)
    {
        if(reference.CatchAdapter is not { } adapter
            || TypeNameEmitter.Closed(reference.Type) is not IFunctionType { ParameterTypes.Count: > 0 } delegateType
            || DelegateShape.Of(delegateType.ParameterTypes[0]) is null)
        {
            return Unsupported(reference, diagnostics);
        }

        var operation = BodyEmitter.TemporaryName();
        var arguments = Enumerable.Range(0, delegateType.ParameterTypes.Count - 1).Select(_ => BodyEmitter.TemporaryName()).ToList();
        var invocation = $"{operation}({string.Join(", ", arguments)})";
        var parameters = string.Join(", ", new[] { operation }.Concat(arguments));

        var writer = new CSharpWriter();
        writer.Append($"(({TypeNameEmitter.Emit(reference.Type)})({(adapter.Awaits ? "async " : "")}({parameters}) =>");
        writer.AppendLine();
        WriteAdapter(writer, invocation, adapter.Result, adapter.Awaits);
        writer.Append("))");

        return writer.ToString();
    }

    private static string Unsupported(Expression expression, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnsupportedExpression, expression.Node, null);
        return "/* unsupported: CLR Catch */";
    }

    private static void WriteAdapter(CSharpWriter writer, string invocation, ResultTypes result, bool awaits)
    {
        var resultName = TypeNameEmitter.Emit(result.Type);
        var returnsVoid = OptionalUnion.IsVoid(TypeNameEmitter.Closed(result.Success));
        using(writer.Block())
        {
            writer.WriteLine("try");
            using(writer.Block())
            {
                var value = awaits ? $"await {invocation}" : invocation;
                if(returnsVoid)
                {
                    writer.WriteLine($"{value};");
                    writer.WriteLine($"return {resultName}.Success({TypeNames.Of("Standard.Void")}.Instance);");
                }
                else
                {
                    writer.WriteLine($"return {resultName}.Success({value});");
                }
            }

            var error = BodyEmitter.TemporaryName();
            writer.WriteLine($"catch ({TypeNames.Of("System.Exception")} {error})");
            using(writer.Block())
            {
                writer.WriteLine($"return {resultName}.Failure({error});");
            }
        }
    }
}