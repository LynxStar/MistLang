using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FormattingCompoundSiteTests
{
    [Fact]
    public void StringAppendSelectsTheTargetAndAppendedValue()
    {
        var text = Intrinsic("String");
        var target = Local("line", text);
        var value = Local("item", HandBuiltModel.Class("Item"));
        var append = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, text, null, IncrementForm.None);

        Assert.Collection(FormattingCallbacks.Sites(append),
            site => Assert.Same(target, site),
            site => Assert.Same(value, site));
    }

    [Fact]
    public void NumericAdditionDoesNotSelectFormattingSites()
    {
        var wide = Intrinsic("Int64");
        var target = Local("total", wide);
        var value = Local("count", Intrinsic("Int32"));
        var add = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, wide, null, IncrementForm.None);

        Assert.Empty(FormattingCallbacks.Sites(add));
    }

    [Fact]
    public void ADeclaredAdditionReturningStringDoesNotImplicitlyFormatItsOperands()
    {
        var text = Intrinsic("String");
        var item = HandBuiltModel.Class("Item");
        var plus = new Operator(OperatorKind.Plus, text, [new Parameter("line", text), new Parameter("item", item)],
            new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = item,
        };
        var add = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Local("line", text), BinaryOperatorKind.Add, Local("item", item), text, plus, IncrementForm.None);

        Assert.Empty(FormattingCallbacks.Sites(add));
    }

    [Fact]
    public void AnInvalidStringIncrementDoesNotFormatDespiteItsStorageType()
    {
        var text = Intrinsic("String");
        var increment = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Local("line", text), BinaryOperatorKind.Add, HandBuiltModel.Literal(Intrinsic("Int32"), 1L),
            text, null, IncrementForm.Postfix)
        {
            ResultType = ErrorType.Instance,
        };

        Assert.Empty(FormattingCallbacks.Sites(increment));
    }

    private static ClassType Intrinsic(string name)
    {
        return new ClassType(name, "Standard", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true },
        };
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}