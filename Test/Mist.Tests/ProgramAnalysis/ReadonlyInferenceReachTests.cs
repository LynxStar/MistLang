using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Readonly-contexts Requirements 10.8 and 11.5 judge each call made on the member's behalf by its status, and a readonly
/// context calls no setter and writes nothing it does not own. Purity Requirement 11.1 admits a local member on what the
/// member owns, but still counts an initializer's setter and a store into an owned slot. Inference is asked without a
/// purity oracle, as the emitter asks it before spelling C# <c>readonly</c>.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyInferenceReachTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType maker = HandBuiltModel.Class("Maker");
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly ClassType integer;
    private readonly ClassType boolean;
    private readonly Field count;
    private readonly Field total;

    public ReadonlyInferenceReachTests()
    {
        integer = model.Type("Int32");
        boolean = model.Type("Boolean");
        count = new Field("count", integer, default, default) { DeclaringType = box };
        total = new Field("Total", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        box.FieldsList.Add(count);
        box.FieldsList.Add(total);
    }

    [Theory]
    [InlineData(true, "method", "plain name", false)]
    [InlineData(true, "method", "this", false)]
    [InlineData(true, "method", "property", false)]
    [InlineData(true, "method", "another box", true)]
    [InlineData(true, "constructor", "plain name", true)]
    [InlineData(true, "constructor", "property", true)]
    [InlineData(false, "method", "plain name", false)]
    [InlineData(false, "method", "property", false)]
    [InlineData(false, "method", "another box", false)]
    [InlineData(false, "constructor", "this", true)]
    [InlineData(false, "constructor", "another box", false)]
    public void ASpreadIsAWriteToThePackExceptWhereAConstructorFillsItsOwn(bool isStruct, string memberKind, string through, bool expected)
    {
        MemberType holder = isStruct ? HandBuiltModel.Struct("Bag") : HandBuiltModel.Class("Bag");
        var field = new Field("Pack", integer, default, default) { DeclaringType = holder };
        var property = new Property("Slot", integer, default)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = holder,
        };
        var other = new Parameter("other", holder);
        Expression receiver = through == "another box"
            ? new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", holder) { Parameter = other })
            : new ThisExpression(HandBuiltModel.Node(), holder);
        Expression target = through switch
        {
            "plain name" => new FieldReferenceExpression(HandBuiltModel.Node(), field),
            "property" => new PropertyReferenceExpression(HandBuiltModel.Node(), property),
            _ => new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Pack", integer, member: new FieldResult(field, holder, [])),
        };
        var body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(
            HandBuiltModel.Node(), new SpreadExpression(HandBuiltModel.Node(), target, integer), One(), integer)));
        var member = memberKind == "constructor"
            ? new Constructor("Bag", holder, [other], default) { Body = body, DeclaringType = holder }
            : new Method("Set", integer, [other], default) { Body = body, DeclaringType = holder };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(member));
    }

    [Theory]
    [InlineData("constructor", true, true)]
    [InlineData("constructor", false, false)]
    [InlineData("static-constructor", true, false)]
    [InlineData("method", true, false)]
    public void OnlyAConstructorMayCallALocalMemberOfTheInstanceItBuilds(string caller, bool isLocal, bool expected)
    {
        var holder = HandBuiltModel.Class("Bag");
        var field = new Field("Pack", integer, default, default) { DeclaringType = holder };
        var fill = new Method("Fill", integer, [], new MemberModifiers { IsLocal = isLocal })
        {
            Body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(
                HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), One(), integer))),
            DeclaringType = holder,
        };
        var body = HandBuiltModel.Block(new ExpressionStatement(new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), fill), [], integer, fill, [])));
        var member = caller == "method"
            ? new Method("Refill", integer, [], default) { Body = body, DeclaringType = holder }
            : new Constructor("Bag", holder, [], new MemberModifiers { IsStatic = caller == "static-constructor" }) { Body = body, DeclaringType = holder };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(member));
    }

    [Theory]
    [InlineData("auto", true)]
    [InlineData("body-writing-nothing", true)]
    [InlineData("body-writing-a-static", false)]
    [InlineData("body-writing-its-own-field", false)]
    [InlineData("local-body-writing-its-own-field", true)]
    [InlineData("readonly-body-writing-a-static", true)]
    [InlineData("bodiless", false)]
    public void AnInitializerEntryIsJudgedByTheSetterItRuns(string setter, bool expected)
    {
        var level = new Property("Level", integer, default)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter switch
            {
                "auto" => new PropertyAccessor { IsAuto = true },
                "body-writing-nothing" => new PropertyAccessor { Body = HandBuiltModel.Block() },
                "body-writing-a-static" => new PropertyAccessor { Body = Writes(total) },
                "body-writing-its-own-field" => new PropertyAccessor { Body = Writes(count) },
                "local-body-writing-its-own-field" => new PropertyAccessor { Body = Writes(count), OwnModifiers = new MemberModifiers { IsLocal = true } },
                "readonly-body-writing-a-static" => new PropertyAccessor { Body = Writes(total), OwnModifiers = new MemberModifiers { IsReadonly = true } },
                _ => new PropertyAccessor(),
            },
            DeclaringType = box,
        };
        box.PropertiesList.Add(level);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), level.Name, One(), integer, member: new PropertyResult(level, box, []));

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(Make(Keep(Fresh(entry)))));
    }

    [Theory]
    [InlineData("writing-nothing", true)]
    [InlineData("writing-its-own-field", false)]
    [InlineData("local-writing-its-own-field", true)]
    [InlineData("bodiless", false)]
    [InlineData("readonly-bodiless", true)]
    public void ACollectionElementIsJudgedByTheAddItCalls(string add, bool expected)
    {
        var adds = new Method("Add", integer, [new Parameter("item", integer)], add switch
        {
            "local-writing-its-own-field" => new MemberModifiers { IsLocal = true },
            "readonly-bodiless" => new MemberModifiers { IsReadonly = true },
            _ => default,
        })
        {
            Body = add switch
            {
                "writing-nothing" => HandBuiltModel.Block(),
                "writing-its-own-field" or "local-writing-its-own-field" => Writes(count),
                _ => null,
            },
            DeclaringType = box,
        };
        box.MethodsList.Add(adds);
        var element = new ObjectInitializerAssignment(HandBuiltModel.Node(), null, One(), integer, adds);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(Make(Keep(Fresh(element)))));
    }

    [Fact]
    public void AnInitializerForAPropertyMarkedOwnedIsJudgedByItsSetter()
    {
        var holder = HandBuiltModel.Class("Holder");
        var held = new Property("Held", box, new MemberModifiers { IsOwned = true })
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = holder,
        };
        holder.PropertiesList.Add(held);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), held.Name, Parameter("b", box), box, member: new PropertyResult(held, holder, []));

        Assert.True(new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [holder], [])).IsReadonly(Make(Keep(new NewExpression(HandBuiltModel.Node(), holder, [], null, [entry], [])))));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AStoreOfExternalStateIntoAnOwnedTupleElementIsAWrite(bool owned, bool expected)
    {
        var element = owned ? HandBuiltModel.OwnedClass("Owned") : box;
        var tuple = new TupleType([element, integer]);
        var value = new TupleLiteralExpression(HandBuiltModel.Node(), [new NewExpression(HandBuiltModel.Node(), element, [], null, [], []), One()], [null, null], tuple);
        var field = tuple.PositionalFields[0];
        var local = new LocalVariable("pair", tuple);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local), field.Name, element,
            member: new FieldResult(field, tuple, []));
        var store = new AssignmentExpression(HandBuiltModel.Node(), target, Parameter("b", element), element);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [element], [])).IsReadonly(Make(new LocalDeclarationStatement(local, value), new ExpressionStatement(store))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AnAllocationWithNoConstructorRunsTheTypesInitializers_UnlessTheTypeIsDeclaredReadonly(bool readonlyType, bool expected)
    {
        var needy = HandBuiltModel.Class("Needy");
        needy.ConstructorsList.Add(new Constructor("Needy", needy, [], default));
        var seeded = HandBuiltModel.Class("Seeded");
        seeded.Modifiers = new MemberModifiers { IsReadonly = readonlyType };
        seeded.FieldsList.Add(new Field("seed", integer, default, default) { Initializer = Assign(total), DeclaringType = seeded });
        seeded.FieldsList.Add(new Field("need", needy, default, default) { DeclaringType = seeded });

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [seeded], [])).IsReadonly(Make(Keep(new NewExpression(HandBuiltModel.Node(), seeded, [], null, [], [])))));
    }

    [Theory]
    [InlineData("index", "handed", "writing-a-static", false)]
    [InlineData("index", "handed", "readonly", true)]
    [InlineData("index", "fresh", "local-writing-its-own-field", true)]
    [InlineData("index", "handed", "local-writing-its-own-field", false)]
    [InlineData("index", "fresh", "writing-a-static", false)]
    [InlineData("index", "fresh", "writing-its-own-field", false)]
    [InlineData("pattern", "handed", "writing-a-static", false)]
    [InlineData("pattern", "handed", "readonly", true)]
    public void ASliceIsJudgedByTheSliceMethodItCalls_UnlessALocalOneOnWhatTheMemberOwns(string form, string receiver, string slice, bool expected)
    {
        var strip = HandBuiltModel.Class("Strip");
        var cells = new Field("cells", integer, default, default) { DeclaringType = strip };
        strip.FieldsList.Add(cells);
        var count = new Property("Count", integer, default) { Getter = new PropertyAccessor { IsAuto = true }, DeclaringType = strip };
        strip.PropertiesList.Add(count);
        var cut = new Method("Slice", integer, [new Parameter("start", integer), new Parameter("length", integer)], slice switch
        {
            "readonly" => new MemberModifiers { IsReadonly = true },
            "local-writing-its-own-field" => new MemberModifiers { IsLocal = true },
            _ => default,
        })
        {
            Body = HandBuiltModel.Block(
                Run(slice == "writing-a-static" ? Assign(total) : new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), cells), One(), integer)),
                new ReturnStatement(One(), integer)),
            DeclaringType = strip,
        };
        strip.MethodsList.Add(cut);
        var read = new CountedSlice(count, null, cut);
        var s = new LocalVariable("s", strip);
        Expression held = receiver == "fresh" ? new LocalReferenceExpression(HandBuiltModel.Node(), s) : Parameter("p", strip);
        var middle = new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), integer, new LocalVariable("middle", integer)), IsSlice: true, integer);
        Expression sliced = form == "index"
            ? new IndexExpression(HandBuiltModel.Node(), held, new RangeExpression(HandBuiltModel.Node(), One(), One(), model.Type("Range")), integer) { Slice = read }
            : new IsPatternExpression(HandBuiltModel.Node(), held, new ListPattern(HandBuiltModel.Node(), [middle], strip) { Slice = read }, boolean);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [strip], [])).IsReadonly(Make(
            new LocalDeclarationStatement(s, new NewExpression(HandBuiltModel.Node(), strip, [], null, [], [])),
            Run(sliced))));
    }

    [Theory]
    [InlineData("unrecorded", "handed", false)]
    [InlineData("readonly-members", "handed", true)]
    [InlineData("get-enumerator-writing-a-static", "handed", false)]
    [InlineData("bodiless-get-enumerator", "handed", false)]
    [InlineData("local-get-enumerator-writing-its-own-field", "fresh", true)]
    [InlineData("local-get-enumerator-writing-its-own-field", "handed", false)]
    [InlineData("get-enumerator-writing-a-static", "fresh", false)]
    [InlineData("move-next-advancing-its-cursor", "handed", false)]
    [InlineData("current-writing-a-static", "handed", false)]
    public void AForEachIsJudgedByTheMembersItCalls_UnlessALocalOneOnWhatTheMemberOwns(string shape, string collection, bool expected)
    {
        var cursor = HandBuiltModel.Class("Cursor");
        var position = new Field("position", integer, default, default) { DeclaringType = cursor };
        cursor.FieldsList.Add(position);
        var moveNext = new Method("MoveNext", boolean, [], shape == "move-next-advancing-its-cursor" ? default : new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), position), One(), integer))),
            DeclaringType = cursor,
        };
        var current = new Property("Current", integer, default)
        {
            Getter = shape == "current-writing-a-static"
                ? new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(total)), new ReturnStatement(One(), integer)) }
                : new PropertyAccessor { IsAuto = true },
            DeclaringType = cursor,
        };
        var getEnumerator = new Method("GetEnumerator", cursor, [], shape switch
        {
            "get-enumerator-writing-a-static" or "bodiless-get-enumerator" => default,
            "local-get-enumerator-writing-its-own-field" => new MemberModifiers { IsLocal = true },
            _ => new MemberModifiers { IsReadonly = true },
        })
        {
            Body = shape == "bodiless-get-enumerator" ? null : HandBuiltModel.Block(
                Run(Assign(shape == "local-get-enumerator-writing-its-own-field" ? count : total)),
                new ReturnStatement(new NewExpression(HandBuiltModel.Node(), cursor, [], null, [], []), cursor)),
            DeclaringType = box,
        };
        var made = new LocalVariable("made", box);
        Expression iterated = collection == "fresh" ? new LocalReferenceExpression(HandBuiltModel.Node(), made) : Parameter("b", box);
        var loop = new ForEachStatement(new LocalVariable("item", integer), iterated, HandBuiltModel.Block())
        {
            GetEnumerator = shape == "unrecorded" ? null : getEnumerator,
            MoveNext = shape == "unrecorded" ? null : moveNext,
            Current = shape == "unrecorded" ? null : current,
        };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box, cursor], [])).IsReadonly(Make(
            new LocalDeclarationStatement(made, new NewExpression(HandBuiltModel.Node(), box, [], null, [], [])),
            loop)));
    }

    [Fact]
    public void AForEachOverAnArrayRecordsNoMembersAndIsNoWrite()
    {
        var integers = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [integer, model.Interner.GetOrCreateUnknownValue(integer)]);
        var loop = new ForEachStatement(new LocalVariable("item", integer), Parameter("xs", integers), HandBuiltModel.Block());

        Assert.True(new ReadonlyInference(new FlowGraphs()).IsReadonly(Make(loop)));
    }

    [Theory]
    [InlineData("writing-a-static", false)]
    [InlineData("writing-nothing", true)]
    [InlineData("bodiless", false)]
    [InlineData("bodiless-intrinsic", true)]
    public void AUnaryOperatorIsJudgedByTheOperatorItCalls_UnlessItIsIntrinsic(string shape, bool expected)
    {
        var negate = new Operator(OperatorKind.Minus, box, [new Parameter("b", box)], new MemberModifiers { IsStatic = true, IsIntrinsic = shape == "bodiless-intrinsic" })
        {
            Body = shape switch
            {
                "writing-a-static" => HandBuiltModel.Block(Run(Assign(total)), new ReturnStatement(Parameter("b", box), box)),
                "writing-nothing" => HandBuiltModel.Block(new ReturnStatement(Parameter("b", box), box)),
                _ => null,
            },
            DeclaringType = box,
        };
        var negated = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Parameter("b", box), box) { Operator = negate };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(Make(Keep(negated))));
    }

    [Theory]
    [InlineData("handed", "auto", true)]
    [InlineData("handed", "writing-a-static", false)]
    [InlineData("handed", "readonly-writing-a-static", true)]
    [InlineData("fresh", "writing-a-static", false)]
    [InlineData("fresh", "local-writing-its-own-field", true)]
    [InlineData("handed", "local-writing-its-own-field", false)]
    public void ReadingAnExtensionPropertyIsJudgedByItsGetter_UnlessALocalOneOnWhatTheMemberOwns(string receiver, string getter, bool expected)
    {
        var level = new Property("Level", integer, default)
        {
            Getter = getter switch
            {
                "auto" => new PropertyAccessor { IsAuto = true },
                "writing-a-static" => new PropertyAccessor { Body = Returning(total) },
                "readonly-writing-a-static" => new PropertyAccessor { Body = Returning(total), OwnModifiers = new MemberModifiers { IsReadonly = true } },
                _ => new PropertyAccessor { Body = Returning(count), OwnModifiers = new MemberModifiers { IsLocal = true } },
            },
            DeclaringType = box,
        };
        var made = new LocalVariable("made", box);
        var read = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), Held(receiver, made), level, "BoxExtensions", integer);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(Make(Made(made), Keep(read))));
    }

    [Theory]
    [InlineData("fresh", "auto", true)]
    [InlineData("fresh", "local-writing-its-own-field", true)]
    [InlineData("handed", "auto", false)]
    [InlineData("fresh", "writing-nothing", false)]
    public void SettingAnExtensionPropertyIsAWrite_UnlessALocalSetterOnWhatTheMemberOwns(string receiver, string setter, bool expected)
    {
        var level = new Property("Level", integer, default)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter switch
            {
                "auto" => new PropertyAccessor { IsAuto = true },
                "local-writing-its-own-field" => new PropertyAccessor { Body = Writes(count), OwnModifiers = new MemberModifiers { IsLocal = true } },
                _ => new PropertyAccessor { Body = HandBuiltModel.Block() },
            },
            DeclaringType = box,
        };
        var made = new LocalVariable("made", box);
        var set = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), Held(receiver, made), level, "BoxExtensions", integer);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(Make(Made(made), Run(new AssignmentExpression(HandBuiltModel.Node(), set, One(), integer)))));
    }

    [Theory]
    [InlineData("missing", false, true)]
    [InlineData("auto", false, true)]
    [InlineData("writes-a-static", false, true)]
    [InlineData("writes-a-static", true, false)]
    public void ALocalSetterOnAnOwnedReceiverOnlyDependsOnTheGetterForAReadModifyWrite(string getter, bool compound, bool expected)
    {
        var depth = new Property("Depth", integer, default)
        {
            Getter = getter switch
            {
                "auto" => new PropertyAccessor { IsAuto = true },
                "writes-a-static" => new PropertyAccessor { Body = Returning(total) },
                _ => null,
            },
            Setter = new PropertyAccessor { Body = Writes(count), OwnModifiers = new MemberModifiers { IsLocal = true } },
            DeclaringType = box,
        };
        box.PropertiesList.Add(depth);
        var made = new LocalVariable("made", box);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Held("fresh", made), depth.Name, integer, member: new PropertyResult(depth, box, []));
        Expression assignment = compound
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), access, BinaryOperatorKind.Add, One(), integer, null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), access, One(), integer);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(Make(Made(made), Run(assignment))));
    }

    [Theory]
    [InlineData("fresh", "local-writing-its-own-field", true)]
    [InlineData("handed", "local-writing-its-own-field", false)]
    [InlineData("fresh", "writing-nothing", false)]
    public void SettingThroughAnIndexerIsAWrite_UnlessALocalSetterOnWhatTheMemberOwns(string receiver, string setter, bool expected)
    {
        var cell = new Indexer(integer, [new Parameter("i", integer)], default)
        {
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(One(), integer)), OwnModifiers = new MemberModifiers { IsReadonly = true } },
            Setter = setter == "writing-nothing"
                ? new PropertyAccessor { Body = HandBuiltModel.Block() }
                : new PropertyAccessor { Body = Writes(count), OwnModifiers = new MemberModifiers { IsLocal = true } },
            DeclaringType = box,
        };
        var made = new LocalVariable("made", box);
        var element = new IndexExpression(HandBuiltModel.Node(), Held(receiver, made), One(), integer) { Indexer = cell };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(Make(Made(made), Run(new AssignmentExpression(HandBuiltModel.Node(), element, One(), integer)))));
    }

    [Theory]
    [InlineData("auto", "readonly", false, true)]
    [InlineData("writing-a-static", "readonly", false, false)]
    [InlineData("readonly-writing-a-static", "readonly", false, true)]
    [InlineData("bodiless", "readonly", false, false)]
    [InlineData("auto", "writing-a-static", false, false)]
    [InlineData("auto", "writing-a-static", true, true)]
    [InlineData("writing-a-static", "readonly", true, false)]
    public void IndexingFromTheEndAlwaysCallsCountAndOnlyCallsTheIndexerGetterWhenReading(string counted, string getter, bool write, bool expected)
    {
        var length = new Property("Count", integer, default)
        {
            Getter = counted switch
            {
                "auto" => new PropertyAccessor { IsAuto = true },
                "writing-a-static" => new PropertyAccessor { Body = Returning(total) },
                "bodiless" => new PropertyAccessor(),
                _ => new PropertyAccessor { Body = Returning(total), OwnModifiers = new MemberModifiers { IsReadonly = true } },
            },
            DeclaringType = box,
        };
        var cell = new Indexer(integer, [new Parameter("i", integer)], default)
        {
            Getter = new PropertyAccessor { Body = Returning(total), OwnModifiers = getter == "readonly" ? new MemberModifiers { IsReadonly = true } : null },
            Setter = new PropertyAccessor { Body = Writes(count), OwnModifiers = new MemberModifiers { IsLocal = true } },
            DeclaringType = box,
        };
        var made = new LocalVariable("made", box);
        var last = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, One(), model.Type("Index"));
        var element = new IndexExpression(HandBuiltModel.Node(), Held(write ? "fresh" : "handed", made), last, integer)
        {
            Indexer = cell,
            FromEnd = new CountedIndexer(cell, integer, length),
        };
        var method = write
            ? Make(Made(made), Run(new AssignmentExpression(HandBuiltModel.Node(), element, One(), integer)))
            : Make(Keep(element));

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs(), constructors: ConstructorSignatures.Publish(new FlowGraphs(), [box], [])).IsReadonly(method));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WritingThroughARefACallReturnsIsAWrite_ThoughReadingItIsNot(bool written, bool expected)
    {
        var slot = new Method("Slot", integer, [], new MemberModifiers { IsRef = true, IsReadonly = true }) { DeclaringType = maker };
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), maker), slot.Name, integer), [], integer, slot, []);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(Make(written ? Run(new AssignmentExpression(HandBuiltModel.Node(), call, One(), integer)) : Keep(call))));
    }

    [Theory]
    [InlineData("default", "default-constrained", false)]
    [InlineData("default", "class-constrained", true)]
    [InlineData("default", "concrete", true)]
    [InlineData("new", "type-parameter", false)]
    [InlineData("new", "readonly-class", true)]
    public void TheDefaultOrAllocationOfATypeParameterIsAWrite_SinceTheTypeArgumentChoosesWhatRuns(string form, string type, bool expected)
    {
        var parameter = new TypeParameter("T", 0, maker.Scope, maker);
        parameter.ConstraintsList.Add(new KeywordConstraint(type == "default-constrained" ? TypeParameterConstraintKind.Default : TypeParameterConstraintKind.Class));
        var plain = HandBuiltModel.Class("Plain");
        plain.Modifiers = new MemberModifiers { IsReadonly = true };
        IMistType made = type switch
        {
            "concrete" => integer,
            "readonly-class" => plain,
            _ => parameter,
        };
        Expression value = form == "default"
            ? new DefaultExpression(HandBuiltModel.Node(), made)
            : new NewExpression(HandBuiltModel.Node(), made, [], null, [], []);

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(Make(Keep(value))));
    }

    [Theory]
    [InlineData("method", false)]
    [InlineData("constructor", true)]
    public void AssigningThisIsAWrite_ExceptInTheTypesOwnConstructor(string member, bool expected)
    {
        var point = HandBuiltModel.Struct("Point");
        var reset = HandBuiltModel.Block(Run(new AssignmentExpression(
            HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), point), new DefaultExpression(HandBuiltModel.Node(), point), point)));
        var assigning = member == "constructor"
            ? new Constructor("Point", point, [], default) { Body = reset, DeclaringType = point }
            : new Method("Reset", integer, [], default) { Body = reset, DeclaringType = point };

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(assigning));
    }

    [Theory]
    [InlineData("method", "abstract", false, false)]
    [InlineData("method", "abstract", true, true)]
    [InlineData("method", "concrete", false, true)]
    [InlineData("getter", "abstract", false, false)]
    [InlineData("getter", "concrete", false, true)]
    public void AnAbstractTypesInstanceMemberIsJudgedByItsDeclarationNotTheBodyItSupplies(string kind, string declaring, bool isStatic, bool expected)
    {
        MemberType owner = declaring == "abstract" ? new AbstractType("IGreeter", "Probe", new Scope(null), null, null) : HandBuiltModel.Class("Greeter");
        var held = Parameter("g", owner);
        Expression used;

        if(kind == "method")
        {
            var greet = new Method("Greet", integer, [], new MemberModifiers { IsStatic = isStatic })
            {
                Body = HandBuiltModel.Block(new ReturnStatement(One(), integer)),
                DeclaringType = owner,
            };
            used = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), held, greet.Name, integer), [], integer, greet, []);
        }
        else
        {
            var level = new Property("Level", integer, default)
            {
                Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(One(), integer)) },
                DeclaringType = owner,
            };
            used = new MemberAccessExpression(HandBuiltModel.Node(), held, level.Name, integer, member: new PropertyResult(level, owner, []));
        }

        Assert.Equal(expected, new ReadonlyInference(new FlowGraphs()).IsReadonly(Make(Keep(used))));
    }

    private Method Make(params Statement[] statements)
    {
        return new Method("Make", integer, [], default) { Body = HandBuiltModel.Block(statements), DeclaringType = maker };
    }

    private static LocalDeclarationStatement Keep(Expression value)
    {
        return new LocalDeclarationStatement(new LocalVariable("made", value.Type), value);
    }

    private NewExpression Fresh(ObjectInitializerAssignment entry)
    {
        return new NewExpression(HandBuiltModel.Node(), box, [], null, [entry], []);
    }

    private static LocalReferenceExpression Parameter(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
    }

    private static LocalDeclarationStatement Made(LocalVariable made)
    {
        return new LocalDeclarationStatement(made, new NewExpression(HandBuiltModel.Node(), made.Type, [], null, [], []));
    }

    private static LocalReferenceExpression Held(string receiver, LocalVariable made)
    {
        return receiver == "fresh" ? new LocalReferenceExpression(HandBuiltModel.Node(), made) : Parameter("b", made.Type);
    }

    private Block Returning(Field written)
    {
        return HandBuiltModel.Block(Run(Assign(written)), new ReturnStatement(One(), integer));
    }

    private Block Writes(Field field)
    {
        return HandBuiltModel.Block(Run(Assign(field)));
    }

    private AssignmentExpression Assign(Field field)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), One(), integer);
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(integer, 1L);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }
}