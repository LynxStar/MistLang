using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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
/// Over hand-built bodies: a binding whose one source another rule refuses is judged at its uses like any other binding, and a
/// static field the declaration refuses is lent silently while a value lent beside it is judged.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefusedSourceTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABindingOfANarrowingIsJudgedAtItsUsesWhetherOrNotItIsProvenOwned(bool unknown)
    {
        var scrutinee = Bound(Parameter("o", unknown ? UnknownType.Instance : f.Engine, OwnershipKind.Frozen));
        var gear = Local("g", f.Engine);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(scrutinee), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, gear), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(new IfStatement(test, HandBuiltModel.Block(Run(CallOn(Ref(gear), f.Rev, 37))), null));

        Assert.False(LocalOwnership.For(body).RefusedSource(gear));
        Assert.Equal("MIST0231", f.Model.Analyze(new TierAnalyzer(), body).SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALoopVariableIsJudgedAtItsUsesWhetherOrNotItsCollectionsInstantiationIsRefused(bool refused)
    {
        var list = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
        var engines = Bound(Parameter("l", refused ? f.Model.Interner.GetOrCreateConstructedType(list, [f.Engine]) : f.Model.Interner.GetOrCreateConstructedType(f.Shelf, [f.Engine]), OwnershipKind.Frozen));
        var x = Local("x", f.Engine);
        var loop = new ForEachStatement(x, Ref(engines), HandBuiltModel.Block(Run(CallOn(Ref(x), f.Rev, 37))));
        var body = HandBuiltModel.Block(loop);

        Assert.False(LocalOwnership.For(body).RefusedSource(x));
        Assert.Equal("MIST0231", f.Model.Analyze(new TierAnalyzer(), body).SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("a static field the declaration refuses", "MIST0230")]
    [InlineData("a frozen parameter", "MIST0230")]
    [InlineData("a frozen parameter or a static field the declaration refuses", "MIST0230")]
    public void AStaticFieldTheDeclarationRefusesIsLentAtTheTierItGives(string lent, string? number)
    {
        var host = Class("Program", default);
        var spare = new Field("Spare", f.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = host };
        host.FieldsList.Add(spare);
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        var frozen = Ref(Bound(Parameter("f", f.Engine, OwnershipKind.Frozen)));
        var shared = Access(new TypeReferenceExpression(HandBuiltModel.Node(), host), spare, 37);
        Expression argument = lent switch
        {
            "a frozen parameter" => frozen,
            "a static field the declaration refuses" => shared,
            _ => new CoalesceExpression(HandBuiltModel.Node(), frozen, shared, f.Engine),
        };
        var body = HandBuiltModel.Block(Run(Call(look, argument)));

        Assert.True(OwnedFieldTypes.RefusedAtDeclaration(spare, f.Clones()));
        Assert.Equal(number, f.Model.Analyze(new TierAnalyzer(), body).SingleOrDefault()?.Number.Value);
    }
}