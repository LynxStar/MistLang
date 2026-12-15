using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class SignaturePassFreshTests
{
    private static readonly MemberModifiers Unbound = new() { IsStatic = true };

    private readonly SignatureFragments s = new();
    private readonly UsesFragments u;
    private readonly IMistType engine;

    public SignaturePassFreshTests()
    {
        u = s.U;
        engine = u.F.Engine;
    }

    [Theory]
    [InlineData("getter")]
    [InlineData("bare getter")]
    [InlineData("extension getter")]
    [InlineData("indexer")]
    [InlineData("slicing indexer")]
    [InlineData("slicing method")]
    [InlineData("binary operator")]
    [InlineData("unary operator")]
    [InlineData("cast")]
    [InlineData("implicit conversion")]
    public void TheResultOfAnyOperationThatRunsAMemberIsFreshExactlyWhereEveryReturnOfThatMemberIs(string kind)
    {
        Expression ran(bool creates)
        {
            var name = creates ? "Made" : "Kept";
            var a = LendFragments.Parameter("a", engine, LendFragments.Tier("owned"));
            var b = LendFragments.Parameter("b", engine, LendFragments.Tier("owned"));
            var block = Extension(u.Gauge, out var self);
            Expression held = creates ? Made() : OwnedSlotFragments.Access(s.This, u.Inner);
            Expression passed = creates ? Made() : UsesFragments.Ref(a);
            Expression extended = creates ? Made() : OwnedSlotFragments.Access(UsesFragments.Ref(self), u.Inner);
            Property count()
            {
                return s.Property(u.Gauge, $"{name}Count", Literal(u.F.Int32, 0L));
            }

            Indexer indexed()
            {
                return s.Indexer(u.Gauge, engine, held, setter: null, new Parameter("i", u.F.Int32));
            }

            return kind switch
            {
                "getter" => UsesFragments.Get(s.This, s.Property(u.Gauge, name, held, type: engine)),
                "bare getter" => new PropertyReferenceExpression(Node(), s.Property(u.Gauge, name, held, type: engine)),
                "extension getter" => new ExtensionPropertyAccessExpression(Node(), s.This, s.Extends(block, name, engine, Block(Return(extended))), "Carrier", engine),
                "indexer" => new IndexExpression(Node(), s.This, Literal(u.F.Int32, 0L), engine) { Indexer = indexed() },
                "slicing indexer" => new IndexExpression(Node(), s.This, Literal(u.F.Int32, 0L), engine) { Slice = new CountedSlice(count(), indexed(), null) },
                "slicing method" => new IndexExpression(Node(), s.This, Literal(u.F.Int32, 0L), engine)
                {
                    Slice = new CountedSlice(count(), null, s.Method(u.Gauge, name, engine, Block(Return(held)))),
                },
                "binary operator" => new BinaryExpression(Node(), Made(), BinaryOperatorKind.Add, Made(), engine)
                {
                    Operator = s.Bodied(new Operator(OperatorKind.Plus, engine, [a.Parameter!, b.Parameter!], Unbound) { DeclaringType = u.Gauge, Body = Block(Return(passed)) }),
                },
                "unary operator" => new UnaryExpression(Node(), UnaryOperatorKind.Negate, Made(), engine)
                {
                    Operator = s.Bodied(new Operator(OperatorKind.Minus, engine, [a.Parameter!], Unbound) { DeclaringType = u.Gauge, Body = Block(Return(passed)) }),
                },
                "cast" => new CastExpression(Node(), Made(), engine, [Converting(a, passed, isImplicit: false)], engine),
                _ => new ImplicitConversionExpression(Node(), Made(), engine, [Converting(a, passed, isImplicit: true)]),
            };
        }

        var fresh = Returning("Fresh", ran(creates: true));
        var stale = Returning("Stale", ran(creates: false));

        var signatures = s.Solve().Signatures;

        Assert.Equal((true, false), (signatures.Of(fresh).ReturnsFresh, signatures.Of(stale).ReturnsFresh));
    }

    [Fact]
    public void AReturnedCloneIsFreshWhereTheCloneItRunsIsAndAResultThatMayBeOneOfSeveralWhereEachOfThemIs()
    {
        var part = s.Owned("Part");
        _ = s.Method(part, "Clone", part, Block(Return(UsesFragments.New(part, null, []))));
        var shared = s.Owned("Shared");
        var kept = OwnedSlotFragments.Hold(shared, "Kept", shared);
        _ = s.Method(shared, "Clone", shared, Block(Return(OwnedSlotFragments.Access(new ThisExpression(Node(), shared), kept))));
        var lent = LendFragments.Parameter("p", part, LendFragments.Tier("frozen"));
        var aliasing = LendFragments.Parameter("q", shared, LendFragments.Tier("frozen"));
        var owned = LendFragments.Parameter("o", part, LendFragments.Tier("owned"));
        Method copying(string name, Expression source, params Parameter[] parameters)
        {
            return Returning(name, new CloneExpression(Node(), source), parameters);
        }

        var copied = copying("Copied", UsesFragments.Ref(lent), lent.Parameter!);
        var aliased = copying("Aliased", UsesFragments.Ref(aliasing), aliasing.Parameter!);
        var moved = copying("Moved", UsesFragments.Ref(owned), owned.Parameter!);
        var built = copying("Built", UsesFragments.New(part, null, []));
        var either = Returning("Either", new CoalesceExpression(Node(), Made(), Made(), engine));
        var mixed = Returning("Mixed", new CoalesceExpression(Node(), Made(), OwnedSlotFragments.Access(s.This, u.Inner), engine));
        var blank = Returning("Blank", new DefaultExpression(Node(), engine));

        var signatures = s.Solve().Signatures;
        bool isFresh(Method member)
        {
            return signatures.Of(member).ReturnsFresh;
        }

        Assert.Equal((true, false, false, true), (isFresh(copied), isFresh(aliased), isFresh(moved), isFresh(built)));
        Assert.Equal((true, false, true), (isFresh(either), isFresh(mixed), isFresh(blank)));
    }

    [Fact]
    public void AnExpressionBodyIsTheOneReturnOfItsMemberAndAReturnInANestedBodyIsNotItsEnclosingMembers()
    {
        var functions = u.F.Model.Interner;
        var getter = s.Property(u.Gauge, "Made", Made(), type: engine);
        var making = new LambdaExpression(Node(), [], Made(), null, isStatic: false, functions.GetOrCreateFunctionType([], engine));
        var counting = new LambdaExpression(
            Node(), [], null, Block(new ReturnStatement(Literal(u.F.Int32, 1L), u.F.Int32)), isStatic: false, functions.GetOrCreateFunctionType([], u.F.Int32));
        var holds = s.Method(u.Gauge, "Holds", engine, Block(Run(making), Run(counting), Return(Made())));

        var signatures = s.Solve().Signatures;

        Assert.Equal((true, true), (signatures.OfGetter(getter).ReturnsFresh, signatures.Of(making).ReturnsFresh));
        Assert.Equal((false, true), (signatures.Of(counting).ReturnsFresh, signatures.Of(holds).ReturnsFresh));
    }

    private NewExpression Made()
    {
        return UsesFragments.New(engine, null, []);
    }

    private static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private Method Returning(string name, Expression value, params Parameter[] parameters)
    {
        return s.Method(u.Gauge, name, value.Type, Block(Return(value)), default, parameters);
    }

    private ConversionFunction Converting(LocalVariable from, Expression returned, bool isImplicit)
    {
        var conversion = new CastOperator(engine, from.Parameter!, isImplicit, Unbound) { DeclaringType = u.Gauge, Body = Block(Return(returned)) };

        return new ConversionFunction(s.Bodied(conversion), engine, engine);
    }
}