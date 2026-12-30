using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ReadonlyAnalysisInputBindingTests
{
    [Fact]
    public void AReadonlyBlockCarriesItsModifierAndActualStorageTarget()
    {
        var f = new BindingFragments();
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("result", f.Built.Type("Int32")));

        var block = Assert.IsType<Block>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("readonly { result = 1; }"), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(block.IsReadonly);
        var write = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(Assert.Single(block.Statements)).Expression);
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
    }

    [Fact]
    public void ABackingFieldWriteCarriesItsEnclosingProperty()
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box");
        var property = new Property("Score", f.Built.Type("Int32"), DeclarationFragments.Public with { IsReadonly = true })
        {
            DeclaringType = box,
        };
        var scope = new BodyScope(new ReceiverScope(box.Scope, box));
        scope.DeclareLocal(new LocalVariable("value", property.Type), HandBuiltModel.Node(), f.Diagnostics);
        var binding = new BindingContext(scope, null) { EnclosingProperty = property };

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("field = value"), binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(property, Assert.IsType<BackingFieldReferenceExpression>(assignment.Target).Property);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyParameterIndexRetainsWhetherTheIndexerIsIntrinsic(bool intrinsic)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var storage = HandBuiltModel.Class("Storage");
        var accessor = new Indexer(integer, [new Parameter("i", integer)],
            DeclarationFragments.Public with { IsIntrinsic = intrinsic })
        {
            DeclaringType = storage,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        storage.IndexersList.Add(accessor);
        var parameter = new Parameter("slots", storage, new ParameterModifier { IsReadonly = true });
        var slots = new LocalVariable("slots", storage) { Parameter = parameter, IsReadonly = true };
        f.Scope.DeclareLocal(slots, HandBuiltModel.Node(), f.Diagnostics);

        var write = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("slots[0] = 1"), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var index = Assert.IsType<IndexExpression>(write.Target);
        Assert.Same(slots, Assert.IsType<LocalReferenceExpression>(index.Receiver).Local);
        Assert.Same(integer, index.ParameterType);
        Assert.Same(intrinsic ? null : accessor, index.Indexer);
    }
}