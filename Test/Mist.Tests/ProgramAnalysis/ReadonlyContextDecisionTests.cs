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
        var plain = new MemberModifiers();
        var readOnly = new MemberModifiers { IsReadonly = true };
        var owner = Class(use switch
        {
            "readonly type" => "Frozen",
            "index getter" => "Ledger",
            "readonly parameter reads" or "readonly parameter array write" => "Gauge",
            _ => "Box",
        });
        var field = Field(owner, use switch
        {
            "index getter" => "cell",
            "readonly parameter reads" => "n",
            _ => "v",
        });
        var value = new FieldReferenceExpression(Node(), field);
        var zero = h.Literal(0);
        var one = h.Literal(1);
        var current = new ThisExpression(Node(), owner);
        var indexer = new Indexer(h.Int, [new Parameter("i", h.Int)], plain)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = Block(Return(value)) },
            Setter = new PropertyAccessor { Body = Block(Evaluate(Assign(value, Local(h.Int, "value")))) },
        };
        var property = new Property("Total", h.Int, plain)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var argument = new Parameter("x", h.Int);
        var pureInput = Read(new LocalVariable("x", h.Int) { Parameter = argument });
        var inferred = Method(owner, "Pure", Block(Return(h.Binary(pureInput, BinaryOperatorKind.Add, one, h.Int))), plain, parameters: [argument]);
        var peek = Method(owner, "Peek", Block(Return(value)), readOnly);
        var xParameter = new Parameter("x", h.Int);
        var xReference = Read(new LocalVariable("x", h.Int) { Parameter = xParameter });
        var ctor = new Constructor(owner.Name, owner, [xParameter], readOnly)
        {
            DeclaringType = owner,
            Body = Block(Evaluate(Assign(value, xReference))),
        };
        switch(use)
        {
            case "readonly type":
                owner.Modifiers = readOnly;
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), ctor.Body, owner: owner, member: ctor));
                var incremented = h.Binary(value, BinaryOperatorKind.Add, one, h.Int);
                Check(Method(owner, "Next", Block(Return(new NewExpression(Node(), owner, [incremented], ctor, [], [h.Int]))), readOnly, owner));
                break;
            case "inferred readonly":
                var invocation = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), inferred), [value], h.Int, inferred, [h.Int]);
                Check(Method(owner, "Uses", Block(Return(invocation)), readOnly));
                break;
            case "backing setter":
                var setter = Block();
                var getter = Block();
                var score = new Property("Score", h.Int, readOnly)
                {
                    DeclaringType = owner,
                    Getter = new PropertyAccessor { Body = getter },
                    Setter = new PropertyAccessor { Body = setter },
                };
                var backing = new BackingFieldReferenceExpression(Node(), score);
                setter.Statements = [Evaluate(Assign(backing, Local(h.Int, "value")))];
                getter.Statements = [Return(backing)];

                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), setter, owner: owner, member: score));
                break;
            case "readonly block":
                var result = Local(h.Int, "r");
                var read = Block(Evaluate(Assign(result, value)));
                read.IsReadonly = true;
                Check(Method(owner, "Reader", Block(Give(result, zero), read, Return(result)), plain));
                break;
            case "constructor call":
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), ctor.Body, owner: owner, member: ctor));
                Check(Method(owner, "Copy", Block(Return(new NewExpression(Node(), owner, [value], ctor, [], [h.Int]))), readOnly, owner));
                break;
            case "own array write":
                var temporary = Local(h.Sequence(), "tmp");
                var array = new ArrayLiteralExpression(Node(), h.Int, [zero, zero], h.Sequence(length: 2));
                Check(Method(owner, "Scratch", Block(Give(temporary, array),
                    Evaluate(Assign(h.At(temporary, zero), one)), Return(h.At(temporary, zero))), readOnly));
                break;
            case "optional local write":
                var optional = h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]);
                var spare = Local(optional, "spare");
                Check(Method(owner, "Fallback", Block(Give(spare, Literal(h.Built.Type("Void"))),
                    Evaluate(new AssignmentExpression(Node(), spare, value, h.Int, isCoalescing: true)),
                    Return(new CoalesceExpression(Node(), spare, zero, h.Int))), readOnly));
                break;
            case "index getter":
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), indexer.Setter.Body, owner: owner, member: indexer));
                var index = new IndexExpression(Node(), current, zero, h.Int) { Indexer = indexer, ParameterType = h.Int };
                Check(Method(owner, "First", Block(Return(index)), readOnly));
                break;
            case "nonmutating operator":
                var vec = Struct("Vec");
                var x = new Field("x", h.Int, OwnershipKind.Unrestricted, plain) { DeclaringType = vec };
                var vecConstructor = new Constructor("Vec", vec, [xParameter], plain)
                {
                    DeclaringType = vec,
                    Body = Block(Evaluate(Assign(new MemberAccessExpression(Node(), new ThisExpression(Node(), vec),
                        "x", h.Int, member: new FieldResult(x, vec, [])), xReference))),
                };
                var a = new Parameter("a", vec);
                var b = new Parameter("b", vec);
                var left = projectX(a);
                var right = projectX(b);
                var plus = new Operator(OperatorKind.Plus, vec, [a, b], new MemberModifiers { IsStatic = true })
                {
                    Body = Block(Return(new NewExpression(Node(), vec, [h.Binary(left, BinaryOperatorKind.Add, right, h.Int)],
                        vecConstructor, [], [h.Int]))),
                    DeclaringType = vec,
                };
                var operands = new ThisExpression(Node(), vec);
                var sum = new BinaryExpression(Node(), operands, BinaryOperatorKind.Add, operands, vec)
                {
                    Operator = plus,
                    ParameterTypes = [vec, vec],
                };
                var doubled = new Method("Doubled", h.Int, [], readOnly)
                {
                    Body = Block(Return(new MemberAccessExpression(Node(), sum, "x", h.Int, member: new FieldResult(x, vec, [])))),
                    DeclaringType = vec,
                };
                Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), doubled.Body, owner: vec, member: doubled));
                break;

                MemberAccessExpression projectX(Parameter parameter)
                {
                    var receiver = Read(new LocalVariable(parameter.Name, vec) { Parameter = parameter });
                    return new MemberAccessExpression(Node(), receiver, "x", h.Int, member: new FieldResult(x, vec, []));
                }
            case "readonly parameter reads":
                var gauge = ReadonlyParameter("gauge", owner);
                var total = new MemberAccessExpression(Node(), gauge, "Total", h.Int, member: new PropertyResult(property, owner, []));
                var n = new MemberAccessExpression(Node(), gauge, "n", h.Int, member: new FieldResult(field, owner, []));
                Check(Method(owner, "Through", Block(Return(h.Binary(h.Binary(Call(gauge, peek), BinaryOperatorKind.Add, total, h.Int),
                    BinaryOperatorKind.Add, n, h.Int))), new MemberModifiers { IsStatic = true }, parameters: [gauge.Local.Parameter!]));
                break;
            case "readonly parameter array write":
                var slots = ReadonlyParameter("slots", h.Sequence());
                var fill = Method(owner, "Fill", Block(Evaluate(Assign(h.At(slots, zero), one))),
                    new MemberModifiers { IsStatic = true }, h.Built.Type("Void"), slots.Local.Parameter!);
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
        var fill = Method(Class("Writer"), "Fill", Block(Evaluate(Assign(reference, h.Literal(1)))), default,
            h.Built.Type("Void"), parameter);

        Assert.Empty(Analyze(fill));
    }

    [Fact]
    public void AMutableCallIsReportedOnceAtEachCall()
    {
        var counter = Class("Counter");
        var field = Field(counter, "n");
        var value = new FieldReferenceExpression(Node(), field);
        var bump = Method(counter, "Bump", Block(Evaluate(Assign(value, h.Binary(value, BinaryOperatorKind.Add, h.Literal(1), h.Int)))),
            default, h.Built.Type("Void"));
        var first = new InvocationExpression(Node(20), new MethodReferenceExpression(Node(20), bump), [], bump.ReturnType, bump, []);
        var second = new InvocationExpression(Node(40), new MethodReferenceExpression(Node(40), bump), [], bump.ReturnType, bump, []);
        var peek = Method(counter, "Peek", Block(Evaluate(first), Evaluate(second), Return(value)),
            new MemberModifiers { IsReadonly = true });

        Assert.Empty(Analyze(bump));
        var findings = Analyze(peek);

        Assert.Equal(new[] { 20, 40 }, findings.Select(finding => Assert.IsType<SourceRange>(finding.Location).Offset));
        Assert.All(findings, finding => Assert.Equal("MIST0257", finding.Number.Value));
    }

    [Fact]
    public void AWriteIsJudgedAsASetterOnlyEvenWhereTheGetterMutates()
    {
        var meter = Class("Meter");
        var stored = new FieldReferenceExpression(Node(), Field(meter, "stored"));
        var reads = new FieldReferenceExpression(Node(), Field(meter, "reads"));
        var zero = h.Literal(0);
        var one = h.Literal(1);
        var getter = new PropertyAccessor { Body = Block(Evaluate(Assign(reads, h.Binary(reads, BinaryOperatorKind.Add, one, h.Int))), Return(stored)) };
        var setter = new PropertyAccessor { Body = Block(Evaluate(Assign(stored, Local(h.Int, "value")))) };
        var property = new Property("Level", h.Int, default) { DeclaringType = meter, Getter = getter, Setter = setter };
        var indexer = new Indexer(h.Int, [new Parameter("slot", h.Int)], default) { DeclaringType = meter, Getter = getter, Setter = setter };
        var bare = new PropertyReferenceExpression(Node(20), property);
        var current = new ThisExpression(Node(), meter);
        var qualified = new MemberAccessExpression(Node(40), current, "Level", h.Int, member: new PropertyResult(property, meter, []));
        var index = new IndexExpression(Node(60), current, zero, h.Int) { Indexer = indexer, ParameterType = h.Int };
        var reset = Method(meter, "Reset", Block(Evaluate(Assign(bare, zero)), Evaluate(Assign(qualified, zero)), Evaluate(Assign(index, one))),
            new MemberModifiers { IsReadonly = true }, h.Built.Type("Void"));

        var findings = Analyze(reset);

        Assert.Equal(new[] { "MIST0256", "MIST0259", "MIST0259" }, findings.Select(finding => finding.Number.Value).Order());
    }

    private Field Field(ConcreteType owner, string name)
    {
        var field = new Field(name, h.Int, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private Method Method(ConcreteType owner, string name, Block body, MemberModifiers modifiers, IMistType? type = null, params Parameter[] parameters)
    {
        var method = new Method(name, type ?? h.Int, [.. parameters], modifiers) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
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
        return h.Built.Analyze(new ReadonlyAnalyzer(), method.Body, owner: method.DeclaringType, member: method);
    }

    private void Check(Method method)
    {
        Assert.Empty(Analyze(method));
    }
}