using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReceiverAndCaptureOwnershipTests
{
    private readonly UsesFragments u = new();

    [Theory]
    [InlineData("frozen", ThisTier.Borrowed, "MIST0231")]
    [InlineData("frozen", ThisTier.Owned, "MIST0231")]
    [InlineData("readonly ref", ThisTier.Borrowed, "MIST0231")]
    [InlineData("field of frozen receiver", ThisTier.Borrowed, "MIST0231")]
    [InlineData("explicit this inside callee", ThisTier.Borrowed, "MIST0231")]
    public void AReceiverMustGrantTheMembersLevel(string shape, ThisTier required, string expected)
    {
        var method = new Method("Rev", u.F.Void, [], new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = u.F.Engine,
            DeclaredThisTier = required,
        };
        u.F.Engine.MethodsList.Add(method);
        var isField = shape == "field of frozen receiver";
        var tier = shape == "readonly ref" ? shape : "frozen";
        var receiver = new LocalVariable("receiver", isField ? u.Gauge : u.F.Engine) { Parameter = UsesFragments.Taking(tier, isField ? u.Gauge : u.F.Engine) };
        Expression place = isField ? OwnedSlotFragments.Access(Ref(receiver), u.Inner) : new LocalReferenceExpression(HandBuiltModel.Node(37), receiver);
        if(shape == "explicit this inside callee")
        {
            var wrapper = new Method("RevViaThis", u.F.Void, [], default)
            {
                DeclaringType = u.F.Engine,
                Body = HandBuiltModel.Block(Run(UsesFragments.Call(method, new ThisExpression(HandBuiltModel.Node(), u.F.Engine)))),
            };
            u.F.Engine.MethodsList.Add(wrapper);
            method = wrapper;
        }

        var block = HandBuiltModel.Block(Run(UsesFragments.Call(method, place)));
        List<SourceRoot> roots = [new SourceRoot(block, null, MistAssembly.Synthetic, null)];
        if(method.Body is { } callee)
        {
            roots.Add(new SourceRoot(callee, u.F.Engine, MistAssembly.Synthetic, method));
        }

        var diagnostic = Assert.Single(u.F.Model.Analyze(new OwnershipCheckAnalyzer(), roots, [.. u.F.Types, u.Gauge]));

        Assert.Equal(expected, diagnostic.Number.Value);
    }

    [Theory]
    [InlineData("frozen", "borrowed", "MIST0230")]
    [InlineData("readonly ref", "frozen", "MIST0230")]
    public void AnArgumentCannotBeLentAboveItsWrittenTier(string source, string target, string expected)
    {
        var local = new LocalVariable("value", u.F.Engine) { Parameter = UsesFragments.Taking(source, u.F.Engine) };
        var take = OwnedSlotFragments.Static("Take", u.F.Void, UsesFragments.Taking(target, u.F.Engine));

        Assert.Equal(expected, Assert.Single(Analyze(Run(UsesFragments.Call(take, null, new LocalReferenceExpression(HandBuiltModel.Node(37), local))))).Number.Value);
    }

    [Theory]
    [InlineData(ThisTier.Frozen)]
    [InlineData(ThisTier.ReadonlyRef)]
    public void ADeclaredReadingReceiverCannotWriteAField(ThisTier written)
    {
        var target = new MemberAccessExpression(HandBuiltModel.Node(37), new ThisExpression(HandBuiltModel.Node(), u.Gauge), u.V.Name, u.V.Type, member: new FieldResult(u.V, u.Gauge, []));
        var body = HandBuiltModel.Block(Run(StoreFragments.Assign(target, HandBuiltModel.Literal(u.F.Int32, 1L))));
        var method = new Method("Paint", u.F.Void, [], default) { DeclaringType = u.Gauge, DeclaredThisTier = written, Body = body };
        u.Gauge.MethodsList.Add(method);

        var diagnostic = Assert.Single(u.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. u.F.Types, u.Gauge], u.Gauge, method));

        Assert.Equal("MIST0570", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("constructor", "borrowed", ThisTier.None, null)]
    [InlineData("method", "borrowed", ThisTier.Borrowed, null)]
    [InlineData("method", "borrowed", ThisTier.None, null)]
    [InlineData("method", "borrowed", ThisTier.Frozen, "MIST0232")]
    [InlineData("method", "frozen", ThisTier.ReadonlyRef, "MIST0232")]
    public void LendingThisUsesItsDeclaredOrInferredLevel(string enclosing, string required, ThisTier written, string? expected)
    {
        var self = new ThisExpression(HandBuiltModel.Node(37), u.Gauge);
        var take = OwnedSlotFragments.Static("Take", u.F.Void, UsesFragments.Taking(required, u.Gauge));
        var body = HandBuiltModel.Block(Run(UsesFragments.Call(take, null, self)));
        var method = new Method("Lend", u.F.Void, [], default)
        {
            DeclaringType = u.Gauge,
            Body = body,
            DeclarationNode = HandBuiltModel.Node(),
            DeclaredThisTier = written == ThisTier.None ? null : written,
        };
        var constructor = new Constructor("Gauge", u.Gauge, [], default) { DeclaringType = u.Gauge, Body = body };
        object member;
        if(enclosing == "constructor")
        {
            u.Gauge.ConstructorsList.Add(constructor);
            member = constructor;
        }
        else
        {
            u.Gauge.MethodsList.Add(method);
            member = method;
        }

        var diagnostics = u.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. u.F.Types, u.Gauge], u.Gauge, member);
        if(expected is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal(expected, diagnostic.Number.Value);
            Assert.Equal(38, diagnostic.Position().Start.Column);
        }
    }

    [Theory]
    [InlineData("lambda", "borrowed")]
    [InlineData("lambda", "frozen")]
    [InlineData("lambda", "readonly ref")]
    [InlineData("lambda", "owned")]
    [InlineData("local function", "borrowed")]
    [InlineData("local function", "owned")]
    public void AClosureCannotCaptureAnOwnedBindingOrLease(string closure, string tier)
    {
        var parameter = new Parameter("value", u.F.Engine, LendFragments.Tier(tier));
        var local = tier == "owned" || closure == "local function"
            ? new LocalVariable("value", u.F.Engine) { Ownership = tier == "owned" ? OwnershipKind.Owned : OwnershipKind.Borrowed }
            : new LocalVariable("value", u.F.Engine) { Parameter = parameter };
        var use = new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        var read = OwnedSlotFragments.Access(use, u.F.Rpm);
        Statement statement = closure == "lambda"
            ? Run(new LambdaExpression(HandBuiltModel.Node(37), [], read, null, false, u.F.Model.Interner.GetOrCreateFunctionType([], u.F.Int32)))
            : new LocalFunctionStatement(new Method("Read", u.F.Int32, [], default)
            {
                Body = HandBuiltModel.Block(new ReturnStatement(read, u.F.Int32)),
                DeclarationNode = HandBuiltModel.Node(37),
            }, []);
        var original = new LocalVariable("original", u.F.Engine) { Ownership = OwnershipKind.Owned };
        var body = local.Parameter is not null
            ? HandBuiltModel.Block(statement)
            : local.Ownership == OwnershipKind.Owned
                ? HandBuiltModel.Block(Declare(local, Fresh(u.F.Engine)), statement)
                : HandBuiltModel.Block(Declare(original, Fresh(u.F.Engine)), Declare(local, Ref(original)), statement);
        var owner = new Method("Probe", u.F.Void, local.Parameter is null ? [] : [parameter], new MemberModifiers { IsStatic = true }) { Body = body, DeclaringType = u.Gauge };
        u.Gauge.MethodsList.Add(owner);

        var diagnostic = Assert.Single(u.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. u.F.Types, u.Gauge], u.Gauge, owner));

        Assert.Equal("MIST0269", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    private IReadOnlyList<Diagnostic> Analyze(Statement statement)
    {
        return u.F.Model.Analyze(new OwnershipCheckAnalyzer(), HandBuiltModel.Block(statement), [.. u.F.Types, u.Gauge]);
    }
}