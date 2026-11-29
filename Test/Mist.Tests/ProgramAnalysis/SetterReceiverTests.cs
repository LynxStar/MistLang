using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A property or indexer setter is a member of its receiver at the tier a setter's body has, so every form of write through
/// it is judged as a call of a borrowed member on the holder, and a member that writes one through <c>this</c> needs borrowed.
/// </summary>
[Trait("Tier", "2")]
public sealed class SetterReceiverTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("assignment", OwnershipKind.Frozen, true)]
    [InlineData("assignment", OwnershipKind.Borrowed, false)]
    [InlineData("compound assignment", OwnershipKind.Frozen, true)]
    [InlineData("compound assignment", OwnershipKind.Borrowed, false)]
    [InlineData("coalescing assignment", OwnershipKind.Frozen, true)]
    [InlineData("coalescing assignment", OwnershipKind.Borrowed, false)]
    [InlineData("indexer assignment", OwnershipKind.Frozen, true)]
    [InlineData("indexer assignment", OwnershipKind.Borrowed, false)]
    public void ASetterIsAReceiverUseAtBorrowed(string write, OwnershipKind lease, bool refused)
    {
        var e = Bound(Parameter("e", f.Engine, lease));
        var body = HandBuiltModel.Block(Run(Write(write, Ref(e))));

        var found = Tiers(body, null);

        if(refused)
        {
            var mismatch = Assert.Single(found);
            Assert.Equal("MIST0231", mismatch.Number.Value);
            Assert.StartsWith(write == "indexer assignment" ? "Cannot set 'this[]'" : "Cannot set 'Q'", mismatch.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Fact]
    public void ADotNetSetterIsAReceiverUseAtBorrowed()
    {
        var q = Settable(f.Engine, projected: true);
        var e = Bound(Parameter("e", f.Engine, OwnershipKind.Frozen));

        Assert.Equal("MIST0231", Assert.Single(Tiers(HandBuiltModel.Block(Run(Assign(SetAt(Ref(e), q), Seven()))), null)).Number.Value);
    }

    [Theory]
    [InlineData("this.Q = v", ThisTier.Borrowed)]
    [InlineData("Q = v", ThisTier.Borrowed)]
    [InlineData("this[0] = v", ThisTier.Borrowed)]
    [InlineData("this.First.Q = v", ThisTier.Borrowed)]
    [InlineData("n = this.Q", ThisTier.None)]
    public void AMemberThatSetsAPropertyOfThisNeedsBorrowed(string body, ThisTier expected)
    {
        var holder = body == "this.First.Q = v" ? f.Rig : f.Engine;
        var q = Settable(f.Engine);
        Statement statement = body switch
        {
            "this.Q = v" => Run(Assign(SetAt(This(f.Engine), q), Seven())),
            "Q = v" => Run(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), q), Seven())),
            "this[0] = v" => Run(Write("indexer assignment", This(f.Engine))),
            "this.First.Q = v" => Run(Assign(SetAt(Access(This(f.Rig), f.First), q), Seven())),
            _ => Declare(Local("n", f.Int32), SetAt(This(f.Engine), q)),
        };

        Assert.Equal(expected, new ThisTiers().Required(f.Body(holder, "Use", null, statement)));
    }

    [Fact]
    public void ASetterUnderAFrozenClauseIsReportedOnTheMemberAndAtTheSetter()
    {
        var q = Settable(f.Engine);
        var member = new Method("Fz", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Engine,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(Run(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), q), Seven()))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        f.Engine.MethodsList.Add(member);

        Assert.Equal(["MIST0231", "MIST0232"], Tiers(member.Body!, member).Select(diagnostic => diagnostic.Number.Value).Order());
    }

    private Expression Write(string write, Expression holder)
    {
        if(write == "indexer assignment")
        {
            var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], DeclarationFragments.Public)
            {
                DeclaringType = f.Engine,
                Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(Seven(), f.Int32)) },
                Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            };
            return Assign(new IndexExpression(HandBuiltModel.Node(37), holder, HandBuiltModel.Literal(f.Int32, 0L), f.Int32) { Indexer = indexer }, Seven());
        }

        var q = Settable(f.Engine);
        return write switch
        {
            "compound assignment" => new CompoundAssignmentExpression(HandBuiltModel.Node(), SetAt(holder, q), BinaryOperatorKind.Add, Seven(), f.Int32, null, IncrementForm.None),
            "coalescing assignment" => new AssignmentExpression(HandBuiltModel.Node(), SetAt(holder, q), Seven(), f.Int32, isCoalescing: true),
            _ => Assign(SetAt(holder, q), Seven()),
        };
    }

    private IReadOnlyList<Diagnostic> Tiers(Block body, object? member)
    {
        return f.Model.Analyze(new TierAnalyzer(), body, member: member);
    }

    private LiteralExpression Seven()
    {
        return HandBuiltModel.Literal(f.Int32, 7L);
    }

    private Property Settable(ConcreteType holder, bool projected = false)
    {
        var property = new Property("Q", f.Int32, DeclarationFragments.Public with { IsClrProjected = projected })
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        holder.PropertiesList.Add(property);
        return property;
    }

    private MemberAccessExpression SetAt(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(37), receiver, property.Name, f.Int32, member: new PropertyResult(property, receiver.Type, []));
    }
}