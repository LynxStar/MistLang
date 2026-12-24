using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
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
    [InlineData("the base", true, false)]
    public void ABaseStaysGenericWhereTheProgramCouldPrintTheNameOfItsClass(string created, bool declaresToString, bool copied)
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        Runs(Registered("Program"), Creation(created == "the base" ? slots.Closed(parent, slots.Int) : derived));

        if(declaresToString)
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
    [InlineData("a number", true)]
    [InlineData("a pair", true)]
    [InlineData("a box of pairs", true)]
    [InlineData("an array", true)]
    [InlineData("a function", true)]
    [InlineData("a named pair", false)]
    [InlineData("a box of named pairs", false)]
    [InlineData("a refined number", false)]
    [InlineData("an optional class", false)]
    [InlineData("a sized array", false)]
    [InlineData("a pure function", false)]
    public void ABaseStaysGenericWhereCSharpSpellsAnotherClosingTheSame(string other, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        _ = slots.Closed(parent, Filler(other));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("Standard", "Int32", "Standard", "String", true)]
    [InlineData("Standard", "Type", "Standard", "Int32", true)]
    [InlineData("Standard", "Type", "System", "Type", false)]
    [InlineData("Standard", "Int32", "System", "Object", true)]
    [InlineData("", "unknown", "System", "Object", false)]
    public void ABaseStaysGenericWhereStandardAndDotNetNameOneClosing(string one, string first, string other, string second, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        _ = slots.Closed(parent, Declared(one, first));
        _ = slots.Closed(parent, Declared(other, second));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("a class", true)]
    [InlineData("a relevant class", false)]
    [InlineData("an optional class", false)]
    public void ABaseStaysGenericWhereAnAssociatedTypeOfItsParameterMeansAnotherThingInACopy(string filler, bool copied)
    {
        _ = Chain(parent, "tuple");
        HoldAnother(true);
        var shelf = Shelf();
        var item = new AssociatedType(parent.TypeParametersList[0], shelf.TypeSlotsList[0], shelf, []);
        var filled = HandBuiltModel.Class("Shelved");
        Fill(filled, shelf, Filler(filler));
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
    [InlineData("fills an associated type with a number", true)]
    [InlineData("fills an associated type with the base", false)]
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

        if(mention.StartsWith("fills", StringComparison.Ordinal))
        {
            Fill(program, Shelf(), mention.EndsWith("the base", StringComparison.Ordinal) ? based : slots.Int);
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
        named.Modifiers = new MemberModifiers { Discipline = other.EndsWith("relevant class", StringComparison.Ordinal) ? SubstructuralDiscipline.Relevant : SubstructuralDiscipline.None };
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant } };
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));

        var pair = new TupleType([slots.Int, slots.Int]);
        var labelled = new NamedTupleType(pair, ["a", "b"]);

        return other switch
        {
            "a task" => slots.Closed(task, slots.Int),
            "a number" => slots.Int,
            "a pair" => pair,
            "a named pair" => labelled,
            "a box of pairs" => slots.Closed(box, pair),
            "a box of named pairs" => slots.Closed(box, labelled),
            "a refined number" => slots.ZeroOrPositive,
            "an array" => slots.ArrayOf(new UnknownValueType(slots.Int)),
            "a sized array" => slots.ArrayOf(slots.Literal(3)),
            "a function" => new FunctionType([slots.Int], slots.Int),
            "a pure function" => new FunctionType([slots.Int], slots.Int, isPure: true),
            "an optional class" or "an optional relevant class" => new UnionType([named, slots.Refinements.Built.Type("Void")]),
            _ => named,
        };
    }

    private static IMistType Declared(string place, string name)
    {
        return place.Length == 0 ? UnknownType.Instance
            : new ClassType(name, place, new Scope(null), null, null) { Assembly = new MistAssembly(place, MistAssemblyKind.Ambient) };
    }

    private static AbstractType Shelf()
    {
        var shelf = new AbstractType("IShelf", "Probe", new Scope(null), null, null);
        shelf.TypeSlotsList.Add(new TypeSlot("Item", 0, shelf.Scope, shelf));
        return shelf;
    }

    private static void Fill(ClassType type, AbstractType shelf, IMistType filler)
    {
        type.BaseAbstractTypes.Add(shelf);
        type.NestedTypes.Add(new TypeAlias("Item", "Probe", new Scope(null), type, null!) { AliasedType = filler });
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

    [Theory]
    [InlineData("tests its parameter", "a view", true)]
    [InlineData("tests its parameter", "a number", false)]
    [InlineData("tests its parameter", "a view and an open type", false)]
    [InlineData("tests another type", "a view", false)]
    public void AnExtensionTestingItsParameterIsCopiedWhereItIsCalledOnAView(string body, string receiver, bool copied)
    {
        var held = receiver == "a number" ? slots.Int : view;
        var block = Block();
        var element = block.TypeParametersList[0];
        var test = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"),
            new TypeTestPattern(HandBuiltModel.Node(), body == "tests its parameter" ? element : slots.Int, null), slots.Refinements.Bool);
        var extension = new Method("Same", slots.Int, [], default)
        {
            DeclaringBlock = block,
            BlockClosing = TypeSubstitution.Empty.With(element, held),
            Body = HandBuiltModel.Block(LifetimeFragments.Return(test)),
        };
        block.MethodsList.Add(extension);
        unit.Extensions.Add(block);
        slots.Refinements.Built.Model.GenericCalls.Record(extension, []);
        Runs(Registered("Program"), Call(HandBuiltRefinements.Local(held, "k"), extension));

        if(receiver == "a view and an open type")
        {
            var item = parent.TypeParametersList[0];
            var open = new Method("Same", slots.Int, [], default)
            {
                DeclaringBlock = block,
                SourceDeclaration = extension,
                BlockClosing = TypeSubstitution.Empty.With(element, item),
            };
            slots.Refinements.Built.Model.GenericCalls.Record(open, []);
            Runs(parent, Call(HandBuiltRefinements.Local(item, "k"), open));
            Runs(Registered("Other"), Creation(slots.Closed(parent, slots.Int)));
        }

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(extension));
    }

    [Theory]
    [InlineData("another extension", "a view", true)]
    [InlineData("another extension", "a number", true)]
    [InlineData("itself", "a view", true)]
    [InlineData("another extension beside one that tests nothing", "a view", true)]
    [InlineData("another extension on a list", "a view", false)]
    public void AnExtensionIsCopiedWhereABodyCopiedWithItCallsItOnItsOwnReceiver(string caller, string receiver, bool copied)
    {
        var block = Block();
        var element = block.TypeParametersList[0];
        var self = HandBuiltRefinements.Local(element, "self");
        var same = Extension(block, "Same", new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"),
            new TypeTestPattern(HandBuiltModel.Node(), element, null), slots.Refinements.Bool));
        var plain = Extension(block, "Plain", HandBuiltModel.Literal(slots.Int, 1L));
        var differs = Extension(block, "Differs", new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, Call(self, On(same, element)), slots.Refinements.Bool));
        unit.Extensions.Add(block);

        if(caller == "itself")
        {
            same.Body!.Statements = [.. same.Body!.Statements, HandBuiltRefinements.Evaluate(Call(self, On(same, element)))];
        }

        if(caller.EndsWith("tests nothing", StringComparison.Ordinal))
        {
            differs.Body!.Statements = [.. differs.Body!.Statements, HandBuiltRefinements.Evaluate(Call(self, On(plain, element)))];
        }

        if(caller.EndsWith("a list", StringComparison.Ordinal))
        {
            var list = slots.Closed(Generic("Shelf<>"), element);
            differs.Body!.Statements = [.. differs.Body!.Statements, HandBuiltRefinements.Evaluate(Call(HandBuiltRefinements.Local(list, "l"), On(same, list)))];
        }

        var held = receiver == "a number" ? slots.Int : view;
        Runs(Registered("Program"), Call(HandBuiltRefinements.Local(view, "k"), On(same, view)));
        Runs(Registered("Other"), Call(HandBuiltRefinements.Local(held, "k"), On(differs, held)));

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(same));
    }

    [Theory]
    [InlineData("an extension")]
    [InlineData("a generic method")]
    public void ABodyCopiedForAnotherReasonAsksForNoCopyOfTheExtensionsItCalls(string caller)
    {
        var block = Block();
        var element = block.TypeParametersList[0];
        var same = Extension(block, "Same", new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"),
            new TypeTestPattern(HandBuiltModel.Node(), element, null), slots.Refinements.Bool));
        var show = Extension(block, "Show", HandBuiltModel.Literal(slots.Int, 1L));
        show.ParametersList.Add(new Parameter("a", slots.Int));
        Extension(block, "Show", HandBuiltModel.Literal(slots.Int, 2L)).ParametersList.Add(new Parameter("a", UnknownType.Instance));
        unit.Extensions.Add(block);
        var help = Registered("Help");
        var item = caller == "an extension" ? element : new TypeParameter("T", 0, new Scope(null), null!);
        var absent = new DefaultExpression(HandBuiltModel.Node(), slots.Refinements.Built.Interner.GetOrCreateUnionType([item, slots.Refinements.Built.Type("Void")]));
        var first = caller == "an extension" ? Extension(block, "First", absent)
            : new Method("First", slots.Int, [], default) { DeclaringType = help, TypeParametersList = { item }, Body = HandBuiltModel.Block(LifetimeFragments.Return(absent)) };
        first.Body!.Statements = [HandBuiltRefinements.Evaluate(Call(HandBuiltRefinements.Local(item, "x"), On(show, item), HandBuiltModel.Literal(slots.Int, 3L))), .. first.Body!.Statements];

        if(caller == "a generic method")
        {
            help.MethodsList.Add(first);
            _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([item, slots.Int]);
        }

        Runs(Registered("Program"), Call(HandBuiltRefinements.Local(view, "k"), On(same, view)));

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal((true, true, false), (UnionSpecialization.Specializes(first), UnionSpecialization.Specializes(same), UnionSpecialization.Specializes(show)));
    }

    [Fact]
    public void AnExtensionStaysCopiedWithItsCallerOnceAnotherIsAskedFor()
    {
        var block = Block();
        var element = block.TypeParametersList[0];
        var self = HandBuiltRefinements.Local(element, "self");
        var tested = new[] { "Same", "Other" }.Select(name => Extension(block, name, new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"),
            new TypeTestPattern(HandBuiltModel.Node(), element, null), slots.Refinements.Bool))).ToList();
        var plain = Extension(block, "Plain", HandBuiltModel.Literal(slots.Int, 1L));
        var differs = Extension(block, "Differs", Call(self, On(tested[0], element)));
        differs.Body!.Statements = [HandBuiltRefinements.Evaluate(Call(self, On(plain, element))), .. differs.Body!.Statements];
        unit.Extensions.Add(block);
        var program = Registered("Program");
        foreach(var called in tested.Append(differs))
        {
            Runs(program, Call(HandBuiltRefinements.Local(view, "k"), On(called, view)));
        }

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.All([.. tested, plain, differs], method => Assert.True(UnionSpecialization.Specializes(method)));
    }

    [Theory]
    [InlineData(true, "Same__Probe_Box_unknown_((object)(k), (object)(k))")]
    [InlineData(false, "Same__Standard_Int32(k, k)")]
    public void ACallOfACopiedExtensionHandsItAViewAtACompileTimeType(bool isView, string expected)
    {
        var block = Block();
        var element = block.TypeParametersList[0];
        var same = Extension(block, "Same", new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"),
            new TypeTestPattern(HandBuiltModel.Node(), element, null), slots.Refinements.Bool));
        same.ParametersList.Add(new Parameter("o", UnknownType.Instance));
        unit.Extensions.Add(block);
        var held = HandBuiltRefinements.Local(isView ? view : slots.Int, "k");
        var call = Call(held, On(same, held.Type), held);
        Runs(Registered("Program"), call);
        Runs(Registered("Other"), Call(HandBuiltRefinements.Local(view, "v"), On(same, view), HandBuiltRefinements.Local(view, "v")));
        var writer = new CSharpWriter();

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        BodyEmitter.EmitExpression(call, writer, new DiagnosticBag());

        Assert.EndsWith(expected, writer.ToString(), StringComparison.Ordinal);
    }

    private Method Extension(ExtensionBlock block, string name, Expression result)
    {
        var method = new Method(name, slots.Int, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block(LifetimeFragments.Return(result)) };
        block.MethodsList.Add(method);
        return method;
    }

    private Method On(Method extension, IMistType receiver)
    {
        var block = extension.DeclaringBlock!;
        var called = new Method(extension.Name, extension.ReturnType, extension.ParametersList, default)
        {
            DeclaringBlock = block,
            ClosedBlock = block,
            SourceDeclaration = extension,
            BlockClosing = TypeSubstitution.Empty.With(block.TypeParametersList[0], receiver),
        };
        slots.Refinements.Built.Model.GenericCalls.Record(called, []);
        return called;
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