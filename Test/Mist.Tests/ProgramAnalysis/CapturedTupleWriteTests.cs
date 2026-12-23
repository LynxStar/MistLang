// Purity Requirement 16.4: a pure function reads a captured variable only when nothing can assign it after the capture.
// A captured tuple is asked about its elements, and what an object it holds stores is not part of it.

using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CapturedTupleWriteTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType bag = HandBuiltModel.Class("Bag");
    private readonly ClassType host = HandBuiltModel.Class("Host");
    private readonly Field count;
    private readonly LocalVariable tuple;

    public CapturedTupleWriteTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        count = new Field("Count", integer, default, default) { DeclaringType = bag };
        bag.FieldsList.Add(count);
        tuple = new LocalVariable("t", model.Interner.GetOrCreateTupleType([integer, bag]));
    }

    [Theory]
    [InlineData("an element written after", true)]
    [InlineData("an element written on one path after", true)]
    [InlineData("an element written before in the same loop", true)]
    [InlineData("an element lent after to a method that writes it", true)]
    [InlineData("an element written after through a reference", true)]
    [InlineData("a function that writes an element called after", true)]
    [InlineData("a function that writes an element kept before", true)]
    [InlineData("an element written before", false)]
    [InlineData("an element of a new variable written each time round a loop", false)]
    [InlineData("an element lent after to a method that reads it", false)]
    [InlineData("a function that writes an element called before", false)]
    [InlineData("a function that writes an element called before and declared after", false)]
    [InlineData("a field of an object it holds written after", false)]
    [InlineData("nothing written", false)]
    public void APureLambdaReadsACapturedTupleOnlyWhenNothingCanWriteItAfterTheCapture(string form, bool refused)
    {
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Name(tuple), null, false, model.Interner.GetOrCreateFunctionType([], tuple.Type, isPure: true));

        var findings = model.Analyze(new PurityAnalyzer(), HandBuiltModel.Block(Around(form, new ExpressionStatement(lambda))), [bag, host]);

        Assert.Equal(refused ? ["MIST0138"] : [], findings.Select(finding => finding.Number.Value));
        Assert.All(findings, finding => Assert.Contains("captured variable 't'", finding.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("an element written after", true)]
    [InlineData("an element written before", false)]
    public void APureLocalFunctionIsHeldToTheSame(string form, bool refused)
    {
        var function = new Method("G", tuple.Type, [], new MemberModifiers { IsPure = true }) { Body = HandBuiltModel.Block(new ReturnStatement(Name(tuple), tuple.Type)) };
        var used = new ExpressionStatement(new FunctionReferenceExpression(HandBuiltModel.Node(), null, function, model.Interner.GetOrCreateFunctionType([], tuple.Type)));

        var findings = model.Analyze(new PurityAnalyzer(), HandBuiltModel.Block([new LocalFunctionStatement(function, []), .. Around(form, used)]), [bag, host]);

        Assert.Equal(refused ? ["MIST0138"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("an element written after", true)]
    [InlineData("an element written before", false)]
    public void AnUnmarkedLocalFunctionConvertsToAPureFunctionTypeOnlyWhenNothingCanWriteWhatItCaptured(string form, bool refused)
    {
        var function = new Method("G", tuple.Type, [], default) { Body = HandBuiltModel.Block(new ReturnStatement(Name(tuple), tuple.Type)) };
        var converted = new ExpressionStatement(
            new FunctionReferenceExpression(HandBuiltModel.Node(), null, function, model.Interner.GetOrCreateFunctionType([], tuple.Type, isPure: true)));

        var findings = model.Analyze(new PurityAnalyzer(), HandBuiltModel.Block([new LocalFunctionStatement(function, []), .. Around(form, converted)]), [bag, host]);

        Assert.Equal(refused ? ["MIST0142"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("declared before the write and called after it", false)]
    [InlineData("called before and after the write", true)]
    [InlineData("writes before it captures and is called once", false)]
    [InlineData("writes before it captures and is called twice", true)]
    [InlineData("writes before it captures and is called in a loop", true)]
    [InlineData("writes before it captures and is called by another function once", false)]
    [InlineData("writes after it captures", true)]
    public void ALocalFunctionCapturesTheTupleEachTimeItRuns(string form, bool refused)
    {
        var declared = new LocalDeclarationStatement(tuple, new DefaultExpression(HandBuiltModel.Node(), tuple.Type));
        var capture = new ExpressionStatement(PureLambda(Name(tuple), tuple.Type));
        Statement[] body = form switch
        {
            _ when form.StartsWith("writes before", StringComparison.Ordinal) => [Write(), capture],
            "writes after it captures" => [capture, Write()],
            _ => [capture],
        };
        var capturing = new Method("W", model.Type("Void"), [], default) { Body = HandBuiltModel.Block(body) };
        var outer = new Method("O", model.Type("Void"), [], default) { Body = HandBuiltModel.Block(Call(capturing)) };
        Statement[] around = form switch
        {
            "declared before the write and called after it" => [Write(), Call(capturing)],
            "called before and after the write" => [Call(capturing), Write(), Call(capturing)],
            "writes before it captures and is called twice" => [Call(capturing), Call(capturing)],
            "writes before it captures and is called in a loop" =>
                [new WhileStatement(Name(new LocalVariable("again", model.Type("Boolean"))), HandBuiltModel.Block(Call(capturing)))],
            "writes before it captures and is called by another function once" => [new LocalFunctionStatement(outer, []), Call(outer)],
            _ => [Call(capturing)],
        };

        var findings = model.Analyze(new PurityAnalyzer(), HandBuiltModel.Block([declared, new LocalFunctionStatement(capturing, []), .. around]), [bag, host]);

        Assert.Equal(refused ? ["MIST0138"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadInsideNestedPureLambdasIsReportedOnce(bool reassigned)
    {
        var inner = PureLambda(Name(tuple), tuple.Type);
        var middle = PureLambda(inner, inner.Type);
        var declared = new LocalDeclarationStatement(tuple, new DefaultExpression(HandBuiltModel.Node(), tuple.Type));
        var whole = new ExpressionStatement(
            new AssignmentExpression(HandBuiltModel.Node(), Name(tuple), new DefaultExpression(HandBuiltModel.Node(), tuple.Type), tuple.Type));

        var findings = model.Analyze(
            new PurityAnalyzer(), HandBuiltModel.Block([declared, new ExpressionStatement(PureLambda(middle, middle.Type)), .. reassigned ? [whole] : Array.Empty<Statement>(), Write()]), [bag, host]);

        Assert.Equal("MIST0138", Assert.Single(findings).Number.Value);
    }

    private LambdaExpression PureLambda(Expression result, IMistType type)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, model.Interner.GetOrCreateFunctionType([], type, isPure: true));
    }

    private Statement[] Around(string form, Statement capture)
    {
        var declared = new LocalDeclarationStatement(tuple, new DefaultExpression(HandBuiltModel.Node(), tuple.Type));
        var again = new LocalVariable("again", model.Type("Boolean"));
        var element = new LocalVariable("r", integer) { IsRef = true };
        var writer = new Method("W", model.Type("Void"), [], default) { Body = HandBuiltModel.Block(Write()) };
        var kept = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Write()), false, model.Interner.GetOrCreateFunctionType([], model.Type("Void")));

        return form switch
        {
            "an element written after" => [declared, capture, Write()],
            "an element written on one path after" => [declared, capture, new IfStatement(Name(again), HandBuiltModel.Block(Write()), null)],
            "an element written before in the same loop" => [declared, new WhileStatement(Name(again), HandBuiltModel.Block(Write(), capture))],
            "an element lent after to a method that writes it" => [declared, capture, Lend(writes: true)],
            "an element written after through a reference" => [declared, new LocalDeclarationStatement(element, Element(0)), capture, Set(Name(element))],
            "a function that writes an element called after" => [declared, new LocalFunctionStatement(writer, []), capture, Call(writer)],
            "a function that writes an element kept before" => [declared, new ExpressionStatement(kept), capture],
            "an element written before" => [declared, Write(), capture],
            "an element of a new variable written each time round a loop" => [new WhileStatement(Name(again), HandBuiltModel.Block(declared, Write(), capture))],
            "an element lent after to a method that reads it" => [declared, capture, Lend(writes: false)],
            "a function that writes an element called before" => [declared, new LocalFunctionStatement(writer, []), Call(writer), capture],
            "a function that writes an element called before and declared after" => [declared, Call(writer), capture, new LocalFunctionStatement(writer, [])],
            "a field of an object it holds written after" => [declared, capture, Set(Access(Element(1), count))],
            "nothing written" => [declared, capture, new ExpressionStatement(Element(0))],
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }

    private ExpressionStatement Write()
    {
        return Set(Element(0));
    }

    private ExpressionStatement Set(Expression target)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 4L), integer));
    }

    private ExpressionStatement Lend(bool writes)
    {
        var parameter = new Parameter("given", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var given = Name(new LocalVariable("given", integer) { Parameter = parameter, IsRef = true });
        var method = new Method("Use", integer, [parameter], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(writes ? Set(given) : new ExpressionStatement(given)),
            DeclaringType = host,
        };
        return new ExpressionStatement(new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [Element(0)], integer, method, [integer])
        {
            WrittenRef = [true],
        });
    }

    private static ExpressionStatement Call(Method function)
    {
        return new ExpressionStatement(
            new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], function.ReturnType, function, []));
    }

    private MemberAccessExpression Element(int index)
    {
        return Access(Name(tuple), ((TupleType)tuple.Type).PositionalFields[index]);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static LocalReferenceExpression Name(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}