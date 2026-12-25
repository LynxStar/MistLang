using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ResultTagProvenanceTests
{
    private readonly ResultModel shapes = new();
    private readonly LocalVariable result;
    private readonly LocalVariable other;
    private int line = 10;

    public ResultTagProvenanceTests()
    {
        result = Received("result");
        other = Received("other");
    }

    [Theory]
    [InlineData("result", true)]
    [InlineData("other", false)]
    public void AFalseTagRefusesIdentityOnlyForTheTestedResult(string read, bool refused)
    {
        var identity = Identity(Payload(read == "result" ? result : other));

        Judge(refused ? [identity] : [], new IfStatement(Not(Tag(result)), Block(new ExpressionStatement(identity)), null));
    }

    [Fact]
    public void ATrueTagAdmitsTheBranchItProvesAndItsElseBranchIsRefused()
    {
        var succeeded = Identity(Payload(result));
        var failed = Identity(Payload(result));

        Judge([failed], new IfStatement(Tag(result), Block(new ExpressionStatement(succeeded)), Block(new ExpressionStatement(failed))));
    }

    [Fact]
    public void AFailureThatLeavesLetsOnlySuccessPastTheTest()
    {
        var failed = Identity(Payload(result));

        Judge([failed], new IfStatement(Tag(result), Block(new ReturnStatement(null, null)), null), new ExpressionStatement(failed));
    }

    [Fact]
    public void ABranchJoinEndsTheProof()
    {
        var joined = Identity(Payload(result));

        Judge([], new IfStatement(Not(Tag(result)), Block(), null), new ExpressionStatement(joined));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReassignmentEndsTheProofOfTheNameButNotOfAnEarlierAlias(bool readsAlias)
    {
        var alias = new LocalVariable("alias", result.Type);
        var identity = Identity(Payload(readsAlias ? alias : result));
        var renewed = new AssignmentExpression(Node(), Read(result), Read(other), result.Type);

        Judge(readsAlias ? [identity] : [],
            new LocalDeclarationStatement(alias, Read(result)),
            new IfStatement(Not(Tag(result)), Block(new ExpressionStatement(renewed), new ExpressionStatement(identity)), null));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ATestSettlesAPayloadCopiedBeforeItUntilTheCopyIsRewritten(bool rewritten, bool refused)
    {
        var copy = new LocalVariable("copy", shapes.Integer);
        var identity = Identity(Read(copy));
        var store = new AssignmentExpression(Node(), Read(copy), Literal(shapes.Integer, 1L), shapes.Integer);

        Judge(refused ? [identity] : [],
            new LocalDeclarationStatement(copy, Payload(result)),
            new IfStatement(Not(Tag(result)), rewritten ? Block(new ExpressionStatement(store), new ExpressionStatement(identity)) : Block(new ExpressionStatement(identity)), null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATagDecidesAPayloadPatternThatEitherCaseMatches(bool succeeded)
    {
        var error = new LocalVariable("error", shapes.Integer) { IsKnownResultError = true };
        var identity = Identity(Read(error));
        Expression tag = succeeded ? Tag(result) : Not(Tag(result));

        var matched = new IsPatternExpression(Node(), Payload(result), new TypeTestPattern(Node(), shapes.Integer, error, shapes.Integer), shapes.Boolean);

        Judge(succeeded ? [] : [identity], new IfStatement(matched, Block(new IfStatement(tag, Block(new ExpressionStatement(identity)), null)), null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosureKeepsTheProofUnlessItsCaptureIsWrittenLater(bool rewritten)
    {
        var identity = Identity(Payload(result));
        var function = shapes.Built.Interner.GetOrCreateFunctionType([], shapes.Integer);
        var closure = new LocalDeclarationStatement(new LocalVariable("later", function), new LambdaExpression(Node(), [], identity, null, false, function));
        var renewed = new ExpressionStatement(new AssignmentExpression(Node(), Read(result), Read(other), result.Type));

        Judge(rewritten ? [] : [identity], new IfStatement(Not(Tag(result)), rewritten ? Block(closure, renewed) : Block(closure), null));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    public void ALocalFunctionUsesItsEntryProofRegardlessOfDeclarationPlacement(bool declaredFirst, bool converted, bool succeeded)
    {
        var identity = Identity(Payload(result));
        var function = new Method("ReadPayload", shapes.Integer, [], default) { Body = Block(new ReturnStatement(identity, shapes.Integer)) };
        var declaration = new LocalFunctionStatement(function, []);
        var guard = new IfStatement(succeeded ? Not(Tag(result)) : Tag(result), Block(new ReturnStatement(null, null)), null);
        var entry = new ExpressionStatement(Enter(function, converted));
        var exit = new ReturnStatement(null, null);

        Judge(succeeded ? [] : [identity], declaredFirst ? [declaration, guard, entry, exit] : [guard, entry, exit, declaration]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALocalFunctionJoinsAllActualEntries(bool converted)
    {
        var identity = Identity(Payload(result));
        var function = new Method("ReadPayload", shapes.Integer, [], default) { Body = Block(new ReturnStatement(identity, shapes.Integer)) };

        Judge([], new LocalFunctionStatement(function, []),
            new IfStatement(Tag(result), Block(new ExpressionStatement(Enter(function, converted))), Block(new ExpressionStatement(Enter(function, converted)))));
    }

    [Fact]
    public void AnUnenteredLocalFunctionUsesItsDeclarationProof()
    {
        var identity = Identity(Payload(result));
        var function = new Method("ReadPayload", shapes.Integer, [], default) { Body = Block(new ReturnStatement(identity, shapes.Integer)) };

        Judge([identity], new IfStatement(Not(Tag(result)), Block(new LocalFunctionStatement(function, [])), null));
    }

    private Expression Enter(Method function, bool converted)
    {
        return converted
            ? new FunctionReferenceExpression(Node(), null, function, shapes.Built.Interner.GetOrCreateFunctionType([], shapes.Integer))
            : new InvocationExpression(Node(), new MethodReferenceExpression(Node(), function), [], shapes.Integer, function, []);
    }

    private void Judge(IReadOnlyList<ResultIdentityExpression> refused, params Statement[] body)
    {
        var findings = shapes.Built.Analyze(new ResultAnalyzer(), Block(body));

        Assert.All(findings, finding => Assert.Equal(ProgramAnalysisDiagnostics.ResultErrorIsNotIdentity.Number, finding.Number));
        Assert.Equal(refused.Select(identity => DiagnosticHelper.ResolveLocation(identity.Node).Location), findings.Select(finding => finding.Location));
    }

    private LocalVariable Received(string name)
    {
        var type = shapes.Result(shapes.Integer, shapes.Integer);
        return new LocalVariable(name, type) { Parameter = new Parameter(name, type) };
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private MemberAccessExpression Tag(LocalVariable tested)
    {
        var shape = ResultTypes.Of(tested.Type)!;
        return new MemberAccessExpression(Node(), Read(tested), "IsSuccess", shapes.Boolean, member: new PropertyResult(shape.TagProperty, shape.Type, []));
    }

    private MemberAccessExpression Payload(LocalVariable held)
    {
        var shape = ResultTypes.Of(held.Type)!;
        return new MemberAccessExpression(Node(), Read(held), "Value", shapes.Integer, member: new PropertyResult(shape.ValueProperty, shape.Type, []));
    }

    private UnaryExpression Not(Expression operand)
    {
        return new UnaryExpression(Node(), UnaryOperatorKind.LogicalNot, operand, shapes.Boolean);
    }

    private ResultIdentityExpression Identity(Expression operand)
    {
        return new ResultIdentityExpression(Node(line++), operand);
    }
}