using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeNameEmitter
{
    [ThreadStatic]
    private static Func<AnonymousType, string>? anonymousParameter;

    public static void DeclareResult(IMistType type, string result, CSharpWriter writer)
    {
        type = Closed(type);
        if(!AnonymousReach.Mentions(type))
        {
            writer.WriteLine($"{Emit(type)} {result};");
            return;
        }

        // The unreachable branch provides the shape for C# inference without evaluating an arm or constructing a value.
        writer.WriteLine($"var {result} = true ? default! : {TypeWitness(type, writer)};");
    }

    private static string TypeWitness(IMistType type, CSharpWriter writer)
    {
        if(type is AnonymousType anonymous)
        {
            var fields = anonymous.Fields.Select(field => $"{IdentifierSpelling.Of(field.Name)} = {TypeWitness(field.Type, writer)}");
            return $"new {{ {string.Join(", ", fields)} }}";
        }

        var parameters = new Dictionary<AnonymousType, string>();
        var outer = anonymousParameter;
        string spelling;
        try
        {
            anonymousParameter = shape =>
            {
                if(!parameters.TryGetValue(shape, out var parameter))
                {
                    parameter = BodyEmitter.TemporaryName();
                    parameters.Add(shape, parameter);
                }

                return parameter;
            };
            spelling = Emit(type);
        }
        finally
        {
            anonymousParameter = outer;
        }

        if(parameters.Count == 0)
        {
            return IsOptionalReference(type) ? $"default({spelling})" : $"default({spelling})!";
        }

        var witness = BodyEmitter.TemporaryName();
        var arguments = string.Join(", ", parameters.Values.Select(parameter => $"{parameter} {BodyEmitter.TemporaryName()}"));
        var constraints = string.Join(" ", parameters.Values.Select(parameter => $"where {parameter} : class"));
        var values = string.Join(", ", parameters.Keys.Select(shape => TypeWitness(shape, writer)));
        writer.WriteLine($"static {spelling} {witness}<{string.Join(", ", parameters.Values)}>({arguments}) {constraints} => default!;");
        return $"{witness}({values})";
    }

    private static bool IsOptionalReference(IMistType type)
    {
        return OptionalUnion.InnerType(Closed(type)) is { } payload && !IsValueKind(payload);
    }
}