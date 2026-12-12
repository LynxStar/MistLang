using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ParamsCollectionEmissionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("Array<,>", false, false, "params int[] xs")]
    [InlineData("Array<,>", true, false, "params int[]? xs")]
    [InlineData("List<>", false, false, "params global::System.Collections.Generic.List<int> xs")]
    [InlineData("IEnumerable<>", false, false, "params global::System.Collections.Generic.IEnumerable<int> xs")]
    [InlineData("ReadOnlySpan<,>", false, false, "params global::System.ReadOnlySpan<int> xs")]
    [InlineData("List<>", false, true, "string head, params global::System.Collections.Generic.List<int> xs")]
    public void AParamsCollectionIsDeclaredWithTheCSharpModifier(string definition, bool optional, bool headed, string expected)
    {
        var integer = built.Type("Int32");
        var collection = built.Type(definition);
        collection.Modifiers = new MemberModifiers { IsIntrinsic = true };
        IReadOnlyList<IMistType> arguments = definition.EndsWith("<,>", StringComparison.Ordinal) ? [integer, new UnknownValueType(integer)] : [integer];
        var closed = new ConstructedType(collection, arguments);
        IMistType type = optional ? new UnionType([closed, built.Type("Void")]) : closed;
        var values = new Parameter("xs", type) { IsFlattened = true };
        Parameter[] parameters = headed ? [new Parameter("head", built.Type("String")), values] : [values];
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, ParameterEmitter.Emit(parameters, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}