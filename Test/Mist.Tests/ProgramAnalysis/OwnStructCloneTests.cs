using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 6.1 and 6.6 for a copy of an owned struct's <c>this</c>: in the type's own <c>Clone()</c> no clone
/// of <c>this</c> is made, so a local copied from it shares the receiver's owned fields and returning it is refused once, at
/// every leaf that returns it; anywhere else the copy is a construction, so it needs only what its clone needs of <c>this</c>.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnStructCloneTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly StructType pair = Owned("Pair");
    private readonly StructType point = Owned("Point");
    private readonly ClassType car = Class("Car", new MemberModifiers { IsOwned = true });
    public OwnStructCloneTests()
    {
        _ = Hold(pair, "E", f.Engine);
        _ = Hold(point, "X", f.Int32);
        _ = Hold(car, "E", f.Engine);
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine, DeclaredThisTier = ThisTier.Frozen });
    }

    [Theory]
    [InlineData("the copy", "Pair", new[] { "MIST0263" })]
    [InlineData("a selection of the copy and a construction", "Pair", new[] { "MIST0263" })]
    [InlineData("a copy of the copy", "Pair", new[] { "MIST0263" })]
    [InlineData("the copy", "Point", new string[0])]
    [InlineData("a construction", "Pair", new string[0])]
    public void AStructsOwnCloneReturningACopyOfThisIsRefusedOnceUnlessTheStructIsCopyable(string returned, string type, string[] expected)
    {
        var self = type == "Pair" ? pair : point;
        var me = Local("me", self, infers: true);
        var again = Local("again", self, infers: true);
        var copy = type == "Point" ? (Expression)This(self) : new CloneExpression(HandBuiltModel.Node(), This(self)) { PendingInto = me };
        List<Statement> statements = [Declare(me, copy)];
        Expression value = returned switch
        {
            "the copy" => Returned(me),
            "a selection of the copy and a construction" => Select(self, Returned(me), New(self)),
            "a copy of the copy" => Returned(again),
            _ => New(self),
        };
        if(returned == "a copy of the copy")
        {
            statements.Add(Declare(again, new CloneExpression(HandBuiltModel.Node(), Ref(me)) { PendingInto = again, PendingFrom = me }));
        }

        statements.Add(new ReturnStatement(value, self));
        var clone = Member(self, "Clone", statements);
        using var entered = Entered();

        Assert.Equal(expected, Diagnose(clone).Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ACopyOfAStructsThisReturnedByAnyOtherMemberIsAClone()
    {
        var me = Local("me", pair, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), This(pair)) { PendingInto = me };
        var member = Member(pair, "Copy", [Declare(me, copy), new ReturnStatement(Ref(me), pair)]);
        using var entered = Entered();

        Assert.Empty(Diagnose(member));
        Assert.False(LocalOwnership.IsElided(copy));
    }

    [Theory]
    [InlineData("an owned struct", "the copy", ThisTier.ReadonlyRef)]
    [InlineData("an owned struct", "a switch of the copy and a construction", ThisTier.ReadonlyRef)]
    [InlineData("an owned struct", "a coalescing of a construction and the copy", ThisTier.ReadonlyRef)]
    [InlineData("an owned struct", "a switch of this uncloned and a construction", ThisTier.Borrowed)]
    [InlineData("an owned class", "the copy", ThisTier.Borrowed)]
    [InlineData("an owned class", "a switch of the copy and a construction", ThisTier.ReadonlyRef)]
    [InlineData("an owned class", "a coalescing of a construction and the copy", ThisTier.ReadonlyRef)]
    [InlineData("an owned class", "a switch of this uncloned and a construction", ThisTier.Borrowed)]
    [InlineData("an owned class", "a copy of a switch whose every arm is this", ThisTier.Borrowed)]
    public void ACopyOfThisChangedThroughItsFieldNeedsOfThisWhatTheCopyNeeds(string holder, string value, ThisTier needed)
    {
        ConcreteType self = holder == "an owned struct" ? pair : car;
        var field = self.FieldsList[0];
        var me = Local("me", self, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), This(self)) { PendingInto = me };
        Expression initializer = value switch
        {
            "a switch of the copy and a construction" => Select(self, copy, New(self)),
            "a coalescing of a construction and the copy" => new CoalesceExpression(HandBuiltModel.Node(), New(self), copy, self),
            "a switch of this uncloned and a construction" => Select(self, This(self), New(self)),
            "a copy of a switch whose every arm is this" => new CloneExpression(HandBuiltModel.Node(), Select(self, This(self), This(self))) { PendingInto = me },
            _ => copy,
        };
        var member = f.Body(self, "M", null, Declare(me, initializer), Run(CallOn(Access(Ref(me), field), f.Rev)));
        using var entered = Entered();

        Assert.Equal(needed, new ThisTiers().Inferred(member));
    }

    private static CloneExpression Returned(LocalVariable local)
    {
        return new CloneExpression(HandBuiltModel.Node(), Ref(local)) { PendingFrom = local };
    }

    private static Method Member(StructType self, string name, IEnumerable<Statement> statements)
    {
        var method = new Method(name, self, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = self, Body = HandBuiltModel.Block([.. statements]) };
        self.MethodsList.Add(method);
        return method;
    }

    private IReadOnlyList<Diagnostic> Diagnose(Method member)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), member.Body!, member: member), .. f.Model.Analyze(new TierInferenceAnalyzer(), member.Body!, member: member)];
    }

    private IDisposable Entered()
    {
        IReadOnlyList<MistType> types = [pair, point, car, .. f.Types];
        f.Model.Model.Clones = new CloneDerivation(types);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private SwitchExpression Select(IMistType type, Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second)], type);
    }

    private static StructType Owned(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
    }
}