using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class NominalBasePropertyPatternTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void DiscoveryForwardsAFieldReadOnlyByANamedRefinement()
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var zero = new RefinedType(closing, HandBuiltModel.Node(), "Zero") { Predicate = members };
        var refined = new TypeTestPattern(HandBuiltModel.Node(), zero, null, refinement: members);
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(closing), refined, slots.Refinements.Bool);
        using var bases = SlotBases.Enter(ModelWithTest(closing, refined).Model);

        Assert.Same(id, Assert.Single(SlotBases.Forwards(root)).Member);
        Assert.Contains("{ ǀRef_Id: 0 }", PropertyPatternEmissionTests.Emit(expression));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [Trait("Tier", "2")]
    public void BooleanTestsOfAnOptionalStructUseTheCapturedReceiver(bool switched, bool narrowedBeforeGuard)
    {
        var closing = slots.Closed(root, UnknownType.Instance);
        var optional = new UnionType([closing, slots.Refinements.Built.Type("Void")]);
        var word = new Field("Word", slots.Refinements.String, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = root };
        root.FieldsList.Add(word);
        var regex = new RegexPattern(HandBuiltModel.Node(), word.Type, "word");
        var readWord = new PropertySubpattern(HandBuiltModel.Node(), word.Name, regex, word.Type, new FieldResult(word, root, []));
        var first = new PropertyPattern(HandBuiltModel.Node(), closing, [readWord]);
        var second = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), closing, [first, second]);
        var negated = new NegatedPattern(HandBuiltModel.Node(), optional, both);
        var inline = new PropertyPattern(HandBuiltModel.Node(), closing, [ReadId()]);
        var pattern = new ConjunctionPattern(HandBuiltModel.Node(), closing, narrowedBeforeGuard ? [inline, negated] : [negated, inline]);
        var scrutinee = HandBuiltRefinements.Local(optional);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), optional, null);
        var one = HandBuiltModel.Literal(slots.Int, 1);
        var zero = HandBuiltModel.Literal(slots.Int, 0);
        Expression expression = switched
            ? new SwitchExpression(HandBuiltModel.Node(), scrutinee,
                [new SwitchArm(HandBuiltModel.Node(), pattern, null, one), new SwitchArm(HandBuiltModel.Node(), fallback, null, zero)], slots.Int)
            : new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, slots.Refinements.Bool);

        using var bases = SlotBases.Enter(ModelWithTest(optional, pattern).Model);

        var emitted = PropertyPatternEmissionTests.Emit(expression);
        if(narrowedBeforeGuard)
        {
            Assert.StartsWith("(value?.ǀCopy is { ǀRef_Id: 0 } and var __e1 &&", emitted);
            Assert.Contains("__e1 is { ǀRef_Word: var", emitted);
            Assert.Contains("__e1 is { ǀRef_Id: 0 }", emitted);
        }
        else
        {
            var original = switched ? "__e2" : "__e1";
            var working = switched ? "__e3" : "__e2";
            Assert.Contains($"(var {original}, var {working} and {{ ǀRef_Id: 0 }})", emitted);
            Assert.Contains($"{original}?.ǀCopy is {{ ǀRef_Word: var", emitted);
            Assert.Contains($"{original}?.ǀCopy is {{ ǀRef_Id: 0 }}", emitted);
        }
    }
}