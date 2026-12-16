using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ForwardedConstructorConstraintTests
{
    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct, false, false, true)]
    [InlineData(TypeParameterConstraintKind.Stampable, false, false, true)]
    [InlineData(TypeParameterConstraintKind.Struct, true, false, false)]
    [InlineData(TypeParameterConstraintKind.Stampable, true, false, false)]
    [InlineData(TypeParameterConstraintKind.Struct, false, true, false)]
    public void AValueTypeBoundForwardsOnlyAnEffectiveConstructorConstraint(
        TypeParameterConstraintKind bound, bool setsRequiredMembers, bool targetAlsoRequiresStruct, bool refuses)
    {
        var fragment = new DeclarationFragments();
        var box = fragment.Class("Box");
        var required = DeclarationFragments.Parameter(box, box.Scope, "Item");
        required.ConstraintsList.Add(new ConstructorConstraint([]));
        if(targetAlsoRequiresStruct)
        {
            required.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        }

        var alias = fragment.Alias("Pair", fragment.Built.Type("Int32"));
        _ = DeclarationFragments.Parameter(alias, alias.Scope, "Unused");
        var forwarded = DeclarationFragments.Parameter(alias, alias.Scope, "Value");
        forwarded.ConstraintsList.Add(new KeywordConstraint(bound));
        var nested = new ConstructedType(box, [forwarded]);
        alias.AliasedType = new TupleType([nested, new ConstructedType(box, [forwarded])]);

        var native = HandBuiltModel.Struct("Native");
        native.Assembly = MistAssembly.Ambient;
        native.HasRequiredMembers = true;
        if(setsRequiredMembers)
        {
            native.ConstructorsList.Add(new Constructor(native.Name, native, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                SetsRequiredMembers = true,
            });
        }

        var use = new TypeClosing(alias, [fragment.Built.Type("Int32"), native], null, HandBuiltModel.Node(), null);
        var refusals = ConstraintAnalyzer.ForwardedConstructorRefusals(use, fragment.Built.Interner, fragment.Built.Model.Clones);

        if(refuses)
        {
            var refusal = Assert.Single(refusals);
            Assert.Same(required, refusal.Parameter);
            Assert.Same(native, refusal.Argument);
            Assert.Same(use.Node, refusal.Node);
        }
        else
        {
            Assert.Empty(refusals);
        }
    }
}