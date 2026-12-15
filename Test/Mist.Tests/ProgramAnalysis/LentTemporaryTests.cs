using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LentTemporaryTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("frozen-argument")]
    [InlineData("receiver")]
    public void AReplacedOutValueThatIsOnlyLentIsHeldUntilTheStatementEnds(string use)
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var statement = Run(use == "receiver" ? f.CallOn(replace, conditional: false) : f.Call(f.Peek, replace));

        Assert.Contains(replace, LentValues.Once(statement));
    }

    [Fact]
    public void ADeclarationHoldsItsFreshInitializerWhenTheCheckedTierLendsIt()
    {
        var local = f.Local("lease");
        var made = f.New(1);
        var declaration = Declare(local, made);
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) ? Holder.Borrowed : null, _ => null);

        Assert.Same(made, Assert.Single(LentValues.Once(declaration, tiers)));
        Assert.Empty(LentValues.Once(declaration, LocalTiers.Declared));
    }

    [Fact]
    public void AFreshReceiverOfItsOwnDropIsNotHeld()
    {
        var made = f.New(1);

        Assert.DoesNotContain(made, LentValues.Once(Run(DropOf(made))));
    }

    [Fact]
    public void AFreshReceiverOfAMemberWrittenWithOwnedIsNotHeld()
    {
        var made = f.New(1);
        var call = CallOn(made, new Method("Close", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned });

        Assert.Null(LentValues.Receiver(call));
        Assert.DoesNotContain(made, LentValues.Once(Run(call)));
    }

    [Fact]
    public void AFreshReceiverOfAMemberWhoseSignatureLevelIsOwnedIsNotHeld()
    {
        var made = f.New(1);
        var finish = new Method("Finish", f.Void, [], default) { DeclaringType = f.Token };
        var signatures = new Signatures(
            new Dictionary<object, MemberSignature> { [finish] = MemberSignature.Nothing with { Level = ThisTier.Owned } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var call = CallOn(made, finish);

        Assert.Null(LentValues.Receiver(call, signatures));
        Assert.Same(made, LentValues.Receiver(call, Signatures.Empty));
    }

    [Theory]
    [InlineData("statement", true)]
    [InlineData("return", true)]
    [InlineData("declaration", true)]
    [InlineData("if", false)]
    public void AFreshReceiverIsHeldOnlyByARootThatEndsWithIt(string root, bool held)
    {
        var made = f.New(1);
        var call = f.CallOn(made, conditional: false);
        Statement statement = root switch
        {
            "statement" => Run(call),
            "return" => Return(call),
            "declaration" => Declare(f.Local("kept", f.Int32), call),
            _ => new IfStatement(call, HandBuiltModel.Block(), null),
        };

        Assert.Equal(held, LentValues.Once(statement).Contains(made));
        Assert.Equal(held, LentValues.HeldReceivers(statement).Contains(made));
    }

    [Fact]
    public void AFreshReceiverInsideALiftedCallIsNotHeldByTheStatement()
    {
        var made = f.New(1);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), f.CallOn(made, conditional: false), f.Task, isLift: true);

        Assert.DoesNotContain(made, LentValues.Within(lifted));
        Assert.Empty(LentValues.HeldReceivers(Run(lifted)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInitializerHoldsACallResultReceiverButNeverAnExistingLender(bool fresh)
    {
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            ReturnOwnership = OwnershipKind.Owned,
        };
        Expression receiver = fresh ? f.Call(make) : Ref(f.Local("lender", type, OwnershipKind.Owned));
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = type };
        var initializer = CallOn(receiver, bump);

        var held = LentValues.Initializing(initializer);

        if(fresh)
        {
            Assert.Same(receiver, Assert.Single(held));
        }
        else
        {
            Assert.Empty(held);
        }
    }

    private static InvocationExpression CallOn(Expression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }
}