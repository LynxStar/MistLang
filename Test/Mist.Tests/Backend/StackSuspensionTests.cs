using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StackSuspensionTests
{
    private readonly FrameFragments f = new();
    private readonly Method slow;
    private readonly Method both;
    private readonly LocalVariable span;

    public StackSuspensionTests()
    {
        slow = new Method("Slow", f.Integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        both = new Method("Both", f.Integer, [new Parameter("s", f.Span), new Parameter("n", f.Integer)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        span = Local("s", f.Span);
        f.SpanDefinition.FieldsList.Add(new Field("length", f.Integer, OwnershipKind.Unrestricted, default) { DeclaringType = f.SpanDefinition });
    }

    [Theory]
    [InlineData("read after the await", "read after the await")]
    [InlineData("held as an earlier argument", "evaluated before the await")]
    [InlineData("target of the awaited value", "evaluated before the await")]
    [InlineData("iterated by a loop that awaits", "loop that iterates it")]
    [InlineData("read in the next round", "read after the await")]
    public void ASpanThatMustSurviveAnImplicitAwaitIsRefusedAtTheUse(string shape, string reason)
    {
        Statement[] use = shape switch
        {
            "read after the await" => [Run(Slow()), Run(Ref(span, 37))],
            "held as an earlier argument" => [Run(Call(both, null, 0, Ref(span, 37), Slow()))],
            "target of the awaited value" => [Run(Assign(f.Element(Ref(span, 37)), Slow()))],
            "iterated by a loop that awaits" =>
                [new ForEachStatement(Local("x", f.Integer), Ref(span, 37), HandBuiltModel.Block(Run(Slow())))],
            _ => [new WhileStatement(HandBuiltModel.Literal(f.Model.Type("Boolean")), HandBuiltModel.Block(Run(Ref(span, 37)), Run(Slow())))],
        };

        var diagnostic = Assert.Single(Judge([Declare(span, f.Stackalloc()), .. use]));

        Assert.Equal(BackendDiagnostics.StackValueAcrossAwait.Number, diagnostic.Number);
        Assert.Contains("keep 's' across an await", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(reason, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("finished before the await")]
    [InlineData("assigned again after the await")]
    [InlineData("evaluated after the await and never before")]
    [InlineData("left by the round that awaits")]
    public void ASpanNoAwaitSeparatesFromItsUseIsAdmitted(string shape)
    {
        Statement[] body = shape switch
        {
            "finished before the await" => [Declare(span, f.Stackalloc()), Run(Ref(span)), Run(Slow())],
            "assigned again after the await" =>
                [Declare(span, f.Stackalloc()), Run(Slow()), Run(Assign(Ref(span), f.Stackalloc())), Run(Ref(span))],
            "evaluated after the await and never before" => [Run(Slow()), Declare(span, f.Stackalloc()), Run(Ref(span))],
            _ => [Declare(span, f.Stackalloc()), new ForEachStatement(Local("x", f.Integer), Ref(span), HandBuiltModel.Block(Return(Slow())))],
        };

        Assert.Empty(Judge(body));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheFieldsReadAfterTheAwaitNeedAssigningAgain(bool assigned)
    {
        var holder = Local("h", f.Holder);
        Statement[] rewrite = assigned ? [Run(Assign(Member(Ref(holder), f.Data), f.Stackalloc()))] : [];
        var found = Judge([Declare(holder, f.NewHolder(f.Stackalloc())), Run(Slow()), .. rewrite, Run(Member(Ref(holder), f.Data, 37))]);

        Assert.Equal(assigned ? 0 : 1, found.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefStructWithNoFieldsIsHeldWhole(bool assigned)
    {
        var empty = HandBuiltModel.Struct("Marker");
        empty.Modifiers = new MemberModifiers { IsRef = true };
        var marker = Local("m", empty);
        var fresh = HandBuiltModel.Literal(empty);
        Statement[] rewrite = assigned ? [Run(Assign(Ref(marker), fresh))] : [];

        Assert.Equal(assigned ? 0 : 1, Judge([Declare(marker, fresh), Run(Slow()), .. rewrite, Run(Ref(marker, 37))]).Count);
    }

    private InvocationExpression Slow()
    {
        return Call(slow, null, 0);
    }

    private IReadOnlyList<Diagnostic> Judge(params Statement[] body)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        f.Box.MethodsList.AddRange([slow, both, new Method("Use", f.Integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box, Body = HandBuiltModel.Block(body) }]);
        unit.Types.Add(f.Box);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(slow);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();

        Assert.Equal(StackSuspensions.Refused(f.Model.Model, diagnostics), diagnostics.HasErrors);
        return diagnostics.ToImmutableArray();
    }
}