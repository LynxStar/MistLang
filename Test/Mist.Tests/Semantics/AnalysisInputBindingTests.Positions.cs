using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class AnalysisInputBindingTests
{
    [Fact]
    public void ANestedLambdaKeepsTheOuterParameterDistinctFromAnOutsideCapture()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var syntax = ParsedSyntax.Statement("func<int, int> g = static x => { func<int, int> h = y => y + x; return h(1); };");

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var outer = Assert.IsType<LambdaExpression>(declaration.Initializer);
        Assert.True(outer.IsStatic);
        var declarationOfInner = Assert.IsType<LocalDeclarationStatement>(outer.Body!.Statements[0]);
        var inner = Assert.IsType<LambdaExpression>(declarationOfInner.Initializer);
        Assert.False(inner.IsStatic);
        var sum = Assert.IsType<BinaryExpression>(inner.Result);
        Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
        Assert.Same(integer, sum.Type);
        Assert.Same(Assert.Single(inner.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Left).Local);
        Assert.Same(Assert.Single(outer.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Right).Local);
        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ReturnStatement>(outer.Body.Statements[1]).Value);
        Assert.Same(declarationOfInner.Local, Assert.IsType<LocalReferenceExpression>(call.Receiver).Local);
        Assert.Same(integer, Assert.Single(call.ParameterTypes!));
        AssertInteger(Assert.Single(call.Arguments), integer, 1);
    }

    [Fact]
    public void OptionalStorageAndItsCoalescingWriteRetainTheirBoundShape()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var declared = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("int? o = 1;"), f.Binding, f.Builder));

        var application = Assert.Single(f.Built.Model.OptionalApplications.Applications);
        Assert.Same(integer, application.Inner);
        var optional = f.Built.Interner.GetOrCreateUnionType([integer, f.Built.Type("Void")]);
        Assert.Same(optional, declared.Local.Type);
        AssertInteger(declared.Initializer, integer, 1);
        var opt = BindLocal(f, "int | void opt = void;");
        var write = BindWrite(f, "opt ??= 1;");

        Assert.True(write.IsCoalescing);
        Assert.Same(opt.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        Assert.Same(integer, write.Type);
        AssertInteger(write.Value, integer, 1);
    }

    [Theory]
    [InlineData("maybe?.Name", "optional")]
    [InlineData("dog?.Name", "plain")]
    [InlineData("nothing?.Name", "unresolved")]
    public void ConditionalMemberBindingPreservesTheReceiverAndSelectedField(string text, string receiver)
    {
        var f = new BindingFragments();
        var dog = f.BuildClass("Dog", """public class Dog { public string Name = "d"; }""");
        dog.Assembly = f.Built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var @string = f.Built.Type("String");
        var @void = f.Built.Type("Void");
        var field = Assert.Single(dog.FieldsList);
        Assert.Same(@string, field.Type);
        var optional = f.Built.Interner.GetOrCreateUnionType([dog, @void]);
        var input = receiver == "optional" ? BindLocal(f, "Dog | void maybe = void;") : BindLocal(f, "Dog dog = new Dog();");
        Assert.Same(receiver == "optional" ? optional : dog, input.Local.Type);

        var bound = Assert.IsType<MemberAccessExpression>(BindLocal(f, $"var n = {text};").Initializer);

        Assert.True(bound.IsConditional);
        if(receiver == "unresolved")
        {
            Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
            Assert.Same(ErrorType.Instance, bound.Receiver.Type);
        }
        else
        {
            Assert.Empty(f.Diagnostics.ToImmutableArray());
            Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(bound.Receiver).Local);
        }

        if(receiver == "optional")
        {
            Assert.Same(field, Assert.IsType<FieldResult>(bound.Member).Field);
            Assert.Same(f.Built.Interner.GetOrCreateUnionType([@string, @void]), bound.Type);
        }
        else
        {
            if(receiver == "unresolved")
            {
                _ = Assert.IsType<NotFoundResult>(bound.Member);
            }
            else
            {
                Assert.Null(bound.Member);
            }

            Assert.Same(ErrorType.Instance, bound.Type);
        }
    }

    [Theory]
    [InlineData("func<int, int> f = x => x + captured;", false)]
    [InlineData("func<int, int> f = static x => x + captured;", true)]
    public void AParsedLambdaKeepsTheOuterCaptureAndItsOwnParameterDistinct(string text, bool isStatic)
    {
        var f = new BindingFragments();
        var captured = BindLocal(f, "int captured = 1;");
        AssertInteger(captured.Initializer, f.Built.Type("Int32"), 1);
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var lambda = Assert.IsType<LambdaExpression>(declaration.Initializer);
        Assert.Equal(isStatic, lambda.IsStatic);
        var sum = Assert.IsType<BinaryExpression>(lambda.Result);
        Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
        Assert.Same(f.Built.Type("Int32"), sum.Type);
        Assert.Same(Assert.Single(lambda.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Left).Local);
        Assert.Same(captured.Local, Assert.IsType<LocalReferenceExpression>(sum.Right).Local);
    }

    [Fact]
    public void AStaticLambdaBlockBindsItsArithmeticToItsOwnParameter()
    {
        var f = new BindingFragments();
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("func<int, int> f = static x => { int y = x + 1; return y; };"), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var lambda = Assert.IsType<LambdaExpression>(declaration.Initializer);
        Assert.True(lambda.IsStatic);
        var body = Assert.IsType<Block>(lambda.Body);
        var y = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var sum = Assert.IsType<BinaryExpression>(y.Initializer);
        Assert.Equal(BinaryOperatorKind.Add, sum.OperatorKind);
        Assert.Same(y.Local.Type, sum.Type);
        Assert.Same(Assert.Single(lambda.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Left).Local);
        AssertInteger(sum.Right, f.Built.Type("Int32"), 1);
        Assert.Same(y.Local, Assert.IsType<LocalReferenceExpression>(Assert.IsType<ReturnStatement>(body.Statements[1]).Value).Local);
    }

    [Fact]
    public void AParsedAssignmentKeepsItsLocalDestinationAndUnconvertedLiteral()
    {
        var f = new BindingFragments();
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("int k = 1;"), f.Binding, f.Builder));

        var write = BindWrite(f, "k = 2;");

        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        var value = Assert.IsType<LiteralExpression>(write.Value);
        Assert.Same(f.Built.Type("Int32"), value.Type);
        Assert.Equal(2, Assert.IsType<int>(value.Value));
    }

    private static LocalDeclarationStatement BindLocal(BindingFragments f, string text)
    {
        return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));
    }

    private static AssignmentExpression BindWrite(BindingFragments f, string text)
    {
        var statement = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));
        return Assert.IsType<AssignmentExpression>(statement.Expression);
    }

    [Fact]
    public void AnOrdinaryOptionalAssignmentBindsVoidAsAbsence()
    {
        var f = new BindingFragments();
        var storage = HandBuiltModel.Class("Key");
        var optional = f.Built.Interner.GetOrCreateUnionType([storage, f.Built.Type("Void")]);
        _ = f.Local("cause", optional);

        var write = Assert.IsType<AssignmentExpression>(Bind(f, "cause = void"));

        Assert.False(write.IsCoalescing);
        Assert.Same(optional, write.Type);
        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(write.Value).Reading);
    }
}