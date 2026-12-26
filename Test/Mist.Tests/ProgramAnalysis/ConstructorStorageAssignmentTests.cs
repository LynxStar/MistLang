using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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

[Trait("Tier", "2")]
public sealed class ConstructorStorageAssignmentTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData(false, "=")]
    [InlineData(true, "=")]
    [InlineData(false, "+=")]
    [InlineData(false, "??=")]
    public void RefusedTupleTargetLeavesAnUnrelatedFieldOwed(bool nested, string operation)
    {
        var owner = HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        Expression fieldTarget(string name)
        {
            var field = new Field(name, need, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
            owner.FieldsList.Add(field);
            return new FieldReferenceExpression(HandBuiltModel.Node(), field);
        }

        Expression target = Tuple(fieldTarget("A"), fieldTarget("B"));
        if(nested)
        {
            target = Tuple(target, fieldTarget("D"));
        }

        _ = fieldTarget("C");
        var value = HandBuiltModel.Literal(target.Type);
        var body = HandBuiltModel.Block(operation switch
        {
            "+=" => new ExpressionStatement(new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, ErrorType.Instance, null, IncrementForm.None)),
            "??=" => new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type, isCoalescing: true)),
            _ => Write(target),
        });

        Assert.Equal(["MIST0210", "MIST0223"], PositionsThenAssignments(owner, body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefusedTupleTargetNamingAClassReceiverCreditsOnlyTheNamedField(bool nested)
    {
        var owner = HandBuiltModel.Class("Holder");
        var named = new Field("A", NonDefaultable(), OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        var owed = new Field("B", NonDefaultable(), OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.AddRange([named, owed]);
        Expression receiver = new ThisExpression(HandBuiltModel.Node(), owner);
        var target = Tuple(nested ? Tuple(receiver, receiver) : receiver, new FieldReferenceExpression(HandBuiltModel.Node(), named));

        Assert.Equal(["MIST0210", "MIST0223"], PositionsThenAssignments(owner, HandBuiltModel.Block(Write(target))));
    }

    [Fact]
    public void RefusedTupleTargetLeavesOnlyAnUnrelatedLocalUnassigned()
    {
        var owner = HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        LocalVariable[] locals = [new("x", need), new("y", need), new("z", need)];
        Expression read(int index)
        {
            return new LocalReferenceExpression(HandBuiltModel.Node(), locals[index]);
        }

        var body = HandBuiltModel.Block(
        [
            .. locals.Select(local => new LocalDeclarationStatement(local, null)),
            Write(Tuple(read(0), read(1))),
            .. locals.Select((_, index) => new ExpressionStatement(read(index))),
        ]);

        Assert.Equal(["MIST0210", "MIST0220"], PositionsThenAssignments(owner, body));
    }

    private static TupleLiteralExpression Tuple(params Expression[] elements)
    {
        return new(HandBuiltModel.Node(), elements, new string?[elements.Length], new TupleType([.. elements.Select(element => element.Type)]));
    }

    private IEnumerable<string> PositionsThenAssignments(ConcreteType owner, Block body)
    {
        var constructor = Declare(owner, body);
        var diagnostics = new DiagnosticBag();
        var failures = new ExpressionFailures();
        foreach(var rule in new IProgramAnalyzer[] { new OperatorAnalyzer(), new PositionAnalyzer(), new DefiniteAssignmentAnalyzer() })
        {
            rule.Analyze(model.Context(rule, diagnostics, body, [owner], owner, constructor, failures: failures));
        }

        return diagnostics.ToImmutableArray().Select(finding => finding.Number.Value);
    }

    [Theory]
    [InlineData("positive-field", true)]
    [InlineData("positive-field-initialized", false)]
    [InlineData("non-negative-field", false)]
    [InlineData("auto-property", true)]
    [InlineData("auto-getter-bodied-setter", true)]
    [InlineData("bodied-getter-alone", false)]
    [InlineData("static-auto-property", false)]
    public void ConstructorAssigningNothing_LeavesUnassignedOnlyStorageWithoutADefault(string slot, bool refused)
    {
        var integer = model.Type("Int32");
        integer.Modifiers = Public with { IsIntrinsic = true };
        var connection = HandBuiltModel.Class("Connection");
        connection.ConstructorsList.Add(new Constructor("Connection", connection, [new Parameter("port", integer)], Public));
        var owner = HandBuiltModel.Class("Account");

        if(slot.EndsWith("field", StringComparison.Ordinal) || slot.EndsWith("initialized", StringComparison.Ordinal))
        {
            owner.FieldsList.Add(new Field("Held", Refined(integer, slot.StartsWith("positive", StringComparison.Ordinal)), OwnershipKind.Unrestricted, Public)
            {
                DeclaringType = owner,
                Initializer = slot.EndsWith("initialized", StringComparison.Ordinal) ? HandBuiltModel.Literal(integer, 1L) : null,
            });
        }
        else
        {
            owner.PropertiesList.Add(Property(slot, connection, owner));
        }

        var body = HandBuiltModel.Block();
        var constructor = new Constructor("Account", owner, [], Public) { Body = body, DeclaringType = owner, DeclarationNode = HandBuiltModel.Node(37) };
        owner.ConstructorsList.Add(constructor);

        var findings = model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor);

        if(!refused)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0223", finding.Number.Value);
    }

    [Theory]
    [InlineData(false, "none", true)]
    [InlineData(false, "one-branch", true)]
    [InlineData(false, "every-branch", false)]
    [InlineData(false, "initializer", false)]
    [InlineData(false, "this-chain", false)]
    [InlineData(true, "none", true)]
    [InlineData(true, "one-branch", true)]
    [InlineData(true, "every-branch", false)]
    [InlineData(true, "initializer", false)]
    [InlineData(true, "this-chain", false)]
    public void DefaultBlockField_StillRequiresConstructorAssignmentOnEveryPath(bool isStruct, string assignment, bool refused)
    {
        ConcreteType owner = isStruct ? HandBuiltModel.Struct("Holder") : HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        var field = new Field("Item", need, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        owner.DefaultBlock = new DefaultBlock([new DefaultValueEntry(field.Name, HandBuiltModel.Literal(need))], new DefaultBlockDeclarationNode());

        if(assignment == "initializer")
        {
            field.Initializer = HandBuiltModel.Literal(need);
        }

        var target = new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner),
            field.Name, need, member: new FieldResult(field, owner, []));

        AssertAssignment(owner, target, assignment, refused);
    }

    [Theory]
    [InlineData("auto-property", "none", true)]
    [InlineData("auto-property", "one-branch", true)]
    [InlineData("auto-property", "every-branch", false)]
    [InlineData("auto-property", "initializer", false)]
    [InlineData("auto-property", "this-chain", false)]
    [InlineData("get-only-auto-property", "none", true)]
    [InlineData("get-only-auto-property", "one-branch", true)]
    [InlineData("get-only-auto-property", "every-branch", false)]
    [InlineData("get-only-auto-property", "initializer", false)]
    [InlineData("get-only-auto-property", "this-chain", false)]
    [InlineData("backing-property", "none", true)]
    [InlineData("backing-property", "one-branch", true)]
    [InlineData("backing-property", "every-branch", false)]
    [InlineData("backing-property", "initializer", false)]
    [InlineData("backing-property", "this-chain", false)]
    public void NonDefaultablePropertyStorage_RequiresConstructorAssignmentOnEveryPath(string shape, string assignment, bool refused)
    {
        var owner = HandBuiltModel.Class("Holder");
        var property = Property(shape, NonDefaultable(), owner);
        owner.PropertiesList.Add(property);

        if(assignment == "initializer")
        {
            property.Initializer = HandBuiltModel.Literal(property.Type);
        }

        var target = new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner),
            property.Name, property.Type, member: new PropertyResult(property, owner, []));

        AssertAssignment(owner, target, assignment, refused);
    }

    [Theory]
    [InlineData("need", "none", true)]
    [InlineData("need", "one-branch", true)]
    [InlineData("need", "every-branch", false)]
    [InlineData("need", "this-chain", false)]
    [InlineData("need-through-a-middle-base", "none", true)]
    [InlineData("need-through-a-middle-base", "every-branch", false)]
    [InlineData("need-under-a-constructor", "none", false)]
    [InlineData("need-under-an-initializer", "none", false)]
    [InlineData("integer", "none", false)]
    [InlineData("open", "none", true)]
    [InlineData("open", "every-branch", false)]
    [InlineData("open-with-a-default", "none", false)]
    public void AFieldInheritedWithoutADefault_IsOwedByTheConstructorOverABaseThatDeclaresNone(string shape, string assignment, bool refused)
    {
        var (root, held) = Holding("Root");
        var middle = HandBuiltModel.Class("Middle<>");
        middle.BaseType = new ConstructedType(root, [DeclarationFragments.Parameter(middle, middle.Scope, "U")]);
        var owner = HandBuiltModel.Class("Owner");
        IMistType argument = shape switch
        {
            "integer" => model.Type("Int32"),
            "open" => DeclarationFragments.Parameter(owner, owner.Scope, "V"),
            "open-with-a-default" => Open(owner, "default"),
            _ => NonDefaultable(),
        };
        owner.BaseType = new ConstructedType(shape == "need-through-a-middle-base" ? middle : root, [argument]);

        if(shape == "need-under-a-constructor")
        {
            root.ConstructorsList.Add(new Constructor(root.Name, root, [], Public) { DeclaringType = root });
        }
        else if(shape == "need-under-an-initializer")
        {
            held.Initializer = HandBuiltModel.Literal(held.Type);
        }

        var target = new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner),
            held.Name, argument, member: new FieldResult(held, root, []));

        AssertAssignment(owner, target, assignment, refused);
    }

    [Theory]
    [InlineData("parameter", "none", true)]
    [InlineData("parameter", "one-branch", true)]
    [InlineData("parameter", "every-branch", false)]
    [InlineData("stampable", "none", true)]
    [InlineData("default", "none", false)]
    [InlineData("pack", "none", true)]
    [InlineData("pack", "every-branch", false)]
    [InlineData("tuple", "none", true)]
    public void AFieldOfAnOpenType_IsOwedUnlessItsConstraintPromisesADefault(string open, string assignment, bool refused)
    {
        var owner = HandBuiltModel.Struct("Holder");
        var parameter = Open(owner, open);
        IMistType type = open switch
        {
            "pack" => new TupleType([new SpreadType(parameter)]),
            "tuple" => new TupleType([parameter, Number()]),
            _ => parameter,
        };
        var field = new Field("Item", type, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);

        AssertAssignment(owner, new FieldReferenceExpression(HandBuiltModel.Node(20), field), assignment, refused);
    }

    [Theory]
    [InlineData("every-branch", false, false, false)]
    [InlineData("one-branch", false, false, true)]
    [InlineData("every-branch", true, false, true)]
    [InlineData("every-branch", false, true, false)]
    [InlineData("one-branch", false, true, true)]
    [InlineData("every-branch", true, true, true)]
    public void NestedTupleWritesMustCoverEachRequiredLeafOnEveryPath(string assignment, bool needsSibling, bool throughThis, bool refused)
    {
        var owner = HandBuiltModel.Class("Holder");
        var inner = new TupleType([NonDefaultable(), needsSibling ? NonDefaultable() : Number()]);
        var outer = new TupleType([Number(), inner]);
        var field = new Field("Item", outer, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);

        Expression whole = throughThis ? ThroughThis(owner, field) : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        AssertAssignment(owner, Element(Element(whole, outer, 1), inner, 0), assignment, refused);
    }

    [Theory]
    [InlineData("write", null)]
    [InlineData("read", "MIST0222")]
    [InlineData("compound", "MIST0222")]
    [InlineData("swap", "MIST0222")]
    [InlineData("self", "MIST0222", false)]
    [InlineData("compound", "MIST0222", false)]
    [InlineData("swap", "MIST0222", false)]
    [InlineData("self", null, false, true)]
    [InlineData("compound", null, false, true)]
    [InlineData("swap", null, false, true)]
    public void OnlyAPlainWriteNavigatesANestedTupleOfThisUnread(string use, string? expected, bool throughThis = true, bool initialized = false)
    {
        var owner = HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        var inner = new TupleType([need, NonDefaultable()]);
        var outer = new TupleType([Number(), inner]);
        var field = new Field("Item", outer, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        Expression targetElement()
        {
            Expression whole = throughThis ? ThroughThis(owner, field) : new FieldReferenceExpression(HandBuiltModel.Node(), field);
            return Element(Element(whole, outer, 1), inner, 0);
        }

        var target = targetElement();
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", need));
        var used = use switch
        {
            "write" => Write(target).Expression,
            "read" => target,
            "self" => new AssignmentExpression(HandBuiltModel.Node(), target, targetElement(), need),
            "compound" => new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, need, null, IncrementForm.None),
            _ => new SwapExpression(HandBuiltModel.Node(), target, value, need),
        };
        var body = initialized
            ? HandBuiltModel.Block(Write(targetElement()), new ExpressionStatement(used), Write(ThroughThis(owner, field)))
            : HandBuiltModel.Block(new ExpressionStatement(used), Write(ThroughThis(owner, field)));
        var findings = model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, Declare(owner, body));

        Assert.Equal(expected is null ? [] : [expected], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("fixed-pack", "0", true)]
    [InlineData("fixed-pack", "01", false)]
    [InlineData("fixed-pack", "10", false)]
    [InlineData("tuple", "1", true)]
    [InlineData("tuple", "0", false)]
    [InlineData("tuple-in-this", "0", false)]
    [InlineData("labelled-tuple", "0", false)]
    [InlineData("tuple-with-text", "0", true)]
    [InlineData("tuple-with-text", "01", false)]
    public void AssigningEveryElementWithoutAZeroDefault_AssignsTheStorage(string storage, string assigned, bool refused)
    {
        var owner = HandBuiltModel.Struct("Holder");
        var pack = new TypeParameter("Ts", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed, PackLength = 2 };
        var text = new ClassType("String", "Standard", new Scope(null), null, null) { Modifiers = Public with { IsIntrinsic = true } };
        var tuple = new TupleType(storage switch
        {
            "fixed-pack" => [new SpreadType(pack)],
            "tuple-with-text" => [NonDefaultable(), text],
            _ => [NonDefaultable(), Number()],
        });
        var field = new Field("Item", storage == "labelled-tuple" ? new NamedTupleType(tuple, ["first", "second"]) : tuple, OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);

        Expression element(int index)
        {
            if(storage == "fixed-pack")
            {
                return new FieldReferenceExpression(HandBuiltModel.Node(20),
                    new Field($"Item{index + 1}", pack.ElementAt(index), default, default) { StorageSource = field, StorageElementIndex = index });
            }

            var positional = tuple.PositionalFields[index];
            Expression whole = storage == "tuple-in-this"
                ? new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner), field.Name, field.Type, member: new FieldResult(field, owner, []))
                : new FieldReferenceExpression(HandBuiltModel.Node(20), field);
            return new MemberAccessExpression(HandBuiltModel.Node(20), whole, positional.Name, positional.Type, member: new FieldResult(positional, tuple, []));
        }

        var body = HandBuiltModel.Block([.. assigned.Select(index => Write(element(index - '0')))]);
        var findings = model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, Declare(owner, body));

        Assert.Equal(refused ? ["MIST0223"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("one-branch", true)]
    [InlineData("every-branch", false)]
    public void AssigningThisWhole_AssignsEveryFieldOfAStruct(string assignment, bool refused)
    {
        var owner = HandBuiltModel.Struct("Holder");
        owner.FieldsList.Add(new Field("Item", NonDefaultable(), OwnershipKind.Unrestricted, Public) { DeclaringType = owner });

        AssertAssignment(owner, new ThisExpression(HandBuiltModel.Node(20), owner), assignment, refused);
    }

    [Fact]
    public void AssigningThisWhole_LetsTheConstructorReadEveryFieldAfterIt()
    {
        var owner = HandBuiltModel.Struct("Holder");
        var need = NonDefaultable();
        var field = new Field("Item", need, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        var other = new Field("Other", need, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.AddRange([field, other]);

        ExpressionStatement read(Field field)
        {
            return new ExpressionStatement(new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner), field.Name, need, member: new FieldResult(field, owner, [])));
        }

        var body = HandBuiltModel.Block(Write(new ThisExpression(HandBuiltModel.Node(), owner)), read(field), read(other));
        var constructor = Declare(owner, body);

        Assert.Empty(model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor));
    }

    [Theory]
    [InlineData("method", false, null)]
    [InlineData("method", true, null)]
    [InlineData("construction", false, null)]
    [InlineData("construction", true, null)]
    [InlineData("initializer-write", false, null)]
    [InlineData("initializer-write", true, null)]
    [InlineData("method", false, 0)]
    [InlineData("method", false, 2)]
    [InlineData("method", true, 2)]
    [InlineData("initializer-write", false, 0)]
    [InlineData("initializer-write", false, 2)]
    [InlineData("initializer-write", true, 2)]
    public void AConstructorMustAssignABareFieldBeforeLendingItsSlot(string callKind, bool assigned, int? packedCount)
    {
        var owner = HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        need.Modifiers = need.Modifiers with { IsOwned = true };
        var field = new Field("Item", need, OwnershipKind.Owned, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);

        var location = new FieldReferenceExpression(HandBuiltModel.Node(20), field);
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var parameter = new Parameter("slot", need, modifier);
        var value = model.Type("Int32");
        var pack = new TypeParameter("TArgs", 0, owner.Scope, null) { PackKind = TypePackKind.Unbracketed };
        var rest = new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true };
        var packed = Enumerable.Range(0, packedCount ?? 0).Select(_ => HandBuiltModel.Literal(value, 0L)).ToList();
        List<Parameter> parameters = packedCount is null ? [parameter] : [rest, parameter];
        IMistType[] types = packedCount is null ? [need] : [new TupleType([.. packed.Select(argument => argument.Type)]), need];
        Expression[] arguments = [.. packed, location];
        bool[] written = [.. packed.Select(_ => false), true];

        Expression call;
        if(callKind == "method")
        {
            var callee = new Method("Lend", need, parameters, Public with { IsStatic = true });
            if(packedCount is not null)
            {
                callee.TypeParametersList.Add(pack);
            }

            call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee), arguments, need, callee, types) { WrittenRef = written };
        }
        else
        {
            var newHolder = HandBuiltModel.Class("Other");
            if(packedCount is not null)
            {
                newHolder.TypeParametersList.Add(pack);
            }

            var allocation = new Constructor("Other", newHolder, parameters, Public);
            var output = new Field("Output", need, OwnershipKind.Owned, Public) { DeclaringType = newHolder };
            newHolder.FieldsList.Add(output);
            var write = new ObjectInitializerAssignment(HandBuiltModel.Node(30), output.Name, Write(location).Expression, need, member: new FieldResult(output, newHolder, []));
            call = new NewExpression(HandBuiltModel.Node(), newHolder, arguments, allocation, callKind == "initializer-write" ? [write] : [], types) { WrittenRef = written };
        }

        var invocation = new ExpressionStatement(call);
        var body = (assigned, callKind) switch
        {
            (true, _) => HandBuiltModel.Block(Write(location), invocation),
            (false, "initializer-write") => HandBuiltModel.Block(invocation),
            _ => HandBuiltModel.Block(invocation, Write(location)),
        };
        var constructor = Declare(owner, body);
        var findings = model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor);

        Assert.Equal(assigned ? [] : [("MIST0222", 21)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Theory]
    [InlineData("field", false)]
    [InlineData("field", true)]
    [InlineData("this-field", false)]
    [InlineData("this-field", true)]
    public void AConstructorMustAssignAFieldBeforeCallingALocalFunctionThatLendsItsSlot(string spelling, bool assigned)
    {
        var owner = HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        need.Modifiers = need.Modifiers with { IsOwned = true };
        var field = new Field("Item", need, OwnershipKind.Owned, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);

        Expression location = spelling == "field"
            ? new FieldReferenceExpression(HandBuiltModel.Node(20), field)
            : new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner), field.Name, need, member: new FieldResult(field, owner, []));
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var callee = new Method("Lend", need, [new Parameter("slot", need, modifier)], Public with { IsStatic = true });
        var lend = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee), [location], need, callee, [need])
        {
            WrittenRef = [true],
        };
        var voidType = model.Type("Void");
        var peek = new Method("peek", voidType, [], default) { Body = HandBuiltModel.Block(new ExpressionStatement(lend)) };
        var call = new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(50), new MethodReferenceExpression(HandBuiltModel.Node(), peek), [], voidType, peek, []));
        var store = Write(new FieldReferenceExpression(HandBuiltModel.Node(), field));
        var body = assigned
            ? HandBuiltModel.Block(new LocalFunctionStatement(peek, []), store, call)
            : HandBuiltModel.Block(new LocalFunctionStatement(peek, []), call, store);
        var constructor = Declare(owner, body);

        var findings = model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor);

        Assert.Equal(assigned ? [] : [("MIST0221", 51)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void DefaultBlockEntry_DoesNotAllowReadingTheFieldBeforeConstructorAssignment()
    {
        var owner = HandBuiltModel.Class("Holder");
        var need = NonDefaultable();
        var field = new Field("Item", need, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        owner.DefaultBlock = new DefaultBlock([new DefaultValueEntry(field.Name, HandBuiltModel.Literal(need))], new DefaultBlockDeclarationNode());
        var target = new MemberAccessExpression(HandBuiltModel.Node(20), new ThisExpression(HandBuiltModel.Node(), owner),
            field.Name, need, member: new FieldResult(field, owner, []));
        var body = HandBuiltModel.Block(new ExpressionStatement(target), Write(target));
        var constructor = Declare(owner, body);

        var finding = Assert.Single(model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor));

        Assert.Equal("MIST0222", finding.Number.Value);
    }

    [Fact]
    public void StaticConstructor_DoesNotOweInstanceStorageAssignment()
    {
        var owner = HandBuiltModel.Class("Holder");
        owner.FieldsList.Add(new Field("Item", NonDefaultable(), OwnershipKind.Unrestricted, Public) { DeclaringType = owner });
        var body = HandBuiltModel.Block();
        var constructor = new Constructor(owner.Name, owner, [], Public with { IsStatic = true })
        {
            Body = body,
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(37),
        };
        owner.ConstructorsList.Add(constructor);

        Assert.Empty(model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor));
    }

    private static (ClassType Declared, Field Held) Holding(string name)
    {
        var declared = HandBuiltModel.Class($"{name}<>");
        var held = new Field("Held", DeclarationFragments.Parameter(declared, declared.Scope, "T"), OwnershipKind.Unrestricted, Public) { DeclaringType = declared };
        declared.FieldsList.Add(held);
        return (declared, held);
    }

    private ClassType NonDefaultable()
    {
        var need = HandBuiltModel.Class("Need");
        need.ConstructorsList.Add(new Constructor(need.Name, need, [new Parameter("value", model.Type("Int32"))], Public));
        return need;
    }

    private static TypeParameter Open(ConcreteType owner, string constraint)
    {
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "V");

        if(constraint is "default" or "stampable")
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(constraint == "default" ? TypeParameterConstraintKind.Default : TypeParameterConstraintKind.Stampable));
        }
        else if(constraint == "pack")
        {
            parameter.PackKind = TypePackKind.Unbracketed;
        }

        return parameter;
    }

    private static MemberAccessExpression ThroughThis(ConcreteType owner, Field field)
    {
        return new(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), owner), field.Name, field.Type, member: new FieldResult(field, owner, []));
    }

    private static MemberAccessExpression Element(Expression receiver, TupleType tuple, int index)
    {
        var item = tuple.PositionalFields[index];
        return new(HandBuiltModel.Node(), receiver, item.Name, item.Type, member: new FieldResult(item, tuple, []));
    }

    private static StructType Number()
    {
        return new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = Public with { IsIntrinsic = true } };
    }

    private void AssertAssignment(ConcreteType owner, Expression target, string assignment, bool refused)
    {
        var condition = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("condition", model.Type("Boolean")));
        var body = assignment switch
        {
            "one-branch" => HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(Write(target)), null)),
            "every-branch" => HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(Write(target)), HandBuiltModel.Block(Write(target)))),
            _ => HandBuiltModel.Block(),
        };
        Constructor constructor;

        if(assignment == "this-chain")
        {
            var assignedBody = HandBuiltModel.Block(Write(target));
            var assignedConstructor = Declare(owner, assignedBody);
            Assert.Empty(model.Analyze(new DefiniteAssignmentAnalyzer(), assignedBody, [owner], owner, assignedConstructor));
            constructor = new Constructor(owner.Name, owner, [new Parameter("ignored", model.Type("Int32"))], Public)
            {
                Body = body,
                DeclaringType = owner,
                DeclarationNode = HandBuiltModel.Node(37),
                ChainKind = ConstructorChainKind.This,
                ChainedConstructor = assignedConstructor,
            };
            owner.ConstructorsList.Add(constructor);
        }
        else
        {
            constructor = Declare(owner, body);
        }

        var findings = model.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor);

        Assert.Equal(refused ? ["MIST0223"] : [], findings.Select(finding => finding.Number.Value));
    }

    private static Constructor Declare(ConcreteType owner, Block body)
    {
        var constructor = new Constructor(owner.Name, owner, [], Public)
        {
            Body = body,
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(37),
        };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static ExpressionStatement Write(Expression target)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(target.Type), target.Type));
    }

    private static RefinedType Refined(IMistType integer, bool positive)
    {
        return new RefinedType(integer, HandBuiltModel.Node(), positive ? "PositiveInt" : "NonNegativeInt")
        {
            Predicate = new ComparisonPattern(HandBuiltModel.Node(), integer,
                positive ? ComparisonKind.GreaterThan : ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 0L)),
        };
    }

    private static Property Property(string slot, IMistType type, ConcreteType owner)
    {
        var auto = new PropertyAccessor { IsAuto = true };
        var bodied = new PropertyAccessor { Body = HandBuiltModel.Block() };

        return new Property("Link", type, slot == "static-auto-property" ? Public with { IsStatic = true } : Public)
        {
            DeclaringType = owner,
            Getter = slot.StartsWith("bodied", StringComparison.Ordinal) || slot == "backing-property" ? bodied : auto,
            Setter = slot switch
            {
                "bodied-getter-alone" or "get-only-auto-property" => null,
                "auto-getter-bodied-setter" or "backing-property" => bodied,
                _ => auto,
            },
            UsesBackingField = slot is "auto-getter-bodied-setter" or "backing-property",
        };
    }
}