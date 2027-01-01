using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySpecFragments
{
    public IReadOnlyList<Diagnostic> ShapeSlot(MemberModifiers answering, Block body)
    {
        var shape = Contract("Shape");
        _ = Method(shape, "Area", Integer, Pure, null);
        var square = Implementer("Square", shape, declared: true);
        _ = Method(square, "Area", Integer, answering, body);
        return model.Analyze(new ConformanceAnalyzer(), types: [shape, square]);
    }

    public IReadOnlyList<Diagnostic> SinkSlot(MemberModifiers answering, Func<Field, LocalVariable, Block> body)
    {
        var sink = Contract("Sink");
        _ = Method(sink, "Add", unit, Local, null, Input("n", Integer));
        var bucket = Implementer("Bucket", sink, declared: true);
        var count = Field(bucket, "Count", Integer);
        var n = Input("n", Integer);
        _ = Method(bucket, "Add", unit, answering, body(count, n), n);
        return model.Analyze(new ConformanceAnalyzer(), types: [sink, bucket]);
    }

    public IReadOnlyList<Diagnostic> TestedAgainstAPureFunctionType()
    {
        var o = Variable("o", model.Type("Object"));
        var reader = Function(pure: true, Integer);
        var test = new IsPatternExpression(Node(), Ref(o), new TypeTestPattern(Node(37), reader, Variable("r", reader)), boolean);
        return model.Analyze(new PatternAnalyzer(), test);
    }

    public IReadOnlyList<Diagnostic> ConvertedAsAPureFunctionType()
    {
        var o = Variable("o", model.Type("Object"));
        var reader = Function(pure: true, Integer);
        var converted = new AsExpression(Node(37), Ref(o), reader, AsConversionKind.Narrowing, null, reader);
        return model.Analyze(new CastAnalyzer(), converted);
    }

    public IReadOnlyList<Diagnostic> CastToAPureFunctionType()
    {
        var o = Variable("o", model.Type("Object"));
        var reader = Function(pure: true, Integer);
        var cast = new CastExpression(Node(37), Ref(o), reader, [], reader);
        return model.Analyze(new CastAnalyzer(), cast);
    }

    public IReadOnlyList<Diagnostic> TestedForItsOwnType()
    {
        var reader = Function(pure: true, Integer);
        var p = Variable("p", reader);
        var test = new IsPatternExpression(Node(), Ref(p), new TypeTestPattern(Node(37), reader, Variable("q", reader)), boolean);
        return model.Analyze(new PatternAnalyzer(), test);
    }
}