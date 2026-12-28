using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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
public sealed class ValueWritesTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType counter = HandBuiltModel.Class("Counter");
    private readonly StructType point = HandBuiltModel.Struct("Pt");
    private readonly ClassType integer;
    private readonly Field count;
    private readonly Field spot;
    private readonly Field other;
    private readonly Field calls;
    private readonly Field x;
    private readonly Method add;
    private readonly Method log;
    private readonly Method move;
    private readonly Property level;
    private readonly Property written;

    public ValueWritesTests()
    {
        integer = model.Type("Int32");
        count = Of(new Field("Count", integer, default, default) { DeclaringType = counter });
        spot = Of(new Field("Spot", point, default, default) { DeclaringType = counter });
        other = Of(new Field("Other", counter, default, default) { DeclaringType = counter });
        calls = Of(new Field("Calls", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = counter });
        x = new Field("X", integer, default, default) { DeclaringType = point };
        point.FieldsList.Add(x);
        add = Member("Add", counter, Set(Own(count)));
        log = Member("Log", counter, Set(Own(calls)));
        move = Member("Move", point, Set(Own(x)));
        level = new Property("Level", integer, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = counter };
        written = new Property("Written", integer, default)
        {
            Getter = new PropertyAccessor { Body = add.Body },
            Setter = new PropertyAccessor { Body = log.Body },
            DeclaringType = counter,
        };
    }

    [Theory]
    [InlineData("own field")]
    [InlineData("compound assignment")]
    [InlineData("exchange")]
    [InlineData("field of a stored struct")]
    [InlineData("member of a stored struct")]
    [InlineData("auto setter")]
    [InlineData("getter that writes")]
    [InlineData("getter in a pattern")]
    [InlineData("another member")]
    [InlineData("method group")]
    [InlineData("local that refers to it")]
    [InlineData("handed to a method that writes it")]
    [InlineData("handed to an operator that writes it")]
    [InlineData("field lent to a method that writes it")]
    [InlineData("field lent to a method not seen")]
    [InlineData("field lent to a .NET extension's ref receiver")]
    [InlineData("ref local")]
    [InlineData("local function")]
    [InlineData("ref member that lends its field")]
    [InlineData("ref property that lends its field")]
    [InlineData("ref property that lends a static and writes")]
    [InlineData("ref member that lends what another lends")]
    [InlineData("ref member that lends the field it is handed")]
    [InlineData("ref member that lends a field of the argument it is")]
    [InlineData("field of the stored struct a ref member lends")]
    [InlineData("local given another object on one path")]
    [InlineData("local given another object after the write")]
    [InlineData("local given it back")]
    [InlineData("local a function writes after it is given it")]
    [InlineData("local a function gives it")]
    [InlineData("ref local bound to its field last")]
    [InlineData("member that returns it")]
    [InlineData("member that returns what another returns")]
    [InlineData("member that returns it on one path")]
    [InlineData("property that returns it")]
    [InlineData("extension property that returns it")]
    [InlineData("local given what a member returns")]
    [InlineData("static method that returns the argument it is")]
    [InlineData("operator that returns the operand it is")]
    [InlineData("local function that returns it")]
    [InlineData("local function that returns a local holding it")]
    [InlineData("local given again what a local function returns")]
    [InlineData("task of a member that returns it")]
    [InlineData("assignment that stores it")]
    [InlineData("ref member of what a member returns")]
    [InlineData("local function that returns a captured local after it is given it")]
    [InlineData("local function that returns what another returns while a local holds it")]
    [InlineData("local a function gives another local after it is given it")]
    [InlineData("local a function gives it when it runs again")]
    [InlineData("local a function gives it when it calls itself")]
    [InlineData("local a function gives it before it returns it")]
    [InlineData("local given it in a loop that makes a function")]
    public void AMemberThatChangesTheValueItRunsOnWritesIt(string form)
    {
        Assert.True(ValueWrites.By(new FlowGraphs(), Member("Probe", counter, Body(form))));
    }

    [Theory]
    [InlineData("static field")]
    [InlineData("field of another object")]
    [InlineData("member of the object a field refers to")]
    [InlineData("local of the same type")]
    [InlineData("copy of a stored struct")]
    [InlineData("setter that writes only a static")]
    [InlineData("handed to a method that only reads it")]
    [InlineData("stored struct handed by value")]
    [InlineData("field lent to a method that only reads it")]
    [InlineData("field lent to a .NET extension's in receiver")]
    [InlineData("ref local only read")]
    [InlineData("member of object")]
    [InlineData("ref member that lends a static")]
    [InlineData("ref property that lends a static")]
    [InlineData("ref member that lends a field of another object")]
    [InlineData("ref member that lends a field of the other argument")]
    [InlineData("ref members that lend each other")]
    [InlineData("local given another object first")]
    [InlineData("local that refers to the other object")]
    [InlineData("local exchanged for another object")]
    [InlineData("local a function reads after it is given another object")]
    [InlineData("parameter given another object first")]
    [InlineData("ref local bound to another object's field last")]
    [InlineData("member that returns another object")]
    [InlineData("assignment that stores another object")]
    [InlineData("assignment that copies a stored struct")]
    [InlineData("local function that returns a captured local given another object since the last call")]
    [InlineData("local function that returns what another returns once a local holds another object")]
    [InlineData("member that returns it only read")]
    [InlineData("member that returns the object a field refers to")]
    [InlineData("member that returns a copy of a stored struct")]
    [InlineData("static method that returns the other argument")]
    [InlineData("local function that returns another object")]
    [InlineData("local written before it is given it, which a lambda reads")]
    [InlineData("local written before it is given it, which a local function reads")]
    [InlineData("local function that returns its own local given another object")]
    [InlineData("local function that returns a captured local before it is given it")]
    [InlineData("local written before a lambda that gives it")]
    [InlineData("members that return each other")]
    [InlineData("local functions that return each other")]
    public void AMemberThatChangesSomethingElseDoesNotWriteItsValue(string form)
    {
        Assert.False(ValueWrites.By(new FlowGraphs(), Member("Probe", counter, Body(form))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARecursiveRefReturnKeepsTheOuterCallsRestrictionOnACapturedReceiver(bool stillHeld)
    {
        var alias = new LocalVariable("alias", counter);
        var self = new ThisExpression(HandBuiltModel.Node(), counter);
        var body = HandBuiltModel.Block();
        var byRef = new MemberModifiers { IsRef = true };
        var outer = new Method("outer", integer, [], byRef) { Body = body };
        var inner = new Method("inner", integer, [], byRef)
        {
            Body = HandBuiltModel.Block(
                new IfStatement(Name(new LocalVariable("again", model.Type("Boolean"))), HandBuiltModel.Block(Return(CallNested(outer))), null),
                Return(Read(Name(alias), count))),
        };
        body.Statements = [Return(CallNested(inner))];
        var probe = Member("Probe", counter,
            new LocalDeclarationStatement(alias, self),
            new LocalFunctionStatement(outer, []),
            new LocalFunctionStatement(inner, []),
            new ExpressionStatement(CallNested(outer)),
            Give(alias, stillHeld ? self : Name(new LocalVariable("other", counter))),
            Set(CallNested(outer)));

        Assert.Equal(stillHeld, ValueWrites.By(new FlowGraphs(), probe));
    }

    [Fact]
    public void AMemberWhoseBodyMayNotBeTheOneThatRunsIsNotKnownToWrite()
    {
        var shape = new AbstractType("Shape", "Probe", new Scope(null), null, null);

        Assert.False(ValueWrites.By(new FlowGraphs(), Member("Default", shape, Set(Own(count)))));
        Assert.False(ValueWrites.By(new FlowGraphs(), new Method("Bodiless", integer, [], default) { DeclaringType = counter }));
        Assert.False(ValueWrites.By(new FlowGraphs(), null));
    }

    [Fact]
    public void MembersThatCallEachOtherAreEachReadOnce()
    {
        var calling = HandBuiltModel.Block(new ExpressionStatement(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", integer))));
        var first = new Method("First", integer, [], default) { Body = calling, DeclaringType = counter };
        calling.Statements = [new ExpressionStatement(Call(new ThisExpression(HandBuiltModel.Node(), counter), first))];

        Assert.False(ValueWrites.By(new FlowGraphs(), first));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExtensionMemberIsJudgedByItsReceiver(bool writes)
    {
        var self = new LocalVariable("self", counter);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self };
        var target = writes ? Read(Name(self), count) : Read(Name(new LocalVariable("made", counter)), count);

        Assert.Equal(writes, ValueWrites.By(new FlowGraphs(), new Method("Grow", integer, [], default) { Body = HandBuiltModel.Block(Set(target)), DeclaringBlock = block }));
    }

    [Theory]
    [InlineData("argument", true)]
    [InlineData("argument", false)]
    [InlineData("ref local", true)]
    [InlineData("ref local", false)]
    public void AFieldOfAReadonlyConstrainedValueIsLentToARefThatOnlyReadsIt(string site, bool writes)
    {
        var lent = Read(Name(new LocalVariable("t", Constrained())), count);
        var alias = new LocalVariable("r", integer) { IsRef = true };
        Statement use = writes ? Set(Name(alias)) : new ExpressionStatement(Name(alias));
        Statement[] body = site == "argument" ? [Lend(lent, writes)] : [new LocalDeclarationStatement(alias, lent), use];

        var findings = model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(body));

        Assert.Equal(writes ? ["MIST0252"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("field", ByRefDirection.Ref, true)]
    [InlineData("field a selection picks", ByRefDirection.Ref, true)]
    [InlineData("ref local", ByRefDirection.Ref, true)]
    [InlineData("field", ByRefDirection.In, false)]
    [InlineData("ref local", ByRefDirection.In, false)]
    [InlineData("the value itself", ByRefDirection.Ref, false)]
    [InlineData("field of another object", ByRefDirection.Ref, false)]
    public void AFieldOfAReadonlyConstrainedValueIsNotLentToAClrReceiverThatMayWriteIt(string receiver, ByRefDirection direction, bool refused)
    {
        var value = Name(new LocalVariable("t", Constrained()));
        var alias = new LocalVariable("r", point) { IsRef = true };
        Statement[] body = receiver switch
        {
            "field" => [new ExpressionStatement(Extending(Read(value, spot), direction))],
            "field a selection picks" => [new ExpressionStatement(Extending(FrameFragments.Select(Read(value, spot)), direction))],
            "ref local" => [new LocalDeclarationStatement(alias, Read(value, spot)), new ExpressionStatement(Extending(Name(alias), direction))],
            "the value itself" => [new ExpressionStatement(Extending(value, direction))],
            _ => [new ExpressionStatement(Extending(Read(Name(new LocalVariable("made", counter)), spot), direction))],
        };

        Assert.Equal(refused ? ["MIST0252"] : [], model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(body)).Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("ref member")]
    [InlineData("ref local")]
    [InlineData("another generic method")]
    public void AFieldOfAReadonlyConstrainedValueIsReturnedByRefAndRefusedWhereItIsWritten(string form)
    {
        var type = Constrained();
        var parameter = new Parameter("t", type);
        var value = Name(new LocalVariable("t", type) { Parameter = parameter });
        var reference = new LocalVariable("r", integer) { IsRef = true };
        Statement[] body = form switch
        {
            "field" => [Return(Read(value, count))],
            "ref member" => [Return(Call(value, Lending("Slot", Own(count))))],
            "ref local" => [new LocalDeclarationStatement(reference, Read(value, count)), Return(Name(reference))],
            _ => [Return(CallStatic(LendingArgument(), value))],
        };
        var at = new Method("At", integer, [parameter], new MemberModifiers { IsStatic = true, IsRef = true }) { Body = HandBuiltModel.Block(body), DeclaringType = counter };
        var call = CallStatic(at, Name(new LocalVariable("made", counter)));

        Assert.Empty(model.Analyze(new PositionAnalyzer(), at.Body));
        Assert.Equal("MIST0252", ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), call, new CloneDerivation([]))?.Diagnostic.Number.Value);
        Assert.Equal(["MIST0252"], model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(reference, call), Set(Name(reference))))
            .Select(finding => finding.Number.Value));
        Assert.Empty(model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(reference, call), new ExpressionStatement(Name(reference)))));
    }

    [Theory]
    [InlineData("its field", true)]
    [InlineData("a static", false)]
    [InlineData("a field of another object", false)]
    public void WritingThroughARefMemberOfAReadonlyConstrainedValueIsRefusedWhenItLendsItsStorage(string lends, bool refused)
    {
        var slot = Lending("Slot", lends switch { "its field" => Own(count), "a static" => Own(calls), _ => Read(Own(other), count) });
        var target = Call(Name(new LocalVariable("t", Constrained())), slot);

        Assert.Equal(refused, ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), target, new CloneDerivation([])) is not null);
    }

    [Fact]
    public void AGenericBodyDoesNotFollowWhatAMemberOfAReadonlyConstrainedValueReturns()
    {
        var returned = Call(Name(new LocalVariable("t", Constrained())), Giving(new ThisExpression(HandBuiltModel.Node(), counter)));

        Assert.Null(ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), Read(returned, count), new CloneDerivation([])));
        Assert.Null(ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), Call(returned, Lending("Slot", Own(count))), new CloneDerivation([])));
    }

    private InvocationExpression Extending(Expression receiver, ByRefDirection direction)
    {
        return Call(receiver, new Method("Increment", integer, [], new MemberModifiers { IsClrProjected = true })
        {
            ClrReceiver = new ParameterModifier(direction == ByRefDirection.In, IsRef: true, OwnershipKind.Unrestricted, direction),
        });
    }

    private TypeParameter Constrained()
    {
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.AddRange([new TypeConstraint(counter), new KeywordConstraint(TypeParameterConstraintKind.Readonly)]);
        return type;
    }

    private Statement[] Body(string form)
    {
        var node = HandBuiltModel.Node();
        var self = new ThisExpression(node, counter);
        var alias = new LocalVariable("me", counter);
        var made = new LocalVariable("made", counter);
        var copied = new LocalVariable("copied", counter);
        var copy = new LocalVariable("copy", point);
        var reference = new LocalVariable("r", integer) { IsRef = true };
        var given = new Parameter("given", counter);
        var passed = new LocalVariable("given", counter) { Parameter = given };
        var show = new Method("show", integer, [], default) { Body = HandBuiltModel.Block(new ExpressionStatement(Read(Name(alias), count))) };

        return form switch
        {
            "ref member that lends its field" => [Set(Call(self, Lending("Slot", Own(count))))],
            "ref member that lends a static" => [Set(Call(self, Lending("Slot", Own(calls))))],
            "ref member that lends a field of another object" => [Set(Call(self, Lending("Slot", Read(Own(other), count))))],
            "ref property that lends its field" => [Set(Get(self, LendingProperty(Own(count))))],
            "ref property that lends a static and writes" => [Set(Get(self, LendingProperty(Own(calls), Set(Own(count)))))],
            "ref property that lends a static" => [Set(Get(self, LendingProperty(Own(calls))))],
            "ref member that lends what another lends" => [Set(Call(self, Lending("Outer", Call(self, Lending("Slot", Own(count))))))],
            "ref members that lend each other" => [Set(Call(self, Cycle()))],
            "ref member that lends the field it is handed" => [Set(Forward(Own(count)))],
            "ref member that lends a field of the argument it is" => [Set(CallStatic(LendingArgument(), self))],
            "ref member that lends a field of the other argument" => [Set(CallStatic(LendingArgument(), Name(made)))],
            "field of the stored struct a ref member lends" => [Set(Read(Call(self, Lending("Place", Own(spot))), x))],
            "local given another object first" => [new LocalDeclarationStatement(alias, self), Give(alias, Name(made)), Set(Read(Name(alias), count))],
            "local that refers to the other object" => [new LocalDeclarationStatement(alias, self), Give(alias, Name(made)), new LocalDeclarationStatement(copied, Name(alias)), Set(Read(Name(copied), count))],
            "local exchanged for another object" => [new LocalDeclarationStatement(alias, self), new ExpressionStatement(new SwapExpression(node, Name(alias), Name(made), model.Type("Void"))), Set(Read(Name(alias), count))],
            "local given another object on one path" => [new LocalDeclarationStatement(alias, self), new IfStatement(Name(new LocalVariable("b", model.Type("Boolean"))), HandBuiltModel.Block(Give(alias, Name(made))), null), Set(Read(Name(alias), count))],
            "local given another object after the write" => [new LocalDeclarationStatement(alias, self), Set(Read(Name(alias), count)), Give(alias, Name(made))],
            "local given it back" => [new LocalDeclarationStatement(alias, self), Give(alias, Name(made)), Give(alias, self), Set(Read(Name(alias), count))],
            "local a function writes after it is given it" => [new LocalDeclarationStatement(alias, Name(made)), Make(Set(Read(Name(alias), count))), Give(alias, self)],
            "local a function gives it" => [new LocalDeclarationStatement(alias, Name(made)), Make(Give(alias, self)), Set(Read(Name(alias), count))],
            "local a function reads after it is given another object" => [new LocalDeclarationStatement(alias, self), Give(alias, Name(made)), Make(Set(Read(Name(alias), count)))],
            "parameter given another object first" => [new ExpressionStatement(CallStatic(new Method("Fill", integer, [given], new MemberModifiers { IsStatic = true })
            {
                Body = HandBuiltModel.Block(Give(passed, Name(made)), Set(Read(Name(passed), count))),
                DeclaringType = counter,
            }, self))],
            "ref local bound to another object's field last" => [new LocalDeclarationStatement(reference, Own(count)), new RefRebindStatement(node, Name(reference), Read(Name(made), count)), Set(Name(reference))],
            "ref local bound to its field last" => [new LocalDeclarationStatement(reference, Read(Name(made), count)), new RefRebindStatement(node, Name(reference), Own(count)), Set(Name(reference))],
            "member that returns it" => [Set(Read(Call(self, Giving(self)), count))],
            "member that returns what another returns" => [new ExpressionStatement(Call(Call(self, Giving(Call(self, Giving(self)))), add))],
            "member that returns it on one path" => [Set(Read(Call(self, Giving(self, new IfStatement(Name(new LocalVariable("b", model.Type("Boolean"))), HandBuiltModel.Block(GiveBack(Name(made))), null))), count))],
            "property that returns it" => [new ExpressionStatement(Call(Get(self, new Property("Me", counter, default) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block(GiveBack(self)) }, DeclaringType = counter }), add))],
            "extension property that returns it" => [new ExpressionStatement(Call(new ExtensionPropertyAccessExpression(node, self, ExtensionSelf(), "Probe", counter), add))],
            "local given what a member returns" => [new LocalDeclarationStatement(alias, Call(self, Giving(self))), Set(Read(Name(alias), count))],
            "static method that returns the argument it is" => [Set(Read(CallStatic(Returning(given, passed), self), count))],
            "static method that returns the other argument" => [new LocalDeclarationStatement(alias, self), Set(Read(CallStatic(Returning(given, passed), Name(made)), count))],
            "operator that returns the operand it is" => [Set(Read(new UnaryExpression(node, UnaryOperatorKind.Negate, self, counter)
            {
                Operator = new Operator(OperatorKind.Minus, counter, [given], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(GiveBack(Name(passed))), DeclaringType = counter },
            }, count))],
            "local function that returns it" => Nested(GiveBack(self)),
            "local function that returns a local holding it" => [new LocalDeclarationStatement(alias, self), .. Nested(GiveBack(Name(alias)))],
            "local given again what a local function returns" => [new LocalDeclarationStatement(copied, Name(made)), .. Nested(copied, new LocalDeclarationStatement(alias, self), GiveBack(Name(alias)))],
            "local function that returns another object" => [new LocalDeclarationStatement(alias, self), .. Nested(GiveBack(Name(made)))],
            "local functions that return each other" => MutualFunctions(),
            "task of a member that returns it" => [Set(Read(Call(new AsyncExpression(node, Call(self, Giving(self)), model.Type("Task"), isLift: true), Drop()), count))],
            "assignment that stores it" => [Set(Read(new AssignmentExpression(node, Name(alias), self, counter), count))],
            "assignment that stores another object" => [new LocalDeclarationStatement(alias, self), Set(Read(new AssignmentExpression(node, Name(alias), Name(made), counter), count))],
            "assignment that copies a stored struct" => [new ExpressionStatement(Call(new AssignmentExpression(node, Name(copy), Own(spot), point), move))],
            "local function that returns a captured local after it is given it" => Captured(alias, nested: false, Name(made), self),
            "local function that returns a captured local given another object since the last call" => Captured(alias, nested: false, self, Name(made)),
            "local function that returns what another returns while a local holds it" => Captured(alias, nested: true, self, self),
            "local function that returns what another returns once a local holds another object" => Captured(alias, nested: true, self, Name(made)),
            "local a function gives another local after it is given it" =>
            [
                new LocalDeclarationStatement(alias, Name(made)), new LocalDeclarationStatement(copied, Name(made)), Make(Give(copied, Name(alias))),
                Give(alias, self), Set(Read(Name(copied), count)),
            ],
            "local a function gives it when it runs again" => [new LocalDeclarationStatement(alias, Name(made)), Make(Set(Read(Name(alias), count)), Give(alias, self))],
            "local a function gives it when it calls itself" => Recursive(copied, new LocalDeclarationStatement(alias, Name(made)), Give(alias, self), GiveBack(Name(alias))),
            "local a function gives it before it returns it" => [new LocalDeclarationStatement(alias, Name(made)), .. Nested(Give(alias, self), GiveBack(Name(alias)))],
            "local given it in a loop that makes a function" =>
            [
                new LocalDeclarationStatement(alias, Name(made)),
                new WhileStatement(Name(new LocalVariable("b", model.Type("Boolean"))), HandBuiltModel.Block(Set(Read(Name(alias), count)), Make(new ExpressionStatement(Read(Name(alias), count))), Give(alias, self))),
            ],
            "local written before it is given it, which a lambda reads" =>
                [new LocalDeclarationStatement(alias, Name(made)), Make(new ExpressionStatement(Read(Name(alias), count))), Set(Read(Name(alias), count)), Give(alias, self)],
            "local written before it is given it, which a local function reads" =>
            [
                new LocalDeclarationStatement(alias, Name(made)), new LocalFunctionStatement(show, []), Set(Read(Name(alias), count)),
                new ExpressionStatement(CallNested(show)), Give(alias, self), new ExpressionStatement(CallNested(show)),
            ],
            "local function that returns its own local given another object" =>
                [new LocalDeclarationStatement(copied, self), .. Nested(copied, new LocalDeclarationStatement(alias, self), Give(alias, Name(made)), Set(Read(Name(alias), count)), GiveBack(Name(alias)))],
            "local function that returns a captured local before it is given it" => [new LocalDeclarationStatement(alias, Name(made)), .. Nested(GiveBack(Name(alias))), Give(alias, self)],
            "local written before a lambda that gives it" => [new LocalDeclarationStatement(alias, Name(made)), Set(Read(Name(alias), count)), Make(Give(alias, self))],
            "ref member of what a member returns" => [Set(Call(Call(self, Giving(self)), Lending("Slot", Own(count))))],
            "member that returns another object" => [Set(Read(Call(self, Giving(Name(made))), count))],
            "member that returns it only read" => [new LocalDeclarationStatement(alias, Call(self, Giving(self))), new ExpressionStatement(Read(Name(alias), count)), new ExpressionStatement(Call(Name(alias), log))],
            "member that returns the object a field refers to" => [Set(Read(Call(self, Giving(Own(other))), count))],
            "member that returns a copy of a stored struct" => [new ExpressionStatement(Call(Call(self, Giving(Own(spot))), move))],
            "members that return each other" => [Set(Read(Call(self, MutualMembers()), count))],
            "field lent to a .NET extension's ref receiver" => [new ExpressionStatement(Extending(Own(spot), ByRefDirection.Ref))],
            "field lent to a .NET extension's in receiver" => [new ExpressionStatement(Extending(Own(spot), ByRefDirection.In))],
            "own field" => [Set(Own(count))],
            "compound assignment" => [new ExpressionStatement(new CompoundAssignmentExpression(node, Own(count), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1L), integer, null, IncrementForm.None))],
            "exchange" => [new ExpressionStatement(new SwapExpression(node, Own(count), Name(new LocalVariable("n", integer)), model.Type("Void")))],
            "field of a stored struct" => [Set(Read(Own(spot), x))],
            "member of a stored struct" => [new ExpressionStatement(Call(Own(spot), move))],
            "auto setter" => [Set(Get(self, level))],
            "getter that writes" => [new ExpressionStatement(Get(self, written))],
            "getter in a pattern" => [new ExpressionStatement(new IsPatternExpression(node, self, new PropertyPattern(node, counter,
                [new PropertySubpattern(node, written.Name, new CatchAllPattern(node, integer, new LocalVariable("read", integer)), integer, new PropertyResult(written, counter, []))]), model.Type("Boolean")))],
            "another member" => [new ExpressionStatement(Call(self, add))],
            "method group" => [new ExpressionStatement(new FunctionReferenceExpression(node, self, add, new FunctionType([], integer)))],
            "local that refers to it" => [new LocalDeclarationStatement(alias, self), Set(Read(Name(alias), count))],
            "handed to a method that writes it" => [Hand(self, writes: true)],
            "handed to an operator that writes it" => [new ExpressionStatement(new UnaryExpression(node, UnaryOperatorKind.Negate, self, integer) { Operator = Negation() })],
            "field lent to a method that writes it" => [Lend(Own(count), writes: true)],
            "field lent to a method not seen" => [Lend(Own(count), writes: null)],
            "ref local" => [new LocalDeclarationStatement(reference, Own(count)), Set(Name(reference))],
            "local function" => [new LocalFunctionStatement(new Method("go", integer, [], default) { Body = add.Body }, [])],
            "static field" => [Set(Own(calls))],
            "field of another object" => [Set(Read(Name(made), count))],
            "member of the object a field refers to" => [new ExpressionStatement(Call(Own(other), add))],
            "local of the same type" => [new LocalDeclarationStatement(made, Name(new LocalVariable("given", counter))), new ExpressionStatement(Call(Name(made), add))],
            "copy of a stored struct" => [new LocalDeclarationStatement(copy, Own(spot)), new ExpressionStatement(Call(Name(copy), move))],
            "setter that writes only a static" => [Set(Get(self, written))],
            "handed to a method that only reads it" => [Hand(self, writes: false)],
            "stored struct handed by value" => [HandStruct()],
            "field lent to a method that only reads it" => [Lend(Own(count), writes: false)],
            "ref local only read" => [new LocalDeclarationStatement(reference, Own(count)), new ExpressionStatement(Name(reference))],
            "member of object" => [new ExpressionStatement(Call(self, new Method("GetHashCode", integer, [], default) { DeclaringType = model.Type("Object") }))],
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }

    private static Method Lending(string name, Expression place)
    {
        return new Method(name, place.Type, [], new MemberModifiers { IsRef = true }) { Body = HandBuiltModel.Block(Return(place)), DeclaringType = HandBuiltModel.Class("Counter") };
    }

    private Method LendingArgument()
    {
        var given = new Parameter("given", counter);
        return new Method("Of", integer, [given], new MemberModifiers { IsStatic = true, IsRef = true })
        {
            Body = HandBuiltModel.Block(Return(Read(Name(new LocalVariable("given", counter) { Parameter = given }), count))),
            DeclaringType = counter,
        };
    }

    private Property LendingProperty(Expression place, params Statement[] before)
    {
        return new Property("Top", integer, new MemberModifiers { IsRef = true }) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block([.. before, Return(place)]) }, DeclaringType = counter };
    }

    private Method Cycle()
    {
        var body = HandBuiltModel.Block();
        var first = new Method("First", integer, [], new MemberModifiers { IsRef = true }) { Body = body, DeclaringType = counter };
        body.Statements = [Return(Call(new ThisExpression(HandBuiltModel.Node(), counter), Lending("Second", Call(new ThisExpression(HandBuiltModel.Node(), counter), first))))];
        return first;
    }

    private InvocationExpression Forward(Expression place)
    {
        var parameter = new Parameter("given", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        return CallStatic(new Method("Same", integer, [parameter], new MemberModifiers { IsStatic = true, IsRef = true })
        {
            Body = HandBuiltModel.Block(Return(Name(new LocalVariable("given", integer) { Parameter = parameter, IsRef = true }))),
            DeclaringType = counter,
        }, place);
    }

    private Method Giving(Expression value, params Statement[] before)
    {
        return new Method("Give", value.Type, [], default) { Body = HandBuiltModel.Block([.. before, GiveBack(value)]), DeclaringType = counter };
    }

    private Method Returning(Parameter given, LocalVariable passed)
    {
        return new Method("Same", counter, [given], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(GiveBack(Name(passed))), DeclaringType = counter };
    }

    private Property ExtensionSelf()
    {
        var self = new LocalVariable("self", counter);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self };
        return new Property("Mine", counter, default) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block(GiveBack(Name(self))) }, DeclaringBlock = block };
    }

    private static Method Drop()
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        return new Method("Drop", HandBuiltModel.Class("Counter"), [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
    }

    private Method MutualMembers()
    {
        var body = HandBuiltModel.Block();
        var first = new Method("First", counter, [], default) { Body = body, DeclaringType = counter };
        body.Statements = [GiveBack(Call(new ThisExpression(HandBuiltModel.Node(), counter), Giving(Call(new ThisExpression(HandBuiltModel.Node(), counter), first))))];
        return first;
    }

    private Statement[] Nested(params Statement[] body)
    {
        var function = new Method("me", counter, [], default) { Body = HandBuiltModel.Block(body) };
        return [new LocalFunctionStatement(function, []), Set(Read(CallNested(function), count))];
    }

    private Statement[] Nested(LocalVariable result, params Statement[] body)
    {
        var function = new Method("me", counter, [], default) { Body = HandBuiltModel.Block(body) };
        return [new LocalFunctionStatement(function, []), Give(result, CallNested(function)), Set(Read(Name(result), count))];
    }

    private Statement[] Recursive(LocalVariable inner, Statement first, params Statement[] rest)
    {
        var body = HandBuiltModel.Block();
        var function = new Method("me", counter, [], default) { Body = body };
        body.Statements = [first, new LocalDeclarationStatement(inner, CallNested(function)), Set(Read(Name(inner), count)), .. rest];
        return [new LocalFunctionStatement(function, []), new ExpressionStatement(CallNested(function))];
    }

    private Statement[] Captured(LocalVariable local, bool nested, Expression first, Expression second)
    {
        var inner = new Method("held", counter, [], default) { Body = HandBuiltModel.Block(GiveBack(Name(local))) };
        var outer = new Method("current", counter, [], default) { Body = HandBuiltModel.Block(GiveBack(CallNested(inner))) };
        var called = nested ? outer : inner;
        return
        [
            new LocalDeclarationStatement(local, first), new LocalFunctionStatement(inner, []), new LocalFunctionStatement(outer, []),
            new ExpressionStatement(Read(CallNested(called), count)), Give(local, second), Set(Read(CallNested(called), count)),
        ];
    }

    private Statement[] MutualFunctions()
    {
        var body = HandBuiltModel.Block();
        var first = new Method("first", counter, [], default) { Body = body };
        var second = new Method("second", counter, [], default) { Body = HandBuiltModel.Block(GiveBack(CallNested(first))) };
        body.Statements = [GiveBack(CallNested(second))];
        return [new LocalFunctionStatement(first, []), new LocalFunctionStatement(second, []), Set(Read(CallNested(first), count))];
    }

    private static InvocationExpression CallNested(Method function)
    {
        var named = new MethodGroupExpression(HandBuiltModel.Node(), null, function.Name, [function], null);
        return new InvocationExpression(HandBuiltModel.Node(), named, [], function.ReturnType, function, []);
    }

    private static ReturnStatement GiveBack(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private static ReturnStatement Return(Expression place)
    {
        return new ReturnStatement(place, place.Type, isRef: true);
    }

    private static ExpressionStatement Give(LocalVariable local, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Name(local), value, local.Type));
    }

    private ExpressionStatement Make(params Statement[] inside)
    {
        return new ExpressionStatement(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(inside), false, new FunctionType([], integer)));
    }

    private static InvocationExpression CallStatic(Method callee, Expression argument)
    {
        var named = new MethodGroupExpression(HandBuiltModel.Node(), null, callee.Name, [callee], null);
        return new InvocationExpression(HandBuiltModel.Node(), named, [argument], callee.ReturnType, callee, [argument.Type]) { WrittenRef = [callee.ParametersList[0].Modifier.IsRef] };
    }

    private Operator Negation()
    {
        var operand = new Parameter("operand", counter);
        return new Operator(OperatorKind.Minus, integer, [operand], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(Set(Read(Name(new LocalVariable("operand", counter) { Parameter = operand }), count))),
            DeclaringType = counter,
        };
    }

    private ExpressionStatement Hand(Expression value, bool writes)
    {
        return Pass(value, counter, default, given => writes ? Set(Read(given, count)) : new ExpressionStatement(Read(given, count)));
    }

    private ExpressionStatement HandStruct()
    {
        return Pass(Own(spot), point, default, given => Set(Read(given, x)));
    }

    private ExpressionStatement Lend(Expression place, bool? writes)
    {
        var byRef = new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
        return Pass(place, integer, byRef, given => writes switch { true => Set(given), false => new ExpressionStatement(given), null => null });
    }

    private ExpressionStatement Pass(Expression value, IMistType type, ParameterModifier modifier, Func<LocalReferenceExpression, Statement?> use)
    {
        var parameter = new Parameter("given", type, modifier);
        var statement = use(Name(new LocalVariable("given", type) { Parameter = parameter, IsRef = modifier.IsRef }));
        var callee = new Method("Take", integer, [parameter], new MemberModifiers { IsStatic = true })
        {
            Body = statement is null ? null : HandBuiltModel.Block(statement),
            DeclaringType = counter,
        };
        var named = new MethodGroupExpression(HandBuiltModel.Node(), null, callee.Name, [callee], null);
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), named, [value], integer, callee, [type]) { WrittenRef = [modifier.IsRef] });
    }

    private Method Member(string name, MemberType declaring, params Statement[] body)
    {
        return new Method(name, integer, [], default) { Body = HandBuiltModel.Block(body), DeclaringType = declaring };
    }

    private Field Of(Field field)
    {
        counter.FieldsList.Add(field);
        return field;
    }

    private ExpressionStatement Set(Expression target)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer));
    }

    private static FieldReferenceExpression Own(Field field)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), field);
    }

    private static LocalReferenceExpression Name(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private static MemberAccessExpression Read(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static MemberAccessExpression Get(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private static InvocationExpression Call(Expression receiver, Method method)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, []);
    }
}