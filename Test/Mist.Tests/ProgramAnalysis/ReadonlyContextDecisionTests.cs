using Mist.Common.Diagnostics;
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
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyContextDecisionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ClassType box = Class("Box");

    [Theory]
    [InlineData("readonly type")]
    [InlineData("inferred readonly")]
    [InlineData("backing setter")]
    [InlineData("readonly block")]
    [InlineData("constructor call")]
    [InlineData("own array write")]
    [InlineData("optional local write")]
    [InlineData("index getter")]
    [InlineData("nonmutating operator")]
    [InlineData("readonly parameter reads")]
    [InlineData("readonly parameter array write")]
    public void APrivilegedOrReadonlyUseIsAdmitted(string use)
    {
        if(use == "own array write")
        {
            Assert.Empty(new ReadonlyContextFragments().Analyze("readonly-method-fills-an-array-it-allocated"));
            return;
        }

        var plain = new MemberModifiers();
        var readOnly = new MemberModifiers { IsReadonly = true };
        var field = Field("n");
        var value = new FieldReferenceExpression(Node(), field);
        var one = h.Literal(1L);
        var current = new ThisExpression(Node(), box);
        var indexer = new Indexer(h.Int, [new Parameter("i", h.Int)], plain)
        {
            DeclaringType = box,
            Getter = new PropertyAccessor { Body = Block(Return(value)) },
            Setter = new PropertyAccessor { Body = Block(Evaluate(Assign(value, Local(h.Int, "value")))) },
        };
        var property = new Property("Total", h.Int, plain)
        {
            DeclaringType = box,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var argument = new Parameter("x", h.Int);
        var pureInput = Read(new LocalVariable("x", h.Int) { Parameter = argument });
        var inferred = Method("Pure", Block(Return(h.Binary(pureInput, BinaryOperatorKind.Add, one, h.Int))), plain, parameters: [argument]);
        var peek = Method("Peek", Block(Return(value)), readOnly);
        var ctor = new Constructor("Box", box, [new Parameter("x", h.Int)], readOnly)
        {
            DeclaringType = box,
            Body = Block(Evaluate(Assign(value, one))),
        };
        switch(use)
        {
            case "readonly type":
                box.Modifiers = readOnly;
                var frozenConstructor = new Constructor("Box", box, ctor.ParametersList, readOnly)
                {
                    DeclaringType = box,
                    Body = ctor.Body,
                };
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), frozenConstructor.Body, owner: box, member: frozenConstructor));
                var incremented = h.Binary(value, BinaryOperatorKind.Add, one, h.Int);
                Check(Method("Next", Block(Return(new NewExpression(Node(), box, [incremented], frozenConstructor, [], [h.Int]))), readOnly, box));
                break;
            case "inferred readonly":
                var invocation = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), inferred), [value], h.Int, inferred, [h.Int]);
                Check(Method("Uses", Block(Return(invocation)), readOnly));
                break;
            case "backing setter":
                var setter = Block();
                var getter = Block();
                var score = new Property("Score", h.Int, readOnly)
                {
                    DeclaringType = box,
                    Getter = new PropertyAccessor { Body = getter },
                    Setter = new PropertyAccessor { Body = setter },
                };
                var backing = new BackingFieldReferenceExpression(Node(), score);
                setter.Statements = [Evaluate(Assign(backing, one))];
                getter.Statements = [Return(backing)];

                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), setter, owner: box, member: score));
                break;
            case "readonly block":
                var result = Local(h.Int, "result");
                var read = Block(Evaluate(Assign(result, value)));
                read.IsReadonly = true;
                Check(Method("Reader", Block(Give(result, h.Literal(0L)), read, Return(result)), plain));
                break;
            case "constructor call":
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), ctor.Body, owner: box, member: ctor));
                Check(Method("Copy", Block(Return(new NewExpression(Node(), box, [value], ctor, [], [h.Int]))), readOnly, box));
                break;
            case "optional local write":
                var optional = h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]);
                var spare = Local(optional, "spare");
                Check(Method("Fallback", Block(Give(spare, Literal(h.Built.Type("Void"))),
                    Evaluate(new AssignmentExpression(Node(), spare, value, h.Int, isCoalescing: true)),
                    Return(new CoalesceExpression(Node(), spare, h.Literal(0L), h.Int))), readOnly));
                break;
            case "index getter":
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), indexer.Setter.Body, owner: box, member: indexer));
                var index = new IndexExpression(Node(), current, h.Literal(0L), h.Int) { Indexer = indexer, ParameterType = h.Int };
                Check(Method("First", Block(Return(index)), readOnly));
                break;
            case "nonmutating operator":
                var vec = Struct("Vec");
                var plus = new Operator(OperatorKind.Plus, vec, [new Parameter("a", vec), new Parameter("b", vec)],
                    new MemberModifiers { IsStatic = true })
                { Body = Block(Return(Literal(vec))), DeclaringType = vec };
                var operands = new ThisExpression(Node(), vec);
                var sum = new BinaryExpression(Node(), operands, BinaryOperatorKind.Add, operands, vec) { Operator = plus };
                var x = new Field("x", h.Int, OwnershipKind.Unrestricted, plain) { DeclaringType = vec };
                var doubled = new Method("Doubled", h.Int, [], readOnly)
                {
                    Body = Block(Return(new MemberAccessExpression(Node(), sum, "x", h.Int, member: new FieldResult(x, vec, [])))),
                    DeclaringType = vec,
                };
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), doubled.Body, owner: vec, member: doubled));
                break;
            case "readonly parameter reads":
                var gauge = ReadonlyParameter("gauge", box);
                var total = new MemberAccessExpression(Node(), gauge, "Total", h.Int, member: new PropertyResult(property, box, []));
                var n = new MemberAccessExpression(Node(), gauge, "n", h.Int, member: new FieldResult(field, box, []));
                Check(Method("Through", Block(Return(h.Binary(h.Binary(Call(gauge, peek), BinaryOperatorKind.Add, total, h.Int),
                    BinaryOperatorKind.Add, n, h.Int))), new MemberModifiers { IsStatic = true }, parameters: [gauge.Local.Parameter!]));
                break;
            case "readonly parameter array write":
                var slots = ReadonlyParameter("slots", h.Sequence());
                var fill = Method("Fill", Block(Evaluate(Assign(h.At(slots, h.Literal(0L)), one))),
                    new MemberModifiers { IsStatic = true }, parameters: [slots.Local.Parameter!]);
                Assert.Equal("MIST0252", Assert.Single(Analyze(fill)).Number.Value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(use));
        }
    }

    [Fact]
    public void AWritableReferenceParameterCanBeAssignedInAMutableMethod()
    {
        var parameter = new Parameter("value", h.Int, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
        var reference = new LocalReferenceExpression(Node(), new LocalVariable(parameter.Name, parameter.Type)
        {
            IsRef = true,
            Parameter = parameter,
        });
        var fill = Method("Fill", Block(Evaluate(Assign(reference, h.Literal(1L)))), default, parameters: [parameter]);

        Assert.Empty(Analyze(fill));
    }

    [Fact]
    public void AMutableCallIsReportedOnceAtEachCall()
    {
        var field = Field("n");
        var value = new FieldReferenceExpression(Node(), field);
        var bump = Method("Bump", Block(Evaluate(Assign(value, h.Binary(value, BinaryOperatorKind.Add, h.Literal(1L), h.Int)))), default);
        var first = new InvocationExpression(Node(20), new MethodReferenceExpression(Node(20), bump), [], bump.ReturnType, bump, []);
        var second = new InvocationExpression(Node(40), new MethodReferenceExpression(Node(40), bump), [], bump.ReturnType, bump, []);
        var peek = Method("Peek", Block(Evaluate(first), Evaluate(second), Return(value)),
            new MemberModifiers { IsReadonly = true });

        Assert.Empty(Analyze(bump));
        var findings = Analyze(peek);

        Assert.Equal(new[] { 20, 40 }, findings.Select(finding => Assert.IsType<SourceRange>(finding.Location).Offset));
        Assert.All(findings, finding => Assert.Equal("MIST0257", finding.Number.Value));
    }

    [Fact]
    public void AWriteIsJudgedAsASetterOnlyEvenWhereTheGetterMutates()
    {
        var stored = new FieldReferenceExpression(Node(), Field("stored"));
        var reads = new FieldReferenceExpression(Node(), Field("reads"));
        var one = h.Literal(1L);
        var getter = new PropertyAccessor { Body = Block(Evaluate(Assign(reads, h.Binary(reads, BinaryOperatorKind.Add, one, h.Int))), Return(stored)) };
        var setter = new PropertyAccessor { Body = Block(Evaluate(Assign(stored, one))) };
        var property = new Property("Level", h.Int, default) { DeclaringType = box, Getter = getter, Setter = setter };
        var indexer = new Indexer(h.Int, [new Parameter("slot", h.Int)], default) { DeclaringType = box, Getter = getter, Setter = setter };
        var bare = new PropertyReferenceExpression(Node(20), property);
        var current = new ThisExpression(Node(), box);
        var qualified = new MemberAccessExpression(Node(40), current, "Level", h.Int, member: new PropertyResult(property, box, []));
        var index = new IndexExpression(Node(60), current, h.Literal(0L), h.Int) { Indexer = indexer, ParameterType = h.Int };
        var reset = Method("Reset", Block(Evaluate(Assign(bare, one)), Evaluate(Assign(qualified, one)), Evaluate(Assign(index, one))),
            new MemberModifiers { IsReadonly = true });

        var findings = Analyze(reset);

        Assert.Equal(new[] { "MIST0256", "MIST0259", "MIST0259" }, findings.Select(finding => finding.Number.Value).Order());
    }

    private Field Field(string name)
    {
        var field = new Field(name, h.Int, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(field);
        return field;
    }

    private Method Method(string name, Block body, MemberModifiers modifiers, IMistType? type = null, params Parameter[] parameters)
    {
        var method = new Method(name, type ?? h.Int, [.. parameters], modifiers) { DeclaringType = box, Body = body };
        box.MethodsList.Add(method);
        return method;
    }

    private static ReturnStatement Return(Expression expression)
    {
        return new ReturnStatement(expression, expression.Type);
    }

    private static InvocationExpression Call(Expression current, Method target, int offset = 0)
    {
        var callee = new MemberAccessExpression(Node(offset), current, target.Name, target.ReturnType, member: new MethodGroupResult([target]));
        return new InvocationExpression(Node(offset), callee, [], target.ReturnType, target, []);
    }

    private static LocalReferenceExpression ReadonlyParameter(string name, IMistType type)
    {
        var parameter = new Parameter(name, type, new ParameterModifier { IsReadonly = true });
        return Read(new LocalVariable(name, type) { Parameter = parameter });
    }

    private IReadOnlyList<Diagnostic> Analyze(Method method)
    {
        return h.Built.Analyze(new ReadonlyAnalyzer(), method.Body, owner: box, member: method);
    }

    private void Check(Method method)
    {
        Assert.Empty(Analyze(method));
    }
}