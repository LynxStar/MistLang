using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AbstractArgumentValueTests
{
    [Theory]
    [InlineData(true, false, false, null)]
    [InlineData(true, true, false, null)]
    [InlineData(false, false, false, "MIST0649")]
    [InlineData(false, true, false, "MIST0649")]
    [InlineData(true, false, true, "MIST0649")]
    public void AnAbstractCallNeedsAnExactValueEvenWhenTheLocalTypeMatches(bool exact, bool reassigned, bool aliased, string? diagnostic)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(parameter);
        var view = new ConstructedType(box, [UnknownType.Instance]);
        var use = new Method("Use", built.Type("Void"), [new Parameter("x", new ConstructedType(box, [parameter]))], default) { DeclaringType = contract };
        var receiver = HandBuiltRefinements.Local(new ConstructedType(contract, [UnknownType.Instance]), "target");
        var local = new LocalVariable("value", view);
        var source = new LocalVariable("source", view);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, use.Name, use.ReturnType);
        var call = new InvocationExpression(HandBuiltModel.Node(10), callee, [read], use.ReturnType, use, [view]);
        var makerType = new TypeParameter("T", 0, new Scope(null), null);
        var make = new Method("Make", new ConstructedType(box, [makerType]), [], default);
        make.TypeParametersList.Add(makerType);
        var exactValue = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [UnknownType.Instance]),
            [], view, make, []);
        var narrowValue = HandBuiltModel.Literal(new ConstructedType(box, [built.Type("Int32")]));
        var statements = new List<Statement> { new LocalDeclarationStatement(source, reassigned || exact ? exactValue : narrowValue) };
        if(reassigned)
        {
            statements.Add(HandBuiltRefinements.Evaluate(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), source),
                exact ? exactValue : narrowValue, view)));
        }

        if(aliased)
        {
            statements.Add(new LocalDeclarationStatement(new LocalVariable("alias", view) { IsRef = true }, new LocalReferenceExpression(HandBuiltModel.Node(), source)));
        }

        statements.Add(new LocalDeclarationStatement(local, new LocalReferenceExpression(HandBuiltModel.Node(), source)));
        statements.Add(HandBuiltRefinements.Evaluate(call));

        var findings = built.Analyze(new AssignabilityAnalyzer(), root: HandBuiltModel.Block([.. statements]));

        if(diagnostic is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData(false, "MIST0649")]
    [InlineData(true, null)]
    public void ARebindExposesItsSourceUnlessTheAliasIsReadonly(bool isReadonly, string? diagnostic)
    {
        var call = new ExactBoxCall();
        var alias = new LocalVariable("alias", call.View) { IsRef = true, IsReadonly = isReadonly };
        var source = new LocalVariable("source", call.View);
        var other = new LocalVariable("other", call.View);

        var findings = call.Analyze(
            new LocalDeclarationStatement(source, call.Exact()),
            new LocalDeclarationStatement(other, call.Exact()),
            new LocalDeclarationStatement(alias, ExactBoxCall.Read(other)),
            new RefRebindStatement(HandBuiltModel.Node(), ExactBoxCall.Read(alias), ExactBoxCall.Read(source)),
            call.Use(ExactBoxCall.Read(source)));

        Assert.Equal(diagnostic, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("lambda", true, "MIST0649")]
    [InlineData("lambda", false, null)]
    [InlineData("tuple", true, "MIST0649")]
    [InlineData("tuple", false, null)]
    [InlineData("exactTuple", true, null)]
    [InlineData("call", true, "MIST0649")]
    [InlineData("exactCall", true, null)]
    [InlineData("pattern", true, "MIST0649")]
    [InlineData("exactPattern", true, null)]
    public void AnUnprovenStartingValueIsRefusedOnlyWhereItReachesTheCall(string form, bool conditional, string? diagnostic)
    {
        var call = new ExactBoxCall();
        var local = new LocalVariable("local", call.View);
        var assignment = call.Assign(local, call.Exact());
        var body = HandBuiltModel.Block(
            conditional ? new IfStatement(HandBuiltRefinements.Local(call.Truth, "replace"), HandBuiltModel.Block(assignment), null) : assignment,
            call.Use(ExactBoxCall.Read(local)));

        var findings = call.Analyze(form switch
        {
            "lambda" => [HandBuiltRefinements.Evaluate(new LambdaExpression(HandBuiltModel.Node(), [local], null, body, false, call.View))],
            "tuple" => [new TupleDeconstructionStatement([local], call.Tuple(call.Narrow())), body],
            "exactTuple" => [new TupleDeconstructionStatement([local], call.Tuple(call.Exact())), body],
            "call" => [new TupleDeconstructionStatement([local], call.MadeTuple(exact: false)), body],
            "exactCall" => [new TupleDeconstructionStatement([local], call.MadeTuple(exact: true)), body],
            _ => [new IfStatement(call.Test(form == "exactPattern" ? call.Exact() : call.Narrow(), local), body, null)],
        });

        Assert.Equal(diagnostic, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(true, "MIST0649")]
    [InlineData(false, null)]
    public void ALocalFunctionReadsTheStartingValueHeldWhereItIsCalled(bool calledFirst, string? diagnostic)
    {
        var call = new ExactBoxCall();
        var local = new LocalVariable("local", call.View);
        var inner = call.LocalFunction("Inner", call.Use(ExactBoxCall.Read(local)));
        var assignment = call.Assign(local, call.Exact());
        var entry = HandBuiltRefinements.Evaluate(new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), inner.Function, []), [], inner.Function.ReturnType, inner.Function, []));

        var findings = call.Analyze(
            [new TupleDeconstructionStatement([local], call.Tuple(call.Narrow())), inner, .. calledFirst ? new[] { entry, assignment } : [assignment, entry]]);

        Assert.Equal(diagnostic, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("local", false, true, "MIST0649")]
    [InlineData("local", true, true, "MIST0649")]
    [InlineData("local", false, false, null)]
    [InlineData("lambda", false, true, null)]
    [InlineData("widenedLambda", false, true, "MIST0649")]
    [InlineData("factory", false, true, null)]
    [InlineData("methodGroup", false, true, null)]
    [InlineData("erasedMethodGroup", false, true, "MIST0649")]
    [InlineData("absent", true, true, null)]
    [InlineData("contravariant", false, true, null)]
    [InlineData("tupleLocal", false, true, "MIST0649")]
    [InlineData("tupleLiteral", false, true, null)]
    public void ACompositeArgumentMustSupplyTheTypeRequiredByTheSlot(string form, bool optional, bool closesParameter, string? diagnostic)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var @void = built.Type("Void");
        var box = HandBuiltModel.Class("Box<>");
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("A", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(parameter);
        var receiver = HandBuiltRefinements.Local(new ConstructedType(contract, [UnknownType.Instance]), "target");
        var view = shape(UnknownType.Instance);
        var declaredType = closesParameter ? shape(parameter) : view;
        var use = new Method("Use", @void, [new Parameter("x", optional ? new UnionType([declaredType, @void]) : declaredType)], default)
        {
            DeclaringType = contract,
        };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, use.Name, use.ReturnType);
        var factoryParameter = new TypeParameter("T", 0, new Scope(null), null);
        var boxOfT = new ConstructedType(box, [factoryParameter]);
        var boxOfUnknown = new ConstructedType(box, [UnknownType.Instance]);
        var make = new Method("Make", form == "factory" ? shape(factoryParameter) : boxOfT, [], default);
        make.TypeParametersList.Add(factoryParameter);
        var exact = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [UnknownType.Instance]),
            [], form == "factory" ? view : boxOfUnknown, make, []);
        var closed = optional ? new UnionType([view, @void]) : view;
        var pick = new Method("Pick", form == "methodGroup" ? boxOfT : boxOfUnknown, [new Parameter("i", integer)], default);
        if(form == "methodGroup")
        {
            pick.TypeParametersList.Add(factoryParameter);
        }

        Expression value = form switch
        {
            "factory" => exact,
            "methodGroup" => new FunctionReferenceExpression(HandBuiltModel.Node(), null, pick, view) { TypeArguments = [UnknownType.Instance] },
            "erasedMethodGroup" => new FunctionReferenceExpression(HandBuiltModel.Node(), null, pick, view),
            "absent" => new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, closed),
            "lambda" => new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("i", integer)], exact, null, false, view),
            "widenedLambda" => new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("i", integer)],
                HandBuiltModel.Literal(new ConstructedType(box, [integer])), null, false, view),
            "tupleLiteral" => new TupleLiteralExpression(HandBuiltModel.Node(), [exact, HandBuiltModel.Literal(integer, 1L)], [null, null], view),
            _ => HandBuiltRefinements.Local(view, "value"),
        };
        var call = new InvocationExpression(HandBuiltModel.Node(10), callee, [value], use.ReturnType, use, [closed]);

        var findings = built.Analyze(new AssignabilityAnalyzer(), root: call);
        if(diagnostic is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(findings).Number.Value);
        }

        IMistType shape(IMistType argument)
        {
            var element = new ConstructedType(box, [argument]);
            return form switch
            {
                "tupleLocal" or "tupleLiteral" => new TupleType([element, integer]),
                "contravariant" => new FunctionType([element], integer),
                _ => new FunctionType([integer], element),
            };
        }
    }

    private sealed class ExactBoxCall
    {
        private readonly HandBuiltModel built = new();
        private readonly ClassType box = HandBuiltModel.Class("Box<>");
        private readonly Method use;
        private readonly Method make;

        public ExactBoxCall()
        {
            var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
            var parameter = new TypeParameter("A", 0, contract.Scope, contract);
            contract.TypeParametersList.Add(parameter);
            Contract = new ConstructedType(contract, [UnknownType.Instance]);
            View = new ConstructedType(box, [UnknownType.Instance]);
            use = new Method("Use", built.Type("Void"), [new Parameter("x", new ConstructedType(box, [parameter]))], default) { DeclaringType = contract };
            var made = new TypeParameter("T", 0, new Scope(null), null);
            make = new Method("Make", new ConstructedType(box, [made]), [], default);
            make.TypeParametersList.Add(made);
        }

        public ConstructedType View { get; }

        private ConstructedType Contract { get; }

        public static LocalReferenceExpression Read(LocalVariable local)
        {
            return new LocalReferenceExpression(HandBuiltModel.Node(), local);
        }

        public InvocationExpression Exact()
        {
            return new InvocationExpression(
                HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [UnknownType.Instance]), [], View, make, []);
        }

        public IMistType Truth => built.Type("Boolean");

        public Expression Narrow()
        {
            return HandBuiltModel.Literal(new ConstructedType(box, [built.Type("Int32")]));
        }

        public Statement Assign(LocalVariable local, Expression value)
        {
            return HandBuiltRefinements.Evaluate(new AssignmentExpression(HandBuiltModel.Node(), Read(local), value, View));
        }

        public TupleLiteralExpression Tuple(Expression element)
        {
            return new TupleLiteralExpression(HandBuiltModel.Node(), [element], [null], new TupleType([View]));
        }

        public InvocationExpression MadeTuple(bool exact)
        {
            var made = new TypeParameter("T", 0, new Scope(null), null);
            var pair = new Method("Pair", new TupleType([exact ? new ConstructedType(box, [made]) : View]), [], default);
            pair.TypeParametersList.Add(made);
            return new InvocationExpression(HandBuiltModel.Node(),
                new MethodReferenceExpression(HandBuiltModel.Node(), pair, [UnknownType.Instance]), [], new TupleType([View]), pair, []);
        }

        public IsPatternExpression Test(Expression scrutinee, LocalVariable binding)
        {
            return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new CatchAllPattern(HandBuiltModel.Node(), View, binding), Truth);
        }

        public LocalFunctionStatement LocalFunction(string name, Statement body)
        {
            return new LocalFunctionStatement(new Method(name, built.Type("Void"), [], default) { Body = HandBuiltModel.Block(body) }, []);
        }

        public Statement Use(Expression argument)
        {
            var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(Contract, "target"), use.Name, use.ReturnType);
            return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(10), callee, [argument], use.ReturnType, use, [View]));
        }

        public IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
        {
            return built.Analyze(new AssignabilityAnalyzer(), root: HandBuiltModel.Block(statements));
        }
    }
}