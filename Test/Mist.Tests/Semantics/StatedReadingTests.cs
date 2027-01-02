using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StatedReadingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnlyASelectedTypeReadingRecordsTheName(bool pack, bool selectType)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var owner = HandBuiltModel.Class("Owner");
        var named = HandBuiltModel.Class("Count");
        f.Register(named);
        owner.FieldsList.Add(new Field(named.Name, integer, default, DeclarationFragments.Public) { DeclaringType = owner });
        var ctx = new BindingContext(new BodyScope(new TypeScope(f.Types, owner)), null);
        var byValue = f.Function("Pick", integer);
        var slot = BindingFragments.Parameter(byValue, "N");
        slot.IsDependent = true;
        slot.Domain = integer;
        var byType = f.Function("Pick", integer);
        var parameter = BindingFragments.Parameter(byType, "T");
        if(pack)
        {
            parameter.IsDependent = true;
            parameter.PackKind = TypePackKind.Unbracketed;
            parameter.Domain = new ConstructedType(f.Built.Type("Array<,>"), [f.Built.Type("Type"), f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        }

        var node = HandBuiltModel.Node();
        var group = new MethodGroupExpression(node, null, "Pick", [byValue, byType], null);
        var arguments = ParsedSyntax.Parse($"<{named.Name}>", MistParser.WithPositions.ParseTypeArgumentList);
        var bound = Assert.IsType<MethodGroupExpression>(
            StatedMethodArguments.Bind(group, arguments, "Pick", node, ctx, f.Builder));

        Assert.Equal(2, bound.Candidates.Count);
        _ = Assert.Single(bound.StatedCapturesFor(byValue));
        var namings = f.Built.Model.TypeNamings.Namings;
        Assert.Empty(namings);
        var selected = selectType ? byType : byValue;
        bound.SettleStated(selected);
        bound.SettleStated(selected);
        Assert.Equal(selectType ? [named] : Array.Empty<ClassType>(), namings.Select(naming => naming.Named));
        Assert.Empty(f.Diagnostics.Admitted);
    }
}