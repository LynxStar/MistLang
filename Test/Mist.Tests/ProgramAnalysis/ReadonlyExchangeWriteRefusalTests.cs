using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyExchangeWriteRefusalTests
{
    private const string Aliases = "it aliases storage outside what the context owns, and a readonly context writes nothing external.";
    private const string Reaches = "a readonly context mutates nothing the value reaches.";
    private const string NoSetter = "a readonly context calls no setter.";

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType unit;
    private readonly ConstructedType integers;
    private readonly ClassType counter = HandBuiltModel.Class("Counter");
    private readonly StructType point = HandBuiltModel.Struct("Pt");
    private readonly ClassType globals = HandBuiltModel.Class("Globals");
    private readonly Field count;
    private readonly Field total;
    private readonly Field cells;
    private readonly Field heldCells;
    private readonly Field spot;
    private readonly Field noise;

    public ReadonlyExchangeWriteRefusalTests()
    {
        integer = Primitive("Int32");
        unit = Primitive("Void");
        integers = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [integer, model.Interner.GetOrCreateUnknownValue(integer)]);
        count = Field(counter, "Count", integer);
        total = Field(counter, "Total", integer);
        cells = Field(counter, "cells", integers);
        heldCells = Field(counter, "held", integers, OwnershipKind.Owned);
        spot = Field(counter, "Spot", point);
        noise = Field(globals, "Noise", integer, modifiers: new MemberModifiers { IsStatic = true });
        _ = Field(point, "X", integer);
        counter.ConstructorsList.Add(new Constructor(counter.Name, counter, [], new MemberModifiers { IsPure = true, IsReadonly = true }) { DeclaringType = counter });
    }

    [Theory]
    [InlineData("assign", true)]
    [InlineData("swap", true)]
    [InlineData("replace", true)]
    [InlineData("take-into", true)]
    [InlineData("take-from", true)]
    [InlineData("assign", false)]
    [InlineData("swap", false)]
    [InlineData("take-from", false)]
    public void AWriteOfThisIsRefusedAtThisInAReadonlyMethod_HoweverTheWriteIsSpelled(string form, bool isReadonly)
    {
        var write = Write(form, new ThisExpression(HandBuiltModel.Node(37), point), Local("q", point));

        var findings = Reported(point, isReadonly, write);

        Assert.Equal(isReadonly ? [$"MIST0261@38: Cannot write through 'this' from readonly method 'Peek': {Aliases}"] : [], findings);
    }

    [Theory]
    [InlineData("swap-one-parameter", "MIST0252@38: Cannot assign to field 'Count' of readonly parameter 'c'.")]
    [InlineData("swap-two-parameters", "MIST0252@38: Cannot assign to field 'Count' of readonly parameter 'c'.|MIST0252@42: Cannot assign to field 'Total' of readonly parameter 'd'.")]
    [InlineData("replace", "MIST0252@38: Cannot assign to field 'Count' of readonly parameter 'c'.")]
    [InlineData("take-into", "MIST0252@38: Cannot assign to field 'Count' of readonly parameter 'c'.")]
    [InlineData("take-from", "MIST0252@38: Cannot assign to field 'Count' of readonly parameter 'c'.")]
    [InlineData("swap-plain-parameter", "")]
    public void AnExchangeOfFieldsReachedThroughAReadonlyParameterIsRefusedOncePerParameter(string shape, string expected)
    {
        var c = Parameter("c", counter, shape == "swap-plain-parameter" ? ParameterKind.Plain : ParameterKind.Readonly);
        var d = Parameter("d", counter, ParameterKind.Readonly);
        var write = shape switch
        {
            "swap-one-parameter" or "swap-plain-parameter" => Write("swap", FieldOf(Ref(c), count, 37), FieldOf(Ref(c), total, 41)),
            "swap-two-parameters" => Write("swap", FieldOf(Ref(c), count, 37), FieldOf(Ref(d), total, 41)),
            _ => Write(shape, FieldOf(Ref(c), count, 37), Local("x", integer)),
        };

        var findings = Reported(counter, isReadonly: false, write);

        Assert.Equal(expected.Length == 0 ? [] : expected.Split('|'), findings);
    }

    [Theory]
    [InlineData(ParameterKind.Readonly, false, "MIST0254@38: Cannot set 'this[]' on readonly parameter 'c': a readonly parameter admits no setter.")]
    [InlineData(ParameterKind.Readonly, true, null)]
    [InlineData(ParameterKind.ReadonlyRef, false, "MIST0254@38: Cannot set 'this[]' on readonly parameter 'c': a readonly parameter admits no setter.")]
    [InlineData(ParameterKind.ReadonlyRef, true, null)]
    public void AnIndexerSetThroughAReadonlyParameterIsRefused_UnlessItsSetterIsReadonly(
        ParameterKind kind, bool readonlySetter, string? expected)
    {
        var slots = Indexer(counter, readonlySetter ? "readonly" : "mutating");
        var target = new IndexExpression(HandBuiltModel.Node(37), Ref(Parameter("c", counter, kind)), HandBuiltModel.Literal(integer, 0L), integer) { Indexer = slots };

        var findings = Reported(counter, isReadonly: false, Write("assign", target, HandBuiltModel.Literal(integer, 1L)));

        Assert.Equal(expected is null ? [] : [expected], findings);
    }

    [Theory]
    [InlineData("swap", true)]
    [InlineData("take-into", true)]
    [InlineData("take-from", true)]
    [InlineData("swap", false)]
    public void AnExchangeThroughARefReturnedByACallIsRefusedAtTheCallInAReadonlyMethod(string form, bool isReadonly)
    {
        var slot = new Method("Slot", integer, [], new MemberModifiers { IsRef = true, IsReadonly = true }) { DeclaringType = counter };
        var call = new InvocationExpression(
            HandBuiltModel.Node(37), new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), counter), slot.Name, integer), [], integer, slot, []);

        var findings = Reported(counter, isReadonly, Write(form, call, Local("x", integer)));

        Assert.Equal(isReadonly ? [$"MIST0261@38: Cannot write through 'Slot' from readonly method 'Peek': {Aliases}"] : [], findings);
    }

    [Theory]
    [InlineData("field", "assign", true)]
    [InlineData("field", "swap", true)]
    [InlineData("field", "take-from", true)]
    [InlineData("owned-local", "assign", false)]
    [InlineData("owned-local", "swap", false)]
    public void AWriteThroughARefLocalIsRefusedInAReadonlyMethod_UnlessItAliasesWhatTheMethodOwns(string referent, string form, bool refused)
    {
        var owned = new LocalVariable("p", point);
        var alias = new LocalVariable("r", point) { IsRef = true };
        var aliased = referent == "field" ? (Expression)new FieldReferenceExpression(HandBuiltModel.Node(), spot) : Ref(owned);

        var findings = Reported(
            counter, isReadonly: true,
            new LocalDeclarationStatement(owned, new DefaultExpression(HandBuiltModel.Node(), point)),
            new LocalDeclarationStatement(alias, aliased),
            Write(form, Ref(alias, 37), Local("q", point)));

        Assert.Equal(refused ? [$"MIST0261@38: Cannot write through 'r' from readonly method 'Peek': {Aliases}"] : [], findings);
    }

    [Theory]
    [InlineData("field", "assign", true, "cells")]
    [InlineData("field", "swap", true, "cells")]
    [InlineData("this", "assign", true, "this")]
    [InlineData("field-of-a-parameter", "assign", true, "cells")]
    [InlineData("field-of-a-fresh-local", "assign", true, "cells")]
    [InlineData("owned-field-of-a-fresh-local", "assign", true, null)]
    [InlineData("field", "assign", false, null)]
    [InlineData("field", "swap", false, null)]
    public void AnIndexWriteIntoStorageReachedThroughAFieldOrThisIsRefusedNamingWhereItIsRooted(string receiver, string form, bool isReadonly, string? rooted)
    {
        var fresh = new LocalVariable("h", counter);
        var statements = new List<Statement>();
        if(receiver.EndsWith("fresh-local", StringComparison.Ordinal))
        {
            statements.Add(new LocalDeclarationStatement(fresh, new NewExpression(HandBuiltModel.Node(), counter, [], counter.ConstructorsList[0], [], [])));
        }

        var target = receiver switch
        {
            "this" => new IndexExpression(HandBuiltModel.Node(37), new ThisExpression(HandBuiltModel.Node(), counter), HandBuiltModel.Literal(integer, 0L), integer)
            {
                Indexer = Indexer(counter, "mutating"),
            },
            "field-of-a-parameter" => Element(FieldOf(Ref(Parameter("c", counter, ParameterKind.Plain)), cells)),
            "field-of-a-fresh-local" => Element(FieldOf(Ref(fresh), cells)),
            "owned-field-of-a-fresh-local" => Element(FieldOf(Ref(fresh), heldCells)),
            _ => Element(new FieldReferenceExpression(HandBuiltModel.Node(), cells)),
        };
        statements.Add(Write(form, target, Local("x", integer)));

        var findings = Reported(counter, isReadonly, [.. statements]);

        Assert.Equal(rooted is null ? [] : [$"MIST0256@38: Cannot write through an index into '{rooted}' from readonly method 'Peek': {Reaches}"], findings);
    }

    [Theory]
    [InlineData("parameter", "assign", true, "a")]
    [InlineData("parameter", "swap", true, "a")]
    [InlineData("call-result", "assign", true, "the value")]
    [InlineData("parameter", "assign", false, null)]
    public void AnElementWriteIsRefusedNamingTheLocalItIndexes_OrTheValueWhenItIndexesNoLocal(string receiver, string form, bool isReadonly, string? named)
    {
        var make = new Method("Make", integers, [], new MemberModifiers { IsStatic = true, IsReadonly = true }) { DeclaringType = counter };
        Expression indexed = receiver == "parameter"
            ? Ref(Parameter("a", integers, ParameterKind.Plain))
            : new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make), [], integers, make, []);

        var findings = Reported(counter, isReadonly, Write(form, Element(indexed), Local("x", integer)));

        Assert.Equal(named is null ? [] : [$"MIST0256@38: Cannot write through an index into '{named}' from readonly method 'Peek': {Reaches}"], findings);
    }

    [Theory]
    [InlineData("parameter", "mutating", true)]
    [InlineData("parameter", "local", true)]
    [InlineData("parameter", "readonly", true)]
    [InlineData("fresh-local", "mutating", true)]
    [InlineData("fresh-local", "local", false)]
    [InlineData("owned-field-of-a-fresh-local", "mutating", true)]
    [InlineData("owned-field-of-a-fresh-local", "local", false)]
    public void AnIndexerSetInAReadonlyMethodIsRefused_UnlessItIsALocalSetterOnWhatTheMethodOwns(string receiver, string setter, bool refused)
    {
        var grid = HandBuiltModel.Class("Grid");
        var stored = Field(grid, "stored", integer);
        var make = new Constructor(grid.Name, grid, [], new MemberModifiers { IsPure = true, IsReadonly = true }) { DeclaringType = grid };
        grid.ConstructorsList.Add(make);
        var slots = Indexer(grid, setter, stored);
        var fresh = new LocalVariable("g", grid);
        var statements = new List<Statement>();
        Expression holder;
        if(receiver == "fresh-local")
        {
            statements.Add(new LocalDeclarationStatement(fresh, new NewExpression(HandBuiltModel.Node(), grid, [], make, [], [])));
            holder = Ref(fresh);
        }
        else if(receiver == "owned-field-of-a-fresh-local")
        {
            var field = Field(counter, "grid", grid, OwnershipKind.Owned);
            var container = new LocalVariable("h", counter);
            statements.Add(new LocalDeclarationStatement(container, new NewExpression(HandBuiltModel.Node(), counter, [], counter.ConstructorsList[0], [], [])));
            holder = FieldOf(Ref(container), field);
        }
        else
        {
            holder = Ref(Parameter("g", grid, ParameterKind.Plain));
        }

        var target = new IndexExpression(HandBuiltModel.Node(37), holder, HandBuiltModel.Literal(integer, 0L), integer) { Indexer = slots };
        statements.Add(Write("assign", target, HandBuiltModel.Literal(integer, 1L)));

        var findings = Reported(counter, isReadonly: true, [.. statements]);

        Assert.Equal(refused ? [$"MIST0259@38: Cannot set 'this[]' from readonly method 'Peek': {NoSetter}"] : [], findings);
    }

    public enum ParameterKind
    {
        Plain,
        Readonly,
        ReadonlyRef,
    }

    private ClassType Primitive(string name)
    {
        var type = model.Type(name);
        type.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        return type;
    }

    private static Field Field(ConcreteType owner, string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted, MemberModifiers modifiers = default)
    {
        var field = new Field(name, type, ownership, modifiers) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private Indexer Indexer(ConcreteType owner, string setter, Field? stored = null)
    {
        var written = setter == "mutating"
            ? new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), globals), noise.Name, integer, member: new FieldResult(noise, globals, []))
            : (Expression)new FieldReferenceExpression(HandBuiltModel.Node(), stored ?? count);
        var body = setter == "readonly"
            ? HandBuiltModel.Block()
            : HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), written, HandBuiltModel.Literal(integer, 1L), integer)));

        return new Indexer(integer, [new Parameter("index", integer)], default)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { Body = body, OwnModifiers = setter == "readonly" ? new MemberModifiers { IsReadonly = true } : null },
            DeclaringType = owner,
        };
    }

    private static LocalVariable Parameter(string name, IMistType type, ParameterKind kind)
    {
        var isRef = kind == ParameterKind.ReadonlyRef;
        var modifier = new ParameterModifier(kind != ParameterKind.Plain, isRef, OwnershipKind.Unrestricted, isRef ? ByRefDirection.In : ByRefDirection.None);
        return new LocalVariable(name, type) { IsRef = isRef, Parameter = new Parameter(name, type, modifier) };
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return Ref(new LocalVariable(name, type));
    }

    private static MemberAccessExpression FieldOf(Expression receiver, Field field, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private IndexExpression Element(Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(37), receiver, HandBuiltModel.Literal(integer, 0L), integer);
    }

    private ExpressionStatement Write(string form, Expression target, Expression other)
    {
        Expression written = form switch
        {
            "swap" => new SwapExpression(HandBuiltModel.Node(11), target, other, unit),
            "replace" => new ReplaceExpression(HandBuiltModel.Node(11), target, other, target.Type),
            "take-into" => new AssignmentExpression(HandBuiltModel.Node(11), target, Taken(other), target.Type),
            "take-from" => new AssignmentExpression(HandBuiltModel.Node(11), other, Taken(target), other.Type),
            _ => new AssignmentExpression(HandBuiltModel.Node(11), target, other, target.Type),
        };
        return new ExpressionStatement(written);
    }

    private static ReplaceExpression Taken(Expression source)
    {
        return new ReplaceExpression(HandBuiltModel.Node(13), source, new DefaultExpression(HandBuiltModel.Node(), source.Type), source.Type, isTake: true);
    }

    private List<string> Reported(ConcreteType owner, bool isReadonly, params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        var peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = isReadonly }) { Body = body, DeclaringType = owner };

        return model.Analyze(new ReadonlyAnalyzer(), body, owner: owner, member: peek)
            .Select(finding => $"{finding.Number.Value}@{finding.Position().Start.Column}: {finding.Message}")
            .ToList();
    }
}