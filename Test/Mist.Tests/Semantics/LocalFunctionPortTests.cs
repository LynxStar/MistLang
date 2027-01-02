using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class LocalFunctionPortTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblyProvidesBothPasses()
    {
        var target = typeof(LocalFunctionPortTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(LocalFunctionBinder).Assembly;
        Assert.All([typeof(LocalFunctionBinding), typeof(ILocalFunctionList), typeof(ILocalSignature), typeof(ILocalBody)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, SubstructuralDiscipline.Linear, "sealed intrinsic readonly owned ref linear")]
    [InlineData(true, false, SubstructuralDiscipline.Affine, "affine")]
    [InlineData(false, true, SubstructuralDiscipline.Relevant, "relevant")]
    [InlineData(true, true, SubstructuralDiscipline.None, "")]
    public void RefusalsFollowDeclarationPolicy(bool pure, bool local, SubstructuralDiscipline discipline, string expected)
    {
        var all = !pure && !local;
        var modifiers = new MemberModifiers
        {
            IsSealed = all,
            IsIntrinsic = all,
            IsReadonly = true,
            IsPure = pure,
            IsLocal = local,
            IsOwned = all,
            IsRef = all,
            Discipline = discipline,
        };

        Assert.Equal(expected, string.Join(" ", LocalFunctionBinding.Refused(modifiers)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void BodyUsesItsOwnReturnContextOnce(bool isAsync, bool hasArgument, bool failed)
    {
        var returned = HandBuiltModel.Class("Returned");
        var argument = HandBuiltModel.Class("Argument");
        var function = new Method("F", returned, [new Parameter("a", returned), new Parameter("b", returned)],
            new MemberModifiers { IsAsync = isAsync });
        var body = new Body(function, hasArgument ? argument : null);

        LocalFunctionBinding.BindBody(function, failed, body);

        Assert.Equal(isAsync ? "a b 0 1 task bind" : "a b 0 1 bind", string.Join(" ", body.Events));
        Assert.Same(isAsync && hasArgument ? argument : returned, body.Result);
        Assert.Equal(failed, body.Failed);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARejectedDuplicateStillGetsItsOwnSignatureAndBody()
    {
        var f = new BindingFragments();
        var first = Assert.IsType<LocalFunctionDeclarationStatementStatementNode>(ParsedSyntax.Statement("Int32 F() { return 1; }"));
        var second = Assert.IsType<LocalFunctionDeclarationStatementStatementNode>(
            ParsedSyntax.Statement("sealed ref T F<T>(T x) { return x; }"));

        LocalFunctionBinder.Declare([first, second], f.Binding, f.Builder);
        var body = Assert.IsType<LocalFunctionStatement>(LocalFunctionBinder.BindBody(second.LocalFunction, f.Binding, f.Builder));
        var call = Assert.IsType<InvocationExpression>(f.Bind("F()"));

        Assert.Same(f.Scope.LocalFunctions[first.LocalFunction], call.Method);
        Assert.Same(f.Scope.LocalFunctions[second.LocalFunction], body.Function);
        Assert.Same(second.LocalFunction, body.Function.DeclarationNode);
        Assert.Same(second.LocalFunction.Body, body.Body.Node);
        var parameter = Assert.Single(body.Parameters);
        Assert.Same(Assert.Single(body.Function.ParametersList), parameter.Parameter);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(body.Body.Statements));
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(returned.Value).Local);
        var reports = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0369", "MIST0369", "MIST0370", "MIST0368"], reports.Select(d => d.Number.Value));
        Assert.Equal(new EnumValue("sealed"), Assert.Single(reports[0].Arguments));
        Assert.Equal(new EnumValue("ref"), Assert.Single(reports[1].Arguments));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AHoistedFunctionCannotCaptureALaterLocal()
    {
        var f = new BindingFragments();
        var block = new Block(ParsedSyntax.Block("{ F(); Int32 F() { return later; } Int32 later = 1; }"));

        BodyBinder.BindBody(block, f.Scope, null, f.Builder);

        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ExpressionStatement>(block.Statements[0]).Expression);
        Assert.Same(Assert.IsType<LocalFunctionStatement>(block.Statements[1]).Function, call.Method);
        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    private sealed class Body(Method function, IMistType? argument) : ILocalBody
    {
        public List<string> Events { get; } = [];
        public IMistType? Result { get; private set; }
        public bool Failed { get; private set; }

        public void AddParameter(IParameter parameter)
        {
            Assert.Same(function.ParametersList[Events.Count], parameter);
            Events.Add(parameter.Name);
        }

        public void DeclareParameter(int index)
        {
            Events.Add(index.ToString());
        }

        public IMistType? TaskArgument(IMistType returned)
        {
            Assert.Same(function.ReturnType, returned);
            Events.Add("task");
            return argument;
        }

        public void Bind(IMethod enclosing, IMistType result, bool isAsync, bool failed, IMistType? exitCode)
        {
            Assert.Same(function, enclosing);
            Assert.Equal(function.Modifiers.IsAsync, isAsync);
            Assert.Null(exitCode);
            Events.Add("bind");
            Result = result;
            Failed = failed;
        }
    }
}