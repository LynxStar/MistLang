using Mist.Generated;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowPrimitiveContentTests
{
    [Fact]
    public void StructuralAndRecoveryNodesNeverRepeatAChildCall()
    {
        var type = Class("Item");
        var flags = Enum("Bits", type);
        var method = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { Body = Block() };
        var reference = new MethodReferenceExpression(Node(), method);
        var child = new InvocationExpression(Node(), reference, [], type, method, []);
        var local = new LocalVariable("item", type);
        var result = new ConstructedType(Class("Result"), [type, type]);
        var returned = new ReturnStatement(child, type);
        var element = new ElementReadExpression(Node(), type);
        var text = new InterpolatedStringText("first");
        var hole = new InterpolatedStringHole(child);
        var body = Block(new ExpressionStatement(child));
        var property = new Property("Name", type, default);
        var intrinsic = new Operator(OperatorKind.Plus, type, [], new MemberModifiers { IsIntrinsic = true });
        object[] sites =
        [
            new AnonymousObjectExpression(Node(), [child], new AnonymousType(["Item"], [type])),
            new ArrayCreationExpression(Node(), type, child, type),
            new ArrayLiteralExpression(Node(), type, [child], type),
            new AsExpression(Node(), child, type, AsConversionKind.Identity, null, type),
            new AsyncBlockExpression(Node(), body, type, false),
            new AsyncExpression(Node(), child, type, true),
            new BackingFieldReferenceExpression(Node(), property),
            new CastExpression(Node(), child, type, [], type),
            new ImplicitConversionExpression(Node(), child, type, []),
            new SpreadExpression(Node(), child, type),
            new SpreadSourceExpression(Node(), child),
            new SpreadSourceReadExpression(Node(), new SpreadSourceExpression(Node(), child)),
            new UnaryExpression(Node(), UnaryOperatorKind.Negate, child, type),
            new BinaryExpression(Node(), child, BinaryOperatorKind.Add, child, type) { Operator = intrinsic },
            new CloneExpression(Node(), child),
            new CoalesceExpression(Node(), child, child, type),
            new DefaultExpression(Node(), type),
            element,
            new ErrorExpression(Node(), [child]),
            new FieldReferenceExpression(Node(), new Field("field", type, default, default)),
            new FlagChangeExpression(Node(), child, child, flags, type),
            new FlagReadExpression(Node(), child, child, flags, type),
            new FlagsLiteralExpression(Node(), [child], flags),
            new InterpolatedStringExpression(Node(), [text, hole], type),
            text, hole,
            new LambdaExpression(Node(), [], child, null, false, type),
            Literal(type),
            new LocalReferenceExpression(Node(), local),
            new MethodGroupExpression(Node(), child, "Make", [method], null),
            reference,
            new NamespaceReferenceExpression(Node(), "Probe"),
            new RangeExpression(Node(), child, child, type),
            new RegexLiteralExpression(Node(), "x", type),
            new ResultConstructionExpression(Node(), child, result, ResultCase.Success),
            new ResultIdentityExpression(Node(), child),
            new ResultPropagationExpression(Node(), child, new ResultTypes(result, type, type), element, returned),
            new StackallocExpression(Node(), type, child, type),
            new ThisExpression(Node(), type),
            new TupleLiteralExpression(Node(), [child, child], [null, null], new TupleType([type, type])),
            new TypeLiteralExpression(Node(), type, type),
            new TypeReferenceExpression(Node(), type),
            new UnboundContextualExpression(new AssignmentFormExpressionNode()),
            new UnboundLambdaExpression(new ExpressionLambdaLambdaExpressionNode()),
            new UnresolvedExpression(Node()),
            new VoidLiteralExpression(Node(), VoidReading.Singleton, type),
            body,
            new BreakStatement(),
            new ExpressionStatement(child),
            new ForStatement(null, child, child, body),
            new IfStatement(child, body, null),
            new LocalDeclarationStatement(local, child),
            new LocalFunctionStatement(method, []),
            new RefRebindStatement(Node(), child, child),
            returned,
            new UnsupportedStatement(Node()),
            new WhileStatement(child, body),
        ];

        var content = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(body));
        Assert.Same(method, Assert.Single(content.Of(child).Runs).Member);
        Assert.All(sites, site =>
        {
            var answer = content.Of(site);
            Assert.Empty(answer.Runs);
            if(site is LocalDeclarationStatement or ArrayLiteralExpression)
            {
                var write = Assert.Single(answer.Writes);
                Assert.Equal(WriteKind.Initialize, write.Kind);
                Assert.Same(child, write.Incoming);
            }
            else
            {
                Assert.Empty(answer.Writes);
            }

            if(site is Expression)
            {
                var expected = site switch
                {
                    ErrorExpression or UnboundContextualExpression or UnboundLambdaExpression or UnresolvedExpression => Acquisition.Recovery,
                    BackingFieldReferenceExpression => Acquisition.Backing,
                    FieldReferenceExpression or ThisExpression or LocalReferenceExpression => Acquisition.Direct,
                    CoalesceExpression => Acquisition.Selection,
                    _ => Acquisition.Copy,
                };
                Assert.Equal(expected, answer.Place!.Access);
            }
        });
    }


    [Fact]
    public void PatternCombinatorsKeepTheirOrderAndHaveNoAccessorOfTheirOwn()
    {
        var type = Class("Item");
        var comparison = new ComparisonPattern(Node(), type, ComparisonKind.Equal, Literal(type));
        var negated = new NegatedPattern(Node(), type, comparison);
        var discard = new CatchAllPattern(Node(), type, null);
        var regex = new RegexPattern(Node(), type, "a");
        var typed = new TypeTestPattern(Node(), type, null, refinement: comparison);
        var conjunction = new ConjunctionPattern(Node(), type, [typed, negated]);
        var disjunction = new DisjunctionPattern(Node(), type, [conjunction, regex]);
        var tuple = new TuplePattern(Node(), [disjunction, discard], type, null, null);
        var test = new IsPatternExpression(Node(), Literal(type), tuple, type);
        var content = new FlowContent(CloneDerivation.Empty, FlowGraphBuilder.Build(test));
        Assert.Equal([tuple], content.Of(test).Pattern!.Tests.AsEnumerable());
        Assert.Equal([disjunction, discard], content.Of(tuple).Pattern!.Parts.AsEnumerable());
        Assert.Equal([conjunction, regex], content.Of(disjunction).Pattern!.Parts.AsEnumerable());
        Assert.Equal([typed, negated], content.Of(conjunction).Pattern!.Parts.AsEnumerable());
        Assert.All(new object[] { comparison, negated, discard, regex, typed, conjunction, disjunction, tuple, test },
            site =>
            {
                var answer = content.Of(site);
                Assert.Empty(answer.Runs);
                Assert.Empty(answer.Writes);
                Assert.False(answer.Place?.HasStorage ?? false);
            });
    }
}