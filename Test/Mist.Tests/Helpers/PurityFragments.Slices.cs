using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    private (ClassType Strip, CountedSlice Read) Strip(bool impureSlice, bool impureCount)
    {
        var strip = HandBuiltModel.Class("Strip");
        _ = PureConstructor(strip);
        var count = new Property("Count", Integer, Public)
        {
            DeclaringType = strip,
            Getter = impureCount
                ? new PropertyAccessor { Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(Integer, 2L), Integer)) }
                : new PropertyAccessor { IsAuto = true },
        };
        strip.PropertiesList.Add(count);
        var start = Input("start", Integer);
        var length = Input("length", Integer);
        var body = impureSlice
            ? HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Ref(length), Integer))
            : Returning(Ref(length));
        var slice = Method(strip, "Slice", Integer, impureSlice ? Public : Pure, body, start, length);
        return (strip, new CountedSlice(count, null, slice));
    }

    private IndexExpression Sliced(Expression receiver, CountedSlice read)
    {
        var range = new RangeExpression(Node(), Literal(Integer, 0L), Literal(Integer, 1L), model.Type("Range"));
        return new IndexExpression(Node(37), receiver, range, Integer) { Slice = read };
    }

    public IReadOnlyList<Diagnostic> SliceRead(IProgramAnalyzer analyzer, MemberModifiers scope, bool impureSlice, bool impureCount)
    {
        var (strip, read) = Strip(impureSlice, impureCount);
        var s = new LocalVariable("s", strip);
        var cut = Method(probe, "Cut", Integer, scope, HandBuiltModel.Block(
            new LocalDeclarationStatement(s, Fresh(strip)),
            new ReturnStatement(Sliced(Ref(s), read), Integer)));
        return Judge(analyzer, cut);
    }

    public IReadOnlyList<Diagnostic> SliceMatch(IProgramAnalyzer analyzer, MemberModifiers scope)
    {
        var (strip, read) = Strip(impureSlice: true, impureCount: false);
        var s = new LocalVariable("s", strip);
        var middle = new ListPatternElement(new CatchAllPattern(Node(37), Integer, new LocalVariable("middle", Integer)), IsSlice: true, Integer);
        var pattern = new ListPattern(Node(37), [middle], strip) { Slice = read };
        var matches = Method(probe, "Matches", boolean, scope, HandBuiltModel.Block(
            new LocalDeclarationStatement(s, Fresh(strip)),
            new ReturnStatement(new IsPatternExpression(Node(), Ref(s), pattern, boolean), boolean)));
        return Judge(analyzer, matches);
    }

    public IReadOnlyList<Diagnostic> ReadonlyParameterSliced()
    {
        var (strip, read) = Strip(impureSlice: true, impureCount: false);
        var s = new LocalVariable("s", strip) { Parameter = new Parameter("s", strip, new ParameterModifier(true, false, OwnershipKind.Unrestricted)) };
        var cut = Method(probe, "Cut", Integer, Static, Returning(Sliced(Ref(s), read)), s);
        return Judge(new ReadonlyAnalyzer(), cut);
    }
}