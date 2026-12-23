using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class ConvertedViewCopyTests
{
    [Theory]
    [InlineData("stores it", true)]
    [InlineData("keeps it as unknown", true)]
    [InlineData("writes it in text", true)]
    [InlineData("hands it to itself", true)]
    [InlineData("tests a value against its parameter", true)]
    [InlineData("chooses between it and itself", true)]
    [InlineData("chooses between it and a number", false)]
    [InlineData("chooses between a pair of it and a pair of numbers", false)]
    [InlineData("chooses by its parameter beside another type", false)]
    [InlineData("tests it", false)]
    [InlineData("packs it", false)]
    [InlineData("hands it to a .NET method as unknown", false)]
    [InlineData("hands it beside an overload taking a number", false)]
    [InlineData("hands a number beside an overload taking its parameter", false)]
    public void ABaseStaysGenericWhereItsOtherClosingWouldMeanAnotherThingInACopy(string body, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        _ = slots.Closed(parent, Colour());
        var element = parent.TypeParametersList[0];
        var held = HandBuiltRefinements.Local(element, "k");
        var other = HandBuiltRefinements.Local(UnknownType.Instance, "o");
        var one = HandBuiltModel.Literal(slots.Int, 1L);

        if(body is "keeps it as unknown")
        {
            Does(parent, new LocalDeclarationStatement(new LocalVariable("o", UnknownType.Instance), held));
        }
        else
        {
            Runs(parent, body switch
            {
                "stores it" => HandBuiltRefinements.Assign(HandBuiltRefinements.Local(element, "v"), held),
                "writes it in text" => new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(held)], slots.Refinements.String),
                "hands it to itself" => Call(null, Method(parent, "Take", element), held),
                "tests a value against its parameter" => new IsPatternExpression(HandBuiltModel.Node(), other, PatternFragments.Test(element), slots.Int),
                "chooses between it and itself" => Choice(PatternFragments.Test(slots.Int), held, held),
                "chooses between it and a number" => Choice(PatternFragments.Test(slots.Int), held, one),
                "chooses between a pair of it and a pair of numbers" => Choice(PatternFragments.Test(slots.Int), Pair(held), Pair(one)),
                "chooses by its parameter beside another type" => Choice(PatternFragments.Test(element), one, one, PatternFragments.Test(slots.Int)),
                "tests it" => new IsPatternExpression(HandBuiltModel.Node(), held, PatternFragments.Test(HandBuiltModel.Class("Y", view)), slots.Int),
                "packs it" => Call(null, Packing(), held),
                "hands it to a .NET method as unknown" => Call(null, Method(Native(), "Write", UnknownType.Instance), held),
                "hands it beside an overload taking a number" => Call(null, Overloaded(parent, element, slots.Int), held),
                _ => Call(null, Overloaded(parent, slots.Refinements.String, element), HandBuiltModel.Literal(slots.Refinements.String, "s")),
            });
        }

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ABaseStaysGenericWhereItsOtherClosingHasNoDefaultToStore(bool hasDefault, bool copied)
    {
        var look = Method(parent, "Look", parent.TypeParametersList[0]);
        var derived = Derived(parent);
        derived.MethodsList.Add(new Method("Go", slots.Int, [], default) { DeclaringType = derived, Body = HandBuiltModel.Block(LifetimeFragments.Return(Call(null, look, HandBuiltRefinements.Local(view, "k")))) });
        parent.FieldsList.Add(new Field("V", parent.TypeParametersList[0], default, default) { DeclaringType = parent });
        var other = HandBuiltModel.Struct("M");

        if(!hasDefault)
        {
            other.ConstructorsList.Add(new Constructor("M", other, [], default) { DeclaringType = other });
        }

        HoldAnother(true);
        _ = slots.Closed(parent, other);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a derived class", false, true)]
    [InlineData("the base", false, false)]
    [InlineData("the base", true, true)]
    public void ABaseStaysGenericWhereTheProgramCouldPrintTheNameOfItsClass(string created, bool writesItsText, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        Runs(Registered("Program"), Creation(created == "the base" ? slots.Closed(parent, slots.Int) : derived));

        if(writesItsText)
        {
            _ = Method(parent, "ToString");
        }

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("returns a number", true)]
    [InlineData("chooses between its value and a number", false)]
    [InlineData("stands beside another of its name", false)]
    public void ABaseStaysGenericWhereAGenericMethodThatTakesItWouldMeanAnotherThing(string method, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var tool = Registered("Tool");
        var one = HandBuiltModel.Literal(slots.Int, 1L);
        var show = Showing(tool, value => method == "chooses between its value and a number" ? Choice(PatternFragments.Test(slots.Int), value, one) : one);

        if(method == "stands beside another of its name")
        {
            _ = Showing(tool, _ => one);
        }

        slots.Refinements.Built.Model.GenericCalls.Record(show, [Colour()]);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a class", true)]
    [InlineData("a relevant class", false)]
    [InlineData("an optional relevant class", false)]
    [InlineData("a task", false)]
    public void ABaseStaysGenericWhereACopyWouldReleaseWhatItsParameterHolds(string other, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        _ = slots.Closed(parent, Filler(other));
        Does(parent, new LocalDeclarationStatement(new LocalVariable("y", parent.TypeParametersList[0]), HandBuiltRefinements.Local(parent.TypeParametersList[0], "k")));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a class", true)]
    [InlineData("a relevant class", false)]
    public void ABaseStaysGenericWhereAGenericMethodThatTakesItWouldReleaseItsOwnParameter(string other, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        slots.Refinements.Built.Model.GenericCalls.Record(Showing(Registered("Tool"), value => value), [Filler(other)]);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a class", true)]
    [InlineData("a relevant class", false)]
    public void ABaseStaysGenericWhereACopyWouldReleaseWhatAnAssociatedTypeOfItsParameterHolds(string filler, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var shelf = new AbstractType("IShelf", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Item", 0, shelf.Scope, shelf);
        shelf.TypeSlotsList.Add(slot);
        var item = new AssociatedType(parent.TypeParametersList[0], slot, shelf, []);
        var filled = HandBuiltModel.Class("Shelved");
        filled.BaseAbstractTypes.Add(shelf);
        filled.NestedTypes.Add(new TypeAlias("Item", "Probe", new Scope(null), filled, null!) { AliasedType = Filler(filler) });
        _ = slots.Closed(parent, filled);
        Does(parent, new LocalDeclarationStatement(new LocalVariable("y", item), HandBuiltRefinements.Local(item, "s")));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("reads the base", true)]
    [InlineData("reads a tuple of the base", true)]
    [InlineData("creates a list of numbers", true)]
    [InlineData("creates a list of the base", false)]
    [InlineData("creates a list of lists of the base", false)]
    [InlineData("reads a function of the base", false)]
    [InlineData("names the base", false)]
    [InlineData("names a tuple of the base", false)]
    [InlineData("reads a static member of a list of the base", false)]
    [InlineData("calls a method closed with the base", false)]
    [InlineData("derives from a list of the base", false)]
    [InlineData("implements an abstract over the base", false)]
    public void ABaseStaysGenericWhereATypeClosedOverItCouldPrintTheNameOfItsClass(string mention, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var based = slots.Closed(parent, slots.Int);
        var shelf = Generic("Shelf<>");
        var program = Registered("Program");
        var one = HandBuiltModel.Literal(slots.Int, 1L);

        if(mention == "calls a method closed with the base")
        {
            slots.Refinements.Built.Model.GenericCalls.Record(Inferring(program), [based]);
        }

        if(mention == "derives from a list of the base")
        {
            _ = Named("Shelves", slots.Closed(shelf, based));
        }

        if(mention == "implements an abstract over the base")
        {
            program.BaseAbstractTypes.Add(slots.Closed(Sight(), based));
        }

        Runs(program, mention switch
        {
            "reads the base" => HandBuiltRefinements.Local(based, "b"),
            "reads a tuple of the base" => HandBuiltRefinements.Local(new TupleType([based, slots.Int]), "b"),
            "creates a list of numbers" => Creation(slots.Closed(shelf, slots.Int)),
            "creates a list of the base" => Creation(slots.Closed(shelf, based)),
            "creates a list of lists of the base" => Creation(slots.Closed(shelf, slots.Closed(shelf, based))),
            "reads a function of the base" => HandBuiltRefinements.Local(new FunctionType([based], slots.Int), "f"),
            "names the base" => new TypeLiteralExpression(HandBuiltModel.Node(), based, slots.Int),
            "names a tuple of the base" => new TypeLiteralExpression(HandBuiltModel.Node(), new TupleType([based, slots.Int]), slots.Int),
            "reads a static member of a list of the base" => new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(shelf, based)), "Made", slots.Int),
            _ => one,
        });

        Assert.Equal(copied, Copied(parent));
    }

    private IMistType Filler(string other)
    {
        var named = HandBuiltModel.Class("Other");
        named.Modifiers = new MemberModifiers { Discipline = other is "a class" or "a task" ? SubstructuralDiscipline.None : SubstructuralDiscipline.Relevant };
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant } };
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));

        return other switch
        {
            "a task" => slots.Closed(task, slots.Int),
            "an optional relevant class" => new UnionType([named, slots.Refinements.Built.Type("Void")]),
            _ => named,
        };
    }

    private static SwitchExpression Choice(Pattern pattern, Expression first, Expression second, Pattern? beside = null)
    {
        return PatternFragments.Switch(HandBuiltRefinements.Local(UnknownType.Instance, "t"), UnknownType.Instance,
            PatternFragments.Arm(pattern, first),
            PatternFragments.Arm(beside ?? PatternFragments.Any(UnknownType.Instance), second));
    }

    private TupleLiteralExpression Pair(Expression first)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, HandBuiltModel.Literal(slots.Int, 1L)], [null, null], new TupleType([UnknownType.Instance, slots.Int]));
    }

    private EnumType Colour()
    {
        var colour = HandBuiltModel.Enum("Col", slots.Int);
        colour.MembersList.Add(new EnumMember("Red", isDefault: true, HandBuiltModel.Literal(slots.Int, 0L)));
        return colour;
    }

    private Method Packing()
    {
        return new Method("Many", slots.Int, [new Parameter("xs", UnknownType.Instance) { IsFlattened = true }], default) { DeclaringType = HandBuiltModel.Class("Tool") };
    }

    private static ClassType Native()
    {
        var native = HandBuiltModel.Class("Console");
        native.Assembly = new MistAssembly("System.Console", MistAssemblyKind.Ambient);
        return native;
    }

    private Method Showing(ClassType tool, Func<Expression, Expression> shown)
    {
        var item = new TypeParameter("U", 0, new Scope(null), null!);
        var show = new Method("Show", slots.Int, [new Parameter("b", slots.Closed(parent, item)), new Parameter("u", item)], default)
        {
            DeclaringType = tool,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(shown(HandBuiltRefinements.Local(item, "u")))),
        };
        show.TypeParametersList.Add(item);
        tool.MethodsList.Add(show);
        return show;
    }

    private ClassType Registered(string name)
    {
        var type = HandBuiltModel.Class(name);
        unit.Types.Add(type);
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }
}