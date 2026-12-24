using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class ConvertedViewCopyTests
{
    [Theory]
    [InlineData("a field", "view", true, true)]
    [InlineData("a field", "view", false, false)]
    [InlineData("a field", "derived", true, false)]
    [InlineData("a property", "view", true, true)]
    [InlineData("a property", "view", false, false)]
    [InlineData("a field of a variable", "view", true, true)]
    [InlineData("a field of the base itself", "view", true, false)]
    [InlineData("an entry of a creation", "view", true, true)]
    [InlineData("an entry of a creation", "view", false, false)]
    [InlineData("a field that does not name the parameter", "view", true, false)]
    public void AnInheritedMemberAssignedAViewCopiesItsBase(string written, string assigned, bool another, bool copied)
    {
        var derived = Derived(parent);
        var element = parent.TypeParametersList[0];
        var field = new Field("K", written == "a field that does not name the parameter" ? view : element, default, default) { DeclaringType = parent };
        var property = new Property("P", element, default) { DeclaringType = parent };
        var value = HandBuiltRefinements.Local(assigned == "view" ? view : HandBuiltModel.Class("Y", view), "k");

        Runs(derived, written switch
        {
            "a property" => HandBuiltRefinements.Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), property, view), value),
            "a field of a variable" => HandBuiltRefinements.Assign(Read(HandBuiltRefinements.Local(derived, "h"), field), value),
            "a field of the base itself" => HandBuiltRefinements.Assign(Read(HandBuiltRefinements.Local(slots.Closed(parent, view), "h"), field), value),
            "an entry of a creation" => new NewExpression(HandBuiltModel.Node(), derived, [],
                constructor: null, [new ObjectInitializerAssignment(HandBuiltModel.Node(), "K", value, view, member: new FieldResult(field, parent, []))], parameterTypes: null),
            _ => HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), field, view), value),
        });
        HoldAnother(another);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("answers a number", true)]
    [InlineData("answers text", true)]
    [InlineData("answers a class", false)]
    [InlineData("is not public", false)]
    [InlineData("takes an argument", false)]
    [InlineData("has a rival", false)]
    [InlineData("has a rival that takes an argument", true)]
    public void ACallOnAValueReadFromACopyKeepsTheCopyWhereItCanMeanOnlyOneMethod(string method, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var argument = HandBuiltModel.Literal(slots.Int, 1L);
        var answered = method switch
        {
            "answers text" => slots.Refinements.String,
            "answers a class" => HandBuiltModel.Class("An"),
            _ => HandBuiltModel.Struct("Number"),
        };
        var called = Calling(box, answered, method == "is not public" ? Accessibility.Internal : Accessibility.Public);

        if(method == "takes an argument")
        {
            called.ParametersList.Add(new Parameter("n", slots.Int));
        }

        if(method.StartsWith("has a rival", StringComparison.Ordinal))
        {
            var rival = Calling(Derived(box), slots.Int, Accessibility.Public);
            rival.ParametersList.AddRange(method == "has a rival" ? [] : [new Parameter("n", slots.Int)]);
        }

        Runs(derived, Call(Held(parent.TypeParametersList[0]), called, method == "takes an argument" ? [argument] : []));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("text", true)]
    [InlineData("an object", false)]
    public void TextReadFromACopyKeepsTheCopyWhereTheOverloadItIsHandedToTakesText(string taken, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var text = Call(Held(parent.TypeParametersList[0]), Calling(box, slots.Refinements.String, Accessibility.Public));
        var (selected, rival) = taken == "text" ? (slots.Refinements.String, (IMistType)UnknownType.Instance) : (UnknownType.Instance, slots.Refinements.String);

        Runs(derived, Call(null, Overloaded(HandBuiltModel.Class("Writer"), selected, rival), text));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a constructor", "a number", true)]
    [InlineData("a constructor", "a union", true)]
    [InlineData("a constructor", "a union with unknown", true)]
    [InlineData("a method", "a union", true)]
    [InlineData("a method", "a union in a tuple", true)]
    [InlineData("a method that needs the written types", "a union with unknown", false)]
    [InlineData("a field", "a number", true)]
    [InlineData("a field", "a union", true)]
    [InlineData("a field", "a union with unknown", false)]
    [InlineData("a field", "a union in a tuple", false)]
    public void AChoiceOverAUnionReadFromACopyKeepsTheBaseGenericOnlyWhereTheCopyNeedsATypeCSharpCannotName(string handed, string chosen, bool copied)
    {
        var derived = Handed(handed);
        IMistType type = chosen == "a number" ? slots.Int : new UnionType([chosen == "a union with unknown" ? UnknownType.Instance : slots.Int, slots.Refinements.String]);
        var one = HandBuiltModel.Literal(slots.Int, 1L);
        Expression scrutinee = Read(Held(parent.TypeParametersList[0]), new Field("N", type, default, default) { DeclaringType = box });
        Pattern tested = PatternFragments.Test(slots.Refinements.String);

        if(chosen == "a union in a tuple")
        {
            var pair = new TupleType([type, slots.Int]);
            scrutinee = new TupleLiteralExpression(HandBuiltModel.Node(), [scrutinee, one], [null, null], pair);
            tested = new TuplePattern(HandBuiltModel.Node(), [tested, PatternFragments.Any(slots.Int)], pair, null, null);
        }

        Runs(derived, PatternFragments.Switch(scrutinee, slots.Int, PatternFragments.Arm(tested, one), PatternFragments.Arm(PatternFragments.Any(scrutinee.Type), one)));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("text", true, "Pick((string)(this.V.N))")]
    [InlineData("text", false, "Pick(this.V.N)")]
    [InlineData("an optional", true, "Pick((Gem?)(this.V.N))")]
    [InlineData("a class as unknown", true, "Pick((object)(this.V.N))")]
    [InlineData("unknown", true, "Pick(this.V.N)")]
    [InlineData("a number", true, "Pick(this.V.N)")]
    public void AnArgumentReadFromACopyIsWrittenInItsTypeWhereNullWouldHaveNoClassToPickTheOverloadBy(string read, bool another, string expected)
    {
        var gem = HandBuiltModel.Class("Gem");
        var type = read switch
        {
            "text" => slots.Refinements.String,
            "an optional" => new UnionType([gem, slots.Refinements.Built.Type("Void")]),
            "a class as unknown" => gem,
            "unknown" => UnknownType.Instance,
            _ => slots.Int,
        };
        var derived = Chain(parent, "tuple");
        HoldAnother(another);
        Expression value = Read(Held(parent.TypeParametersList[0]), new Field("N", type, default, default) { DeclaringType = box });
        value = read == "a class as unknown" ? new ImplicitConversionExpression(HandBuiltModel.Node(), value, UnknownType.Instance, []) : value;
        var call = Call(null, Method(derived, "Pick", value.Type), value);
        Runs(derived, call);
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("a pattern over text", true, "(string)this.V.N is var x")]
    [InlineData("a pattern over text", false, "this.V.N is var x")]
    [InlineData("a pattern over a class another derives from", true, "(Gem)this.V.N is var x")]
    [InlineData("a pattern over a number", true, "this.V.N is var x")]
    [InlineData("a tuple literal", true, "((Gem)(this.V.N), 1)")]
    [InlineData("a tuple literal", false, "(this.V.N, 1)")]
    public void AValueReadFromACopyIsWrittenInItsTypeWhereCSharpTakesTheTypeFromTheValue(string holder, bool another, string expected)
    {
        var gem = HandBuiltModel.Class("Gem");
        _ = HandBuiltModel.Class("Ruby", gem);
        var type = holder switch { "a pattern over text" => slots.Refinements.String, "a pattern over a number" => slots.Int, _ => gem };
        var derived = Chain(parent, "tuple");
        HoldAnother(another);
        var read = Read(Held(parent.TypeParametersList[0]), new Field("N", type, default, default) { DeclaringType = box });
        Expression held = holder == "a tuple literal"
            ? new TupleLiteralExpression(HandBuiltModel.Node(), [read, HandBuiltModel.Literal(slots.Int, 1L)], [null, null], new TupleType([gem, slots.Int]))
            : new IsPatternExpression(HandBuiltModel.Node(), read, PatternFragments.Any(type, new LocalVariable("x", type)), slots.Int);
        Runs(derived, held);
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(expected, BodyEmitter.Render(held, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("an argument", true, "Pick((string)(x.N))")]
    [InlineData("an argument", false, "Pick(x.N)")]
    [InlineData("the view itself", true, "Pick((object)(x))")]
    [InlineData("a receiver", true, "((string)x.N).Size")]
    [InlineData("an operand", true, "((string)x.N) + ((string)x.N)")]
    public void AValueReadThroughAViewAPatternBindsFromACopyIsWrittenInItsType(string used, bool another, string expected)
    {
        var text = slots.Refinements.String;
        var derived = Chain(parent, "tuple");
        HoldAnother(another);
        var bound = new LocalVariable("x", view);
        var held = HandBuiltRefinements.Read(bound);
        var read = Read(held, new Field("N", text, default, default) { DeclaringType = box });
        Expression use = used switch
        {
            "an argument" => Call(null, Method(derived, "Pick", text), read),
            "the view itself" => Call(null, Method(derived, "Pick", view), held),
            "a receiver" => Read(read, new Field("Size", slots.Int, default, default) { DeclaringType = HandBuiltModel.Class("Holder") }),
            _ => new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Add, read, text),
        };
        Runs(derived, new IsPatternExpression(HandBuiltModel.Node(), Held(parent.TypeParametersList[0]), PatternFragments.Any(view, bound), slots.Int));
        Runs(derived, use);
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(expected, BodyEmitter.Render(use, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("a constructor", true, true)]
    [InlineData("a method", true, true)]
    [InlineData("a method that needs the written types", true, false)]
    [InlineData("a method that needs the written types", false, true)]
    [InlineData("a field", true, false)]
    [InlineData("a field", false, true)]
    public void ABaseCopiedOnlyWithTheWrittenTypesStaysGenericWhereAnObjectMayRedeclareTheOperatorAppliedToABoundView(string handed, bool redeclares, bool copied)
    {
        var derived = Handed(handed);
        var own = Named("Y", view);
        var negate = new Operator(OperatorKind.Minus, slots.Int, [new Parameter("a", box)], default) { DeclaringType = box };
        own.OperatorsList.AddRange(redeclares ? [new Operator(OperatorKind.Minus, slots.Int, [new Parameter("a", own)], default) { DeclaringType = own }] : []);
        var bound = new LocalVariable("x", view);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Held(parent.TypeParametersList[0]), PatternFragments.Any(view, bound), slots.Int);
        var applied = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, HandBuiltRefinements.Read(bound), slots.Int) { Operator = negate };

        Runs(derived, new BinaryExpression(HandBuiltModel.Node(), test, BinaryOperatorKind.LogicalAnd, applied, slots.Int));

        Assert.Equal(copied, Copied(parent));
    }

    [Fact]
    public void AnEntryAddedFromACopyIsWrittenInItsType()
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        var text = Read(Held(parent.TypeParametersList[0]), new Field("N", slots.Refinements.String, default, default) { DeclaringType = box });
        var add = Method(HandBuiltModel.Class("Shelf"), "Add", slots.Refinements.String);
        Runs(derived, text);
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), memberName: null, text, targetType: null, add) { AddParameterTypes = [slots.Refinements.String] };

        Assert.Equal("(string)(this.V.N)", BodyEmitter.RenderInitialized(entry, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("a member of a class over it", "Pick((string)(b.N))")]
    [InlineData("the parameter's own value", "Pick((object)(b))")]
    public void AnArgumentReadInsideACopyFromItsOwnParameterIsWrittenInItsType(string read, string expected)
    {
        var element = parent.TypeParametersList[0];
        var ofMember = read == "a member of a class over it";
        var held = HandBuiltRefinements.Local(ofMember ? slots.Closed(box, element) : element, "b");
        Expression value = ofMember ? Read(held, new Field("N", slots.Refinements.String, default, default) { DeclaringType = box }) : held;
        var call = Call(null, Method(parent, "Pick", value.Type), value);
        var written = "";

        _ = InTheCopy(() => written = BodyEmitter.Render(call, new DiagnosticBag()));

        Assert.Equal(expected, written);
    }

    [Fact]
    public void ABaseWhoseConstructorsFillItIsCopiedWhereAClosingHasNoDefault()
    {
        _ = Chain(parent, "tuple");
        parent.FieldsList.Add(new Field("V", parent.TypeParametersList[0], default, default) { DeclaringType = parent });
        var other = HandBuiltModel.Struct("M");
        other.ConstructorsList.Add(new Constructor("M", other, [], default) { DeclaringType = other });
        HoldAnother(true);
        _ = slots.Closed(parent, other);

        Assert.True(Copied(parent));
    }

    private ClassType Handed(string handed)
    {
        HoldAnother(true);

        if(handed == "a constructor")
        {
            return Chain(parent, "tuple");
        }

        var derived = Derived(parent);
        var element = parent.TypeParametersList[0];
        var held = HandBuiltRefinements.Local(view, "k");
        Runs(derived, handed == "a field"
            ? HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), new Field("K", element, default, default) { DeclaringType = parent }, view), held)
            : Call(null, Method(parent, "Look", element), held));

        if(handed == "a method that needs the written types")
        {
            Runs(derived, Call(Held(element), Calling(box, slots.Refinements.String, Accessibility.Public)));
        }

        return derived;
    }

    private FieldReferenceExpression Held(IMistType type)
    {
        var field = new Field("V", type, default, default) { DeclaringType = parent };
        parent.FieldsList.Add(field);
        return new FieldReferenceExpression(HandBuiltModel.Node(), field, view);
    }

    private static Method Calling(ClassType owner, IMistType result, Accessibility accessibility)
    {
        var method = new Method("Get", result, [], new MemberModifiers { Accessibility = accessibility }) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }
}