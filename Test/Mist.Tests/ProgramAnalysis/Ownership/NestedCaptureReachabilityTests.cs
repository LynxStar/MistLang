using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CheckFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class NestedCaptureReachabilityTests
{
    private readonly CheckFragments c = new();

    [Theory]
    [InlineData(false, "borrowed")]
    [InlineData(true, "borrowed")]
    [InlineData(false, "owned")]
    [InlineData(true, "owned")]
    [InlineData(true, null)]
    public void AHoistedLocalFunctionIsCheckedWhereItIsDeclared(bool afterReturn, string? tier)
    {
        var u = c.U;
        var parameter = Lent("lease", "borrowed", u.F.Engine);
        var owned = new LocalVariable("value", u.F.Engine) { Ownership = OwnershipKind.Owned };
        var value = tier == "borrowed" ? parameter : owned;
        Expression result = tier is null ? Literal(u.F.Int32, 7L) : OwnedSlotFragments.Access(UsesFragments.Ref(value), u.F.Rpm);
        var helper = new Method("Read", u.F.Int32, [], default)
        {
            Body = Block(new ReturnStatement(result, u.F.Int32)),
            DeclarationNode = Node(37),
        };
        var declaration = new LocalFunctionStatement(helper, []);
        var call = Run(UsesFragments.Call(helper, null));
        var exit = new ReturnStatement(Literal(u.F.Int32, 0L), u.F.Int32);
        Statement[] code = afterReturn ? [call, exit, declaration] : [call, declaration, exit];
        var outer = c.Static("Outer", tier == "borrowed" ? [parameter] : [], tier == "owned"
            ? [new LocalDeclarationStatement(owned, UsesFragments.New(u.F.Engine, null, [])), .. code]
            : code);

        var diagnostics = c.Analyze(outer);

        if(tier is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("MIST0269", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void AHoistedLocalFunctionCannotCaptureATaskHoldingALease(bool afterReturn, bool holdsLease)
    {
        var u = c.U;
        var lease = Lent("lease", "borrowed", u.F.Engine);
        var pending = new LocalVariable("pending", u.Pending);
        var use = u.Static("Use", u.Pending, holdsLease ? [lease.Parameter!] : []);
        var observe = u.Static("Observe", u.F.Int32, new Parameter("task", u.Pending, default));
        var helper = new Method("Read", u.F.Int32, [], default)
        {
            Body = Block(new ReturnStatement(UsesFragments.Call(observe, null, UsesFragments.Ref(pending)), u.F.Int32)),
            DeclarationNode = Node(37),
        };
        var bound = new LocalDeclarationStatement(pending, UsesFragments.Call(use, null, holdsLease ? [UsesFragments.Ref(lease)] : []));
        var call = Run(UsesFragments.Call(helper, null));
        var declaration = new LocalFunctionStatement(helper, []);
        var exit = new ReturnStatement(Literal(u.F.Int32, 0L), u.F.Int32);
        var outer = c.Static("Outer", [lease], afterReturn ? [bound, call, exit, declaration] : [bound, call, declaration, exit]);

        var diagnostics = c.Analyze(outer);

        if(!holdsLease)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("MIST0601", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AFunctionValueCapturesThisAtTheConversion(bool declarationAfterReturn, bool conversionAfterReturn)
    {
        var u = c.U;
        var helper = new Method("Read", u.F.Int32, [], default)
        {
            Body = Block(new ReturnStatement(OwnedSlotFragments.Access(c.This, u.V), u.F.Int32)),
            DeclarationNode = Node(17),
        };
        var declaration = new LocalFunctionStatement(helper, []);
        var conversion = Run(new FunctionReferenceExpression(Node(37), null, helper, u.Top));
        var exit = new ReturnStatement(Literal(u.F.Int32, 0L), u.F.Int32);
        Statement[] code = conversionAfterReturn ? [exit, conversion, declaration]
            : declarationAfterReturn ? [conversion, exit, declaration]
            : [conversion, declaration, exit];
        var outer = c.On("Outer", code);

        Assert.Equal(ThisTier.ReadonlyRef, c.Results().Signatures.Of(helper).Level);
        var diagnostic = Assert.Single(c.Analyze(outer));
        Assert.Equal("MIST0624", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AClosureIsCheckedEvenWhenItsExpressionCannotRun(bool afterReturn, bool isAsyncBlock)
    {
        var u = c.U;
        var parameter = Lent("lease", "borrowed", u.F.Engine);
        var captured = UsesFragments.Ref(parameter);
        var take = OwnedSlotFragments.Static("Take", u.F.Void, UsesFragments.Taking("owned", u.F.Engine));
        var closure = isAsyncBlock
            ? Run(new AsyncBlockExpression(Node(37), Block(Run(UsesFragments.Call(take, null, captured))), u.Pending, isValueTask: false))
            : Run(new LambdaExpression(Node(37), [], OwnedSlotFragments.Access(captured, u.F.Rpm), null, false, u.Top));
        var exit = new ReturnStatement(Literal(u.F.Int32, 0L), u.F.Int32);
        var outer = c.Static("Outer", [parameter], afterReturn ? [exit, closure] : [closure, exit]);

        var diagnostic = Assert.Single(c.Analyze(outer));
        Assert.Equal("MIST0269", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }
}