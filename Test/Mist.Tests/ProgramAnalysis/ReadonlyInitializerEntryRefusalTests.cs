using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What a readonly method may do through one entry of an object initializer it writes: store only what it
/// owns, or what cannot change, into an instance it owns (purity Requirement 11 and MIST0141), and run no
/// collection Add or property setter that is neither readonly nor local (readonly-contexts Requirement 11
/// base rules 2 and 9, as purity Requirement 11.1 amends them for what the context owns).
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyInitializerEntryRefusalTests
{
    private const string Stores = "MIST0141@52: Cannot store {0} into an instance the scope owns from readonly method 'Build': it is {1} and its type can "
        + "change, so the instance would outlive what it holds; only what the scope owns, or a value that cannot change, may be stored.";

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType cell = HandBuiltModel.Class("Cell");
    private readonly ClassType builder = HandBuiltModel.Class("Builder");

    public ReadonlyInitializerEntryRefusalTests()
    {
        integer = model.Type("Int32");
    }

    [Theory]
    [InlineData("local", "frozen", "'held'", "a frozen input")]
    [InlineData("local", "external", "'held'", "external")]
    [InlineData("cast", "frozen", "the value", "a frozen input")]
    [InlineData("cast", "external", "the value", "external")]
    public void AnEntryStoringWhatTheMethodDoesNotOwnIntoAnOwnedFieldIsRefusedAtTheValue_NamingItAndWhereItCameFrom(
        string form, string origin, string named, string reason)
    {
        var (box, item) = Holder(owned: true);

        var findings = Reported(Build(box, FieldEntry(box, item, Unowned(form, origin))));

        Assert.Equal([string.Format(System.Globalization.CultureInfo.InvariantCulture, Stores, named, reason)], findings);
    }

    [Theory]
    [InlineData("owned-value", true)]
    [InlineData("non-owned-holder", false)]
    public void AnEntryStoringWhatTheMethodOwns_OrIntoAFieldThatOwnsNothing_IsQuiet(string store, bool ownedHolder)
    {
        var (box, item) = Holder(ownedHolder);
        var value = store == "owned-value"
            ? new LocalReferenceExpression(HandBuiltModel.Node(51), new LocalVariable("mine", cell) { Ownership = OwnershipKind.Owned })
            : Unowned("local", "external");

        Assert.Empty(Reported(Build(box, FieldEntry(box, item, value))));
    }

    [Theory]
    [InlineData("mutable", "MIST0257@38: Cannot call 'Add' from readonly method 'Build': it is not readonly. A non-readonly call requires a local member on an owned receiver.")]
    [InlineData("readonly", null)]
    [InlineData("local", null)]
    public void ACollectionElementIsRefusedAtTheEntry_UnlessItsAddIsReadonlyOrLocal(string promise, string? expected)
    {
        var (box, _) = Holder(owned: false);
        var add = new Method("Add", model.Type("Void"), [new Parameter("item", integer)], promise switch
        {
            "readonly" => new MemberModifiers { IsReadonly = true },
            "local" => new MemberModifiers { IsLocal = true },
            _ => default,
        })
        { DeclaringType = box };
        box.MethodsList.Add(add);
        var element = new ObjectInitializerAssignment(HandBuiltModel.Node(37), null, HandBuiltModel.Literal(integer, 1L, 51), integer, add);

        Assert.Equal(expected is null ? [] : [expected], Reported(Build(box, element)));
    }

    [Theory]
    [InlineData("mutable", "MIST0259@38: Cannot set 'Level' from readonly method 'Build': a readonly context calls no setter.")]
    [InlineData("readonly", null)]
    [InlineData("local", null)]
    public void APropertyEntryIsRefusedAtTheEntry_UnlessItsSetterIsReadonlyOrLocal(string promise, string? expected)
    {
        var (box, _) = Holder(owned: false);

        Assert.Equal(expected is null ? [] : [expected], Reported(Build(box, PropertyEntry(box, promise))));
    }

    [Theory]
    [InlineData(true, "MIST0262@38: Cannot assign to readonly field 'Amount' outside a constructor of 'Loose'.")]
    [InlineData(false, null)]
    public void AnEntryForAFieldAReadonlyStructInheritsIsRefusedAtTheEntry(bool isReadonly, string? expected)
    {
        var loose = HandBuiltModel.Struct("Loose");
        var amount = new Field("Amount", integer, OwnershipKind.Unrestricted, default) { DeclaringType = loose };
        loose.FieldsList.Add(amount);
        var tight = HandBuiltModel.Struct("Tight");
        tight.BaseType = loose;
        tight.Modifiers = new MemberModifiers { IsReadonly = isReadonly };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(37), amount.Name, HandBuiltModel.Literal(integer, 1L, 51), integer, member: new FieldResult(amount, loose, []));
        var made = new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), tight, [], null, [entry], []));
        var build = new Method("Build", integer, [], default) { Body = HandBuiltModel.Block(made), DeclaringType = builder };

        Assert.Equal(expected is null ? [] : [expected], Reported(build));
    }

    [Theory]
    [InlineData("store")]
    [InlineData("add")]
    [InlineData("setter")]
    public void AnEntryIsNotJudgedOutsideAReadonlyContext_NorWhenItsTargetFailed(string entry)
    {
        var (box, item) = Holder(owned: entry == "store");
        var add = new Method("Add", model.Type("Void"), [new Parameter("item", integer)], default) { DeclaringType = box };
        box.MethodsList.Add(add);

        ObjectInitializerAssignment make(bool failed)
        {
            var made = entry switch
            {
                "store" => FieldEntry(box, item, Unowned("local", "external")),
                "add" => new ObjectInitializerAssignment(HandBuiltModel.Node(37), null, HandBuiltModel.Literal(integer, 1L, 51), integer, add),
                _ => PropertyEntry(box, "mutable"),
            };

            return failed
                ? new ObjectInitializerAssignment(made.Node, made.MemberName, made.Value, made.TargetType, made.Add, made.Member) { IsTargetFailed = true }
                : made;
        }

        _ = Assert.Single(Reported(Build(box, make(failed: false))));
        Assert.Empty(Reported(Build(box, make(failed: false), isReadonly: false)));
        Assert.Empty(Reported(Build(box, make(failed: true))));
    }

    [Theory]
    [InlineData(true, false, "MIST0262@38: Cannot assign to readonly field 'Level' outside a constructor of 'Box'.")]
    [InlineData(true, true, "MIST0262@38: Cannot assign to readonly field 'Level' outside a constructor of 'Box'.")]
    [InlineData(false, false, null)]
    [InlineData(false, true, null)]
    public void AnEntryNamingAReadonlyFieldIsRefusedInEveryContext(bool readonlyField, bool readonlyContext, string? expected)
    {
        var (box, _) = Holder(owned: false);
        var level = new Field("Level", integer, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = readonlyField }) { DeclaringType = box };
        box.FieldsList.Add(level);

        Assert.Equal(expected is null ? [] : [expected], Reported(Build(box, FieldEntry(box, level, HandBuiltModel.Literal(integer, 5L, 51)), readonlyContext)));
    }

    [Fact]
    public void AConstructorMayNotNameItsOwnTypesReadonlyFieldInAnInitializer()
    {
        var (box, _) = Holder(owned: false);
        var level = new Field("Level", integer, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = box };
        box.FieldsList.Add(level);
        var made = new NewExpression(HandBuiltModel.Node(), box, [], box.ConstructorsList[0], [FieldEntry(box, level, HandBuiltModel.Literal(integer, 5L, 51))], []);
        var constructor = new Constructor(box.Name, box, [new Parameter("seed", integer)], default)
        {
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("made", box), made)),
            DeclaringType = box,
        };

        Assert.Equal(["MIST0262@38: Cannot assign to readonly field 'Level' outside a constructor of 'Box'."], Reported(constructor));
    }

    private (ClassType Box, Field Item) Holder(bool owned)
    {
        var box = owned ? HandBuiltModel.OwnedClass("Box") : HandBuiltModel.Class("Box");
        var item = new Field("Item", cell, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(item);
        box.ConstructorsList.Add(new Constructor(box.Name, box, [], new MemberModifiers { IsReadonly = true }) { Body = HandBuiltModel.Block(), DeclaringType = box });
        return (box, item);
    }

    private ObjectInitializerAssignment FieldEntry(ClassType box, Field item, Expression value)
    {
        return new ObjectInitializerAssignment(HandBuiltModel.Node(37), item.Name, value, cell, member: new FieldResult(item, box, []));
    }

    private ObjectInitializerAssignment PropertyEntry(ClassType box, string promise)
    {
        var level = new Property("Level", integer, default)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor
            {
                OwnModifiers = promise switch
                {
                    "readonly" => new MemberModifiers { IsReadonly = true },
                    "local" => new MemberModifiers { IsLocal = true },
                    _ => null,
                },
            },
            DeclaringType = box,
        };
        box.PropertiesList.Add(level);
        return new ObjectInitializerAssignment(HandBuiltModel.Node(37), level.Name, HandBuiltModel.Literal(integer, 1L, 51), integer, member: new PropertyResult(level, box, []));
    }

    private Expression Unowned(string form, string origin)
    {
        var held = new LocalVariable("held", cell)
        {
            Parameter = new Parameter("held", cell),
            Ownership = origin == "frozen" ? OwnershipKind.Frozen : OwnershipKind.Unrestricted,
        };

        return form == "local"
            ? new LocalReferenceExpression(HandBuiltModel.Node(51), held)
            : new CastExpression(HandBuiltModel.Node(51), new LocalReferenceExpression(HandBuiltModel.Node(), held), cell, [], cell);
    }

    private Method Build(ClassType box, ObjectInitializerAssignment entry, bool isReadonly = true)
    {
        var made = new LocalVariable("made", box);
        var build = new Method("Build", integer, [], new MemberModifiers { IsReadonly = isReadonly })
        {
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(made, new NewExpression(HandBuiltModel.Node(), box, [], box.ConstructorsList[0], [entry], [])),
                new ReturnStatement(HandBuiltModel.Literal(integer, 0L), integer)),
            DeclaringType = builder,
        };
        builder.MethodsList.Add(build);
        return build;
    }

    private List<string> Reported(Method method)
    {
        return model.Analyze(new ReadonlyAnalyzer(), method.Body, owner: method.DeclaringType, member: method)
            .Select(finding => $"{finding.Number.Value}@{finding.Position().Start.Column}: {finding.Message}")
            .ToList();
    }
}