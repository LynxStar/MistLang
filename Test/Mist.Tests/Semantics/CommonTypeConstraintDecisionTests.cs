using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CommonTypeConstraintDecisionTests
{
    [Fact]
    public void DistinctParametersInferTheirSharedConstraintRatherThanItsAncestor()
    {
        var model = new HandBuiltModel();
        var ancestor = HandBuiltModel.Class("Ancestor");
        var common = HandBuiltModel.Class("Common", ancestor);
        var (left, right) = Parameters([common], [common]);

        Assert.Same(common, CommonTypeInference.Infer([left, right], primitive => model.Type(primitive.Name)));
        Assert.Same(common, CommonTypeInference.Infer([right, left], primitive => model.Type(primitive.Name)));
    }

    [Fact]
    public void UnrelatedConstraintsDoNotProvideACommonType()
    {
        var model = new HandBuiltModel();
        var (left, right) = Parameters([HandBuiltModel.Class("LeftBase")], [HandBuiltModel.Class("RightBase")]);

        Assert.Null(CommonTypeInference.Infer([left, right], primitive => model.Type(primitive.Name)));
        Assert.Null(CommonTypeInference.Infer([right, left], primitive => model.Type(primitive.Name)));
    }

    [Fact]
    public void IncomparableSharedConstraintsDoNotProvideAUniqueCommonType()
    {
        var model = new HandBuiltModel();
        var first = new AbstractType("First", "Probe", new Scope(null), null, null);
        var second = new AbstractType("Second", "Probe", new Scope(null), null, null);
        var (left, right) = Parameters([first, second], [second, first]);

        Assert.Null(CommonTypeInference.Infer([left, right], primitive => model.Type(primitive.Name)));
        Assert.Null(CommonTypeInference.Infer([right, left], primitive => model.Type(primitive.Name)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstrainedTupleLiteralCanUseAnExistingTupleType(bool withInterner)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Owner");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var element = new LocalReferenceExpression(number.Node, new LocalVariable("element", source));
        var natural = model.Interner.GetOrCreateTupleType([source, number.Type]);
        var target = model.Interner.GetOrCreateTupleType([bound, number.Type]);
        var literal = new TupleLiteralExpression(number.Node, [element, number], [null, null], natural);
        var typed = new LocalReferenceExpression(number.Node, new LocalVariable("typed", target));
        var nonliteral = new LocalReferenceExpression(number.Node, new LocalVariable("other", natural));

        Assert.Same(withInterner ? target : null, CommonTypeInference.Infer(
            [literal, typed], primitive => model.Type(primitive.Name), withInterner ? model.Interner : null));
        Assert.Null(CommonTypeInference.Infer([nonliteral, typed], primitive => model.Type(primitive.Name), model.Interner));
    }

    private static (Expression Left, Expression Right) Parameters(IMistType[] leftConstraints, IMistType[] rightConstraints)
    {
        var owner = HandBuiltModel.Class("Owner<,>");
        var left = new TypeParameter("T", 0, owner.Scope, owner);
        var right = new TypeParameter("U", 1, owner.Scope, owner);
        owner.TypeParametersList.AddRange([left, right]);
        left.ConstraintsList.AddRange(leftConstraints.Select(type => new TypeConstraint(type)));
        right.ConstraintsList.AddRange(rightConstraints.Select(type => new TypeConstraint(type)));

        return (new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("left", left)),
            new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("right", right)));
    }
}