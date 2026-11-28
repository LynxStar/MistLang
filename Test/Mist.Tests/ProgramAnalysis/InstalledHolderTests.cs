using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// drop-semantics Requirement 5.9 over hand-built bodies: while a with installs a field, the field and every holder above it
/// are lent to the scope, so nothing that could end the installed value runs inside it. Each such act is one refusal; reads,
/// frozen lends, changes of a sibling and anything after the scope stay admitted. Borrowing the whole holder is refused as
/// owned-fields Requirement 16.10 refuses it while a field is lent, and an act another rule already refuses (a write through
/// a reading lease, a refused capture) is that rule's single report.
/// </summary>
[Trait("Tier", "2")]
public sealed class InstalledHolderTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("moves the holder")]
    [InlineData("replaces the holder")]
    [InlineData("assigns the field")]
    [InlineData("lends the holder borrowed")]
    [InlineData("calls a member that replaces the field")]
    [InlineData("swaps the holder")]
    [InlineData("replaces the holder by exchange")]
    [InlineData("sets a property that writes the field")]
    [InlineData("borrows the holder into a local")]
    public void AnActThatCouldEndTheInstalledFieldIsRefusedOnce(string act)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var refused = Assert.Single(Analyze(h, Act(act, h)));

        Assert.Equal("MIST0479", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("lends the holder frozen")]
    [InlineData("reads the field")]
    [InlineData("calls a member that replaces a sibling")]
    [InlineData("sets a property that writes a sibling")]
    [InlineData("freezes the holder into a local")]
    public void AnActThatLeavesTheInstalledFieldAloneIsAdmitted(string act)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);

        Assert.Empty(Analyze(h, Act(act, h)));
    }

    [Fact]
    public void TheHolderMovesFreelyOnceTheScopeEnds()
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)), With(Field(h, f.First), HandBuiltModel.Block()), Run(f.Call(Kill(), Ref(h))));

        Assert.Empty(f.AnalyzeMoves(body));
    }

    [Theory]
    [InlineData("borrowed ref", "replaces the holder", true)]
    [InlineData("borrowed ref", "replaces the holder after the scope", false)]
    [InlineData("borrowed", "assigns the field", true)]
    [InlineData("borrowed", "reads the field", false)]
    [InlineData("frozen", "assigns the field", false)]
    [InlineData("frozen", "sets a property that writes the field", false)]
    [InlineData("frozen", "calls a member that replaces the field", false)]
    public void AParameterHolderIsLentToTheScopeToo(string tier, string act, bool refused)
    {
        var modifier = new ParameterModifier(IsReadonly: false, IsRef: tier == "borrowed ref", tier == "frozen" ? OwnershipKind.Frozen : OwnershipKind.Borrowed);
        var parameter = new Parameter("h", f.Holder, modifier) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var h = new LocalVariable("h", f.Holder) { Parameter = parameter, Ownership = modifier.Ownership, IsRef = modifier.IsRef };
        var after = act == "replaces the holder after the scope";
        var acted = Act(after ? "replaces the holder" : act, h);
        var scope = With(Field(h, f.First), after ? HandBuiltModel.Block() : HandBuiltModel.Block(acted));
        var body = after ? HandBuiltModel.Block(scope, acted) : HandBuiltModel.Block(scope);

        var found = f.AnalyzeMoves(body);

        Assert.Equal(refused ? ["MIST0479"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithOverAFieldOfThisLendsThisToTheScope(bool assigns)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Holder);
        Statement act = assigns
            ? Run(new AssignmentExpression(HandBuiltModel.Node(37), OwnedSlotFragments.Access(self, f.First, 37), f.New(2), f.Token))
            : Run(f.Call(f.Peek, OwnedSlotFragments.Access(self, f.First)));
        var body = HandBuiltModel.Block(With(OwnedSlotFragments.Access(self, f.First), HandBuiltModel.Block(act)));
        var member = new Method("Run", f.Void, [], default) { DeclaringType = f.Holder, DeclaredThisTier = ThisTier.Borrowed, Body = body };
        f.Holder.MethodsList.Add(member);

        var found = f.AnalyzeMoves(body, ThisPlaces.Root(member, body));

        Assert.Equal(assigns ? ["MIST0479"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APassOfTheHolderInsideARefusedCaptureIsTheCapturesReport(bool captured)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var pass = Run(f.Call(Kill(), Ref(h)));

        var found = Analyze(h, captured ? Run(f.Lambda(HandBuiltModel.Block(pass))) : pass);

        Assert.Equal(captured ? [] : ["MIST0479"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInferredLocalOfTheHolderIsAtMostFrozenInsideTheScope(bool writesSibling)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var r = new LocalVariable("r", f.Holder) { InfersOwnership = true };
        Statement use = writesSibling
            ? Run(new AssignmentExpression(HandBuiltModel.Node(), Field(r, f.Second), f.New(2), f.Token))
            : Run(f.Call(f.Peek, Field(r, f.First)));
        var body = HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)), With(Field(h, f.First), HandBuiltModel.Block(Declare(r, Ref(h)), use)), Run(f.Call(Kill(), Ref(h))));

        var locals = LocalOwnership.For(body);

        Assert.Equal(writesSibling, locals.Failed(r));
        Assert.Equal(writesSibling ? ThisTier.Borrowed : ThisTier.Frozen, locals.Of(r));
    }

    private IReadOnlyList<Diagnostic> Analyze(LocalVariable h, Statement act)
    {
        return f.AnalyzeMoves(HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)), With(Field(h, f.First), HandBuiltModel.Block(act))));
    }

    private Statement Act(string act, LocalVariable h)
    {
        var at = new LocalReferenceExpression(HandBuiltModel.Node(37), h);
        return act switch
        {
            "moves the holder" => Run(f.Call(Kill(), at)),
            "replaces the holder" => Run(new AssignmentExpression(HandBuiltModel.Node(37), at, f.New(2, f.Holder), f.Holder)),
            "assigns the field" => Run(new AssignmentExpression(HandBuiltModel.Node(37), Field(h, f.First, 37), f.New(2), f.Token)),
            "lends the holder borrowed" => Run(f.Call(Lender(OwnershipKind.Borrowed), at)),
            "lends the holder frozen" => Run(f.Call(Lender(OwnershipKind.Frozen), at)),
            "reads the field" => Run(f.Call(f.Peek, Field(h, f.First))),
            "calls a member that replaces the field" => Run(Calling(at, Replacing(f.First))),
            "swaps the holder" => Run(new SwapExpression(HandBuiltModel.Node(37), at, f.New(2, f.Holder), f.Holder)),
            "replaces the holder by exchange" => Run(new ReplaceExpression(HandBuiltModel.Node(37), at, f.New(2, f.Holder), f.Holder)),
            "sets a property that writes the field" => Run(Setting(at, f.First)),
            "sets a property that writes a sibling" => Run(Setting(at, f.Second)),
            "borrows the holder into a local" => Declare(f.Local("b", f.Holder, OwnershipKind.Borrowed), at),
            "freezes the holder into a local" => Declare(f.Local("b", f.Holder, OwnershipKind.Frozen), at),
            _ => Run(Calling(at, Replacing(f.Second))),
        };
    }

    private static MemberAccessExpression Field(LocalVariable holder, Field field, int offset = 0)
    {
        return OwnedSlotFragments.Access(new LocalReferenceExpression(HandBuiltModel.Node(offset), holder), field, offset);
    }

    private Method Kill()
    {
        return new Method("Kill", f.Void, [Owned("h", f.Holder)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private Method Lender(OwnershipKind tier)
    {
        return new Method("Lend", f.Void, [Tiered("h", f.Holder, tier)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private Method Replacing(Field field)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Holder);
        var replace = new AssignmentExpression(HandBuiltModel.Node(), OwnedSlotFragments.Access(self, field), f.New(3), f.Token);
        var method = new Method("Reset" + field.Name, f.Void, [], default) { DeclaringType = f.Holder, DeclaredThisTier = ThisTier.Borrowed, Body = HandBuiltModel.Block(Run(replace)) };
        f.Holder.MethodsList.Add(method);
        return method;
    }

    private AssignmentExpression Setting(Expression holder, Field field)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Holder);
        var write = new AssignmentExpression(HandBuiltModel.Node(), OwnedSlotFragments.Access(self, field), f.New(3), f.Token);
        var property = new Property("Set" + field.Name, f.Int32, default)
        {
            DeclaringType = f.Holder,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(write)) },
        };
        f.Holder.PropertiesList.Add(property);
        var target = new MemberAccessExpression(HandBuiltModel.Node(37), holder, property.Name, f.Int32, member: new PropertyResult(property, holder.Type, []));
        return new AssignmentExpression(HandBuiltModel.Node(37), target, HandBuiltModel.Literal(f.Int32, 2L), f.Int32);
    }

    private InvocationExpression Calling(Expression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(37), receiver, method.Name, f.Void);
        return new InvocationExpression(HandBuiltModel.Node(37), callee, [], f.Void, method, []);
    }
}