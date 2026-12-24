using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class ConvertedViewCopyTests
{
    [Theory]
    [InlineData("nothing", false)]
    [InlineData("the parameter itself", true)]
    [InlineData("a tuple over the parameter", true)]
    [InlineData("a function over the parameter", true)]
    [InlineData("a location of the parameter", true)]
    public void AViewKeepsItsBaseOnlyWhereTheForwarderCanStandInForEveryMemberReached(string taken, bool withheld)
    {
        var element = box.TypeParametersList[0];
        var member = taken switch
        {
            "nothing" => Method(box, "Size"),
            "the parameter itself" => Method(box, "Has", element),
            "a tuple over the parameter" => Method(box, "Tp", new TupleType([element, slots.Int])),
            "a function over the parameter" => Method(box, "Fn", new FunctionType([], element)),
            _ => Located(element),
        };
        var arguments = member.ParametersList.ConvertAll(parameter => (Expression)HandBuiltRefinements.Local(UnknownType.Instance, "u"));
        Runs(parent, Call(HandBuiltRefinements.Local(view, "b"), member, [.. arguments]));

        Assert.Equal(withheld, SlotBases.Relayed(slots.Refinements.Built.Model).Contains(box));
    }

    [Theory]
    [InlineData("the view itself", false)]
    [InlineData("a type parameter", false)]
    [InlineData("the class over a type parameter", true)]
    public void AViewHandedToAParameterOverACalleesTypeParameterIsWithheld(string parameter, bool withheld)
    {
        var taking = new Method("Take", slots.Int, [], default) { DeclaringType = parent };
        var own = new TypeParameter("U", 0, taking.Scope, null!);
        taking.TypeParametersList.Add(own);
        taking.ParametersList.Add(new Parameter("o", parameter switch
        {
            "the view itself" => view,
            "a type parameter" => own,
            _ => slots.Closed(box, own),
        }));
        parent.MethodsList.Add(taking);
        Runs(parent, Call(null, taking, HandBuiltRefinements.Local(view, "b")));

        Assert.Equal(withheld, SlotBases.Relayed(slots.Refinements.Built.Model).Contains(box));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AViewGivenToADeclaredOperatorIsWithheldWhereTheOperandIsOverTheClassParameter(bool converts, bool open)
    {
        var node = HandBuiltModel.Node();
        var operand = HandBuiltRefinements.Local(view, "b");
        var parameter = new Parameter("a", open ? slots.Closed(box, box.TypeParametersList[0]) : view);
        Expression operation = converts
            ? new CastExpression(node, operand, slots.Int, [new ConversionFunction(new CastOperator(slots.Int, parameter, false, default) { DeclaringType = box }, view, slots.Int)], slots.Int)
            : new UnaryExpression(node, UnaryOperatorKind.Negate, operand, slots.Int) { Operator = new Operator(OperatorKind.Minus, slots.Int, [parameter], default) { DeclaringType = box } };
        Runs(parent, operation);

        Assert.Equal(open, SlotBases.Relayed(slots.Refinements.Built.Model).Contains(box));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AViewReadThroughAReceiverTheBinderAnswersIsWithheld(bool throughBinder)
    {
        var pair = Generic("Pair<,>");
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair));
        var held = new Field("Inner", view, default, default) { DeclaringType = pair };
        pair.FieldsList.Add(held);
        var receiver = throughBinder ? slots.Closed(pair, slots.Int, UnknownType.Instance) : slots.Closed(pair, slots.Int, slots.Int);
        Runs(parent, Read(HandBuiltRefinements.Local(receiver, "p"), held));

        Assert.Equal(throughBinder, SlotBases.Closed(slots.Refinements.Built.Model, []).Contains(box));
    }

    [Fact]
    public void AnOptionalViewEntersAnOptionalClassAndAUnionThroughTheObject()
    {
        var built = slots.Refinements.Built;
        var root = HandBuiltModel.Class("Root");
        var held = built.Interner.GetOrCreateUnionType([view, built.Type("Void")]);
        var taken = built.Interner.GetOrCreateUnionType([root, built.Type("Void")]);
        var union = built.Interner.GetOrCreateUnionType([root, slots.Refinements.String]);

        using(SlotBases.Enter([box], []))
        {
            Assert.Equal(("((Root)(object)", ")"), BodyEmitter.EnteringBase(view, root));
            Assert.Equal(("((Root?)(object?)", ")"), BodyEmitter.EnteringBase(held, taken));
            Assert.Null(BodyEmitter.EnteringBase(taken, taken));
        }

        box.BaseType = root;

        using(SlotBases.Enter([box], []))
        {
            Assert.EndsWith("(((Root)(object)x))", UnionEntry.Entering(view, union, "x"));
        }
    }

    [Fact]
    public void ATestOfAClosingOverAViewAsksForTheClassAndTheRuntimeAdmitsTheBaseItself()
    {
        var holder = slots.Closed(parent, view);
        var writer = new CSharpWriter();

        using(SlotBases.Enter([box], []))
        {
            Assert.Equal("Probe.Base<Probe.Box<object>>", TypeNameEmitter.EmitAsked(holder));
            Assert.Equal("Probe.Base<Probe.Boxǀ1ǀAny>", TypeNameEmitter.EmitBase(holder));
        }

        UnknownClosings.Emit(writer);
        Assert.Contains("|| Names(held, asked);", writer.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClassDerivingFromAClosingWithUnknownWithholdsWhatItsBaseClosesOverTheParameter(bool derives)
    {
        _ = slots.Closed(box, parent.TypeParametersList[0]);
        _ = derives ? Named("G", slots.Closed(parent, UnknownType.Instance)) : null;

        Assert.Equal(derives, UnionSpecialization.Copied(slots.Refinements.Built.Model).Contains(box));
    }

    private Method Located(IMistType element)
    {
        var method = new Method("Bump", slots.Int, [new Parameter("k", element, new ParameterModifier(false, true, default, ByRefDirection.Ref))], default) { DeclaringType = box };
        box.MethodsList.Add(method);
        return method;
    }
}