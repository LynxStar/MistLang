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
/// One mistake, one report, over hand-built bodies: a binding whose one source another rule refuses counts as owned for
/// its users, so its uses are silent, while a binding with a source that proves its tier is judged as before.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefusedSourceTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABindingOfANarrowingNothingProvesOwnedIsSilentAtItsUses(bool unknown)
    {
        var scrutinee = Local("o", unknown ? UnknownType.Instance : f.Engine);
        var gear = Local("g", f.Engine);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(scrutinee), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, gear), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Declare(scrutinee, null), new IfStatement(test, HandBuiltModel.Block(Run(CallOn(Ref(gear), f.Rev, 37))), null));

        Assert.Equal(unknown, LocalOwnership.For(body).RefusedSource(gear));

        if(unknown)
        {
            Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
        }
    }

    [Fact]
    public void ALoopOverACollectionWhoseInstantiationIsRefusedIsSilentAtItsUses()
    {
        var list = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } };
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
        var engines = Local("l", f.Model.Interner.GetOrCreateConstructedType(list, [f.Engine]));
        var x = Local("x", f.Engine);
        var loop = new ForEachStatement(x, Ref(engines), HandBuiltModel.Block(Run(CallOn(Ref(x), f.Rev, 37))));
        var body = HandBuiltModel.Block(Declare(engines, null), loop);

        Assert.True(LocalOwnership.For(body).RefusedSource(x));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Fact]
    public void AStaticFieldTheDeclarationRefusesIsLentSilently()
    {
        var host = Class("Program", default);
        var spare = new Field("Spare", f.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = host };
        host.FieldsList.Add(spare);
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(Run(Call(look, Access(new TypeReferenceExpression(HandBuiltModel.Node(), host), spare, 37))));

        Assert.True(OwnedFieldTypes.RefusedAtDeclaration(spare, f.Clones()));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }
}