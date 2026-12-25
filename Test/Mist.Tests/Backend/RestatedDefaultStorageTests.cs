using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RestatedDefaultStorageTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void ADefaultWhoseAsyncAnswerWritesTheStruct_IsRefusedWhereTheAnswerIsQualifiedAndNoStorageIsLent(bool qualified, bool asyncDefault, bool writes)
    {
        var (shape, twice, structure) = AsyncChild(qualified, asyncDefault, writes);
        using var signatures = Entered(shape, structure);

        var declared = new DiagnosticBag();
        TypeEmitter.EmitRestatedDefault(twice, new CSharpWriter(), declared, owner: structure);
        var stored = Refusals(CloneFragments.Call(twice, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", structure)), 40));
        var temporary = Refusals(CloneFragments.Call(twice, CloneFragments.New(structure), 40));

        Assert.Equal(writes && qualified && asyncDefault, declared.ToImmutableArray().Any(each => each.Number == BackendDiagnostics.AsyncLenderUnavailable.Number));
        Assert.Equal(writes && qualified, stored || !declared.ToImmutableArray().IsEmpty);
        Assert.False(temporary);
    }

    [Fact]
    public void AnAsyncQualifiedMemberThatWritesTheStruct_TakesTheReceiversStorageUnderItsHiddenName()
    {
        var (shape, _, structure) = AsyncChild(qualified: true, asyncDefault: true, writes: true);
        using var signatures = Entered(shape, structure);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        var tick = structure.MethodsList.Single(method => ReferenceEquals(method.ImplementedClosing, shape.OfInt));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        MethodEmitter.Emit(tick, emitReadonly: false, writer, diagnostics);
        _ = structure.BaseAbstractTypes.RemoveAll(type => ReferenceEquals(type, shape.OfText));
        var held = new LocalVariable("held", structure);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(new LocalDeclarationStatement(held, CloneFragments.New(structure)),
            new ExpressionStatement(CloneFragments.Call(shape.Contract.MethodsList.Single(), new LocalReferenceExpression(HandBuiltModel.Node(), held), 40))), writer, diagnostics);

        var text = writer.ToString();
        var name = QualifiedCall.HiddenName(tick);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"public int {name}()", text, StringComparison.Ordinal);
        Assert.Contains($"=> Value.{name}(new System.Runtime.CompilerServices.StrongBox<Value>(this));", text, StringComparison.Ordinal);
        Assert.Contains($"Value.{name}(held);", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain", false)]
    [InlineData("qualified", false)]
    [InlineData("mapped", false)]
    [InlineData("mapped", true)]
    public void ADefaultWhoseAsyncAnswerWritesTheStruct_RunsOnStorageTheStructKeeps(string answer, bool asyncDefault)
    {
        var (shape, twice, structure) = AsyncChild(answer == "qualified", asyncDefault, writes: true, plain: answer == "plain");
        using var signatures = Entered(shape, structure);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        var diagnostics = new DiagnosticBag();
        var (body, call) = (new CSharpWriter(), new CSharpWriter());
        var restated = Assert.Single(DefaultMemberDuplication.For(structure, structure.MethodsList), entry => ReferenceEquals(entry.Method, twice));

        using(QualifiedCall.Restating(structure, twice, restated.Path))
        {
            TypeEmitter.EmitRestatedDefault(twice, body, diagnostics, owner: structure);
        }

        var held = new LocalVariable("held", structure);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(new LocalDeclarationStatement(held, CloneFragments.New(structure)),
            new ExpressionStatement(CloneFragments.Call(twice, new LocalReferenceExpression(HandBuiltModel.Node(), held), 40))), call, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"Value.{QualifiedCall.OwnName(structure.MethodsList.Single())}(@this)", body.ToString(), StringComparison.Ordinal);
        Assert.Contains(" Twice(System.Runtime.CompilerServices.StrongBox<Value> @this)", body.ToString(), StringComparison.Ordinal);
        Assert.Contains(" Twice()", body.ToString(), StringComparison.Ordinal);
        Assert.Contains("Value.Twice(held)", call.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("qualified")]
    [InlineData("mapped")]
    public void ACallbackAndASynchronousDefault_WriteOneStorageThatNothingStoresOver(string answer)
    {
        var (shape, twice, structure) = AsyncChild(answer == "qualified", asyncDefault: false, writes: true, plain: answer == "plain");
        var function = new FunctionType([], shape.Integer);
        twice.ParametersList.Add(new Parameter("log", function));
        using var signatures = Entered(shape, structure);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        var diagnostics = new DiagnosticBag();
        var (body, call) = (new CSharpWriter(), new CSharpWriter());
        var held = new LocalVariable("held", structure);
        var written = new MemberAccessExpression(HandBuiltModel.Node(), CloneFragments.Ref(held), "Counter", shape.Integer, member: new FieldResult(structure.FieldsList.Single(), structure, []));
        var log = new LambdaExpression(HandBuiltModel.Node(), [], new AssignmentExpression(HandBuiltModel.Node(), written, HandBuiltModel.Literal(shape.Integer), shape.Integer),
            null, false, function);

        using(QualifiedCall.Restating(structure, twice, []))
        {
            TypeEmitter.EmitRestatedDefault(twice, body, diagnostics, owner: structure);
        }

        BodyEmitter.EmitBlock(HandBuiltModel.Block(new LocalDeclarationStatement(held, CloneFragments.New(structure)),
            new ExpressionStatement(CloneFragments.Call(twice, CloneFragments.Ref(held), 40, log))), call, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.DoesNotContain("this = ", body.ToString(), StringComparison.Ordinal);
        Assert.Contains("Value.Twice(held, () => held.Value.Counter = ", call.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    public void ADefaultThatCompletesAPromotedWriter_IsRefusedWhereTheCallHasNoStorage(bool writes, bool reads, bool refused)
    {
        var (shape, twice, structure) = PromotedChild(writes, reads);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        using var signatures = Entered(shape, structure);
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", structure));

        Assert.Equal(refused, Refusals(CloneFragments.Call(twice, held, 40)));
        Assert.False(Refusals(CloneFragments.Call(twice, CloneFragments.New(structure), 40)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInheritedBodysCallOnThis_LendsItsStorageToTheMemberOfTheTypeThatWroteIt(bool lowerWrites)
    {
        var (shape, _, structure) = AsyncChild(qualified: true, asyncDefault: true, writes: true);
        _ = structure.BaseAbstractTypes.RemoveAll(type => ReferenceEquals(type, shape.OfText));
        var root = structure.MethodsList.Single();
        var slot = shape.Contract.MethodsList.Single();
        var reader = CloneFragments.Method(structure, "Reader", shape.Integer,
            DeclarationFragments.Returning(CloneFragments.Call(slot, new ThisExpression(HandBuiltModel.Node(), structure), 40)), DeclarationFragments.Public with { IsAsync = true });
        var leaf = new StructType("Leaf", "Refusal", null, null, null) { BaseType = structure };
        leaf.BaseAbstractTypes.Add(shape.OfInt);
        leaf.MethodsList.Add(new Method("Pick", shape.Integer, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclaringType = leaf,
            DeclarationNode = HandBuiltModel.Node(60),
            Body = lowerWrites ? root.Body : DeclarationFragments.Returning(HandBuiltModel.Literal(shape.Integer)),
            ImplementedClosing = shape.OfInt,
        });
        using var signatures = Entered(shape, structure, leaf);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        var (writer, diagnostics) = (new CSharpWriter(), new DiagnosticBag());

        MethodEmitter.Emit(reader, emitReadonly: false, writer, diagnostics, leaf);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"Leaf.{QualifiedCall.HiddenName(root)}(@this)", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnInheritedBodysCallOfADefaultOnThis_LendsTheDerivedStructsStorage(bool rivalled, bool bare)
    {
        var (shape, twice, structure) = AsyncChild(qualified: false, asyncDefault: false, writes: true, plain: true);
        twice.ParametersList.Add(new Parameter("by", shape.Integer));
        var reader = CloneFragments.Method(structure, "Reader", shape.Integer,
            DeclarationFragments.Returning(CloneFragments.Call(twice, bare ? null : new ThisExpression(HandBuiltModel.Node(), structure), 40, HandBuiltModel.Literal(shape.Integer, 1L))),
            DeclarationFragments.Public with { IsAsync = true });
        var leaf = new StructType("Leaf", "Refusal", null, null, null) { BaseType = structure };
        if(rivalled)
        {
            leaf.BaseAbstractTypes.Add((AbstractType)twice.DeclaringType!);
            _ = CloneFragments.Method(leaf, "Twice", shape.Integer, twice.Body, parameters: new Parameter("by", shape.Text));
        }

        using var signatures = Entered(shape, structure, leaf);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        var (writer, diagnostics) = (new CSharpWriter(), new DiagnosticBag());

        MethodEmitter.Emit(reader, emitReadonly: false, writer, diagnostics, leaf);

        var restated = Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList), entry => ReferenceEquals(entry.Method, twice) && entry.GeneratedName is not null);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"return Leaf.{restated.GeneratedName}(@this, 1);", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void ADefaultThatRunsAPromotedMemberOfTheType_CompletesItOnce(bool structure, bool mapped, bool group)
    {
        var shape = new QualifiedFixture();
        var slot = CloneFragments.Method(shape.Contract, "Make", shape.Integer, body: null);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        Expression used = group ? new FunctionReferenceExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), child), slot, new FunctionType([], shape.Integer))
            : CloneFragments.Call(slot, receiver: null, 30);
        var twice = CloneFragments.Method(child, "Twice", used.Type, DeclarationFragments.Returning(used));
        ConcreteType owner = structure ? HandBuiltModel.Struct("Value") : HandBuiltModel.Class("Value");
        owner.BaseAbstractTypes.Add(child);
        var own = CloneFragments.Method(owner, mapped ? "Next" : "Make", shape.Integer, DeclarationFragments.Returning(HandBuiltModel.Literal(shape.Integer)));
        if(mapped)
        {
            owner.ConformancesList.Add(new ConformanceDeclaration(owner, shape.OfInt, "Refusal", [new MethodMapping(own, slot, shape.OfInt)], [], HandBuiltModel.Node(70)));
        }

        shape.Fragment.Built.Model.TaskDrops.RecordDrop(own);
        using var promotion = AsyncPromotion.Enter(shape.Fragment.Built.Model);
        var writer = new CSharpWriter();

        using(QualifiedCall.Restating(owner, twice, []))
        {
            TypeEmitter.EmitRestatedDefault(twice, writer, new DiagnosticBag(), owner: owner);
        }

        Assert.Contains(mapped ? "this).Make();" : group ? "((System.Func<Value, System.Func<int>>)(__receiver => () => __receiver.Make().GetAwaiter().GetResult()))(this)"
            : "return Make().GetAwaiter().GetResult();", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal(!mapped, writer.ToString().Contains("GetAwaiter", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sum", true, false, false)]
    [InlineData("sum", false, false, false)]
    [InlineData("sum", false, true, false)]
    [InlineData("compound", true, false, false)]
    [InlineData("absent", true, false, false)]
    [InlineData("own call", true, false, false)]
    [InlineData("bare default", true, false, false)]
    [InlineData("lent local", true, false, false)]
    [InlineData("lent local", false, true, false)]
    [InlineData("indexer", true, false, false)]
    [InlineData("indexer", false, true, false)]
    [InlineData("indexer compound", true, false, false)]
    [InlineData("awaited index", true, false, false)]
    [InlineData("whole", true, false, false)]
    [InlineData("whole", false, true, false)]
    [InlineData("lent field", true, false, true)]
    [InlineData("lent field", false, true, true)]
    public void ADefaultCalledOnAField_KeepsWhatItsMemberWritesAcrossAnAwaitOrIsRefused(string shape, bool plain, bool asyncDefault, bool refused)
    {
        var (built, twice, structure) = AsyncChild(qualified: false, asyncDefault, writes: true, plain, (owner, fixture) => WritesAcrossAnAwait(owner, fixture, shape));
        var integer = built.Integer;
        var member = structure.MethodsList.Single(method => method.Name is "Pick" or "Next");
        var holder = HandBuiltModel.Class("Holder");
        var kept = new Field("kept", structure, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder };
        holder.FieldsList.Add(kept);
        var show = CloneFragments.Method(holder, "Show", integer, DeclarationFragments.Returning(CloneFragments.Call(twice, new FieldReferenceExpression(HandBuiltModel.Node(), kept), 43)));
        built.Fragment.Built.Model.TaskDrops.RecordDrop(structure.MethodsList.Single(method => method.Name == "Slow"));
        using var promotion = AsyncPromotion.Enter(built.Fragment.Built.Model);
        using var signatures = Entered(built, structure, holder);
        var (body, call, diagnostics) = (new CSharpWriter(), new CSharpWriter(), new DiagnosticBag());

        MethodEmitter.Emit(member, emitReadonly: false, body, diagnostics, structure);
        Assert.Empty(diagnostics.ToImmutableArray());
        MethodEmitter.Emit(show, emitReadonly: false, call, diagnostics, holder);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(each => each.Number == BackendDiagnostics.AsyncLenderUnavailable.Number));
        Assert.Equal(!refused, call.ToString().Contains("Value.Twice(new MistAsyncLoan<Value>(() => ref this.kept))", StringComparison.Ordinal));
        Assert.Equal(!refused, body.ToString().Contains("(MistAsyncLoan<Value> @this)", StringComparison.Ordinal));
        Assert.Contains("await ", body.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("@this.Value[@this", body.ToString(), StringComparison.Ordinal);
        Assert.Equal(refused, Regex.IsMatch(body.ToString(), @"@this\.Value((\.(Counter|Spare))? (\+|\?\?)?=|\.\w+\(|\[)[^;]*await "));
    }

    private static Block WritesAcrossAnAwait(StructType owner, QualifiedFixture fixture, string shape)
    {
        var integer = fixture.Integer;
        var spare = new Field("Spare", fixture.Interner.GetOrCreateUnionType([integer, fixture.Fragment.Built.Type("Void")]), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner };
        owner.FieldsList.Add(spare);
        var literal = HandBuiltModel.Literal(integer);
        var counter = new FieldReferenceExpression(HandBuiltModel.Node(), owner.FieldsList[0]);
        var slow = CloneFragments.Method(owner, "Slow", integer, DeclarationFragments.Returning(literal), DeclarationFragments.Public with { IsStatic = true });
        var move = CloneFragments.Method(owner, "Move", integer, DeclarationFragments.Returning(literal));
        move.ParametersList.AddRange([new Parameter("from", integer, shape.StartsWith("lent", StringComparison.Ordinal) ? new ParameterModifier(false, true, default, ByRefDirection.Ref) : default), new Parameter("n", integer)]);
        var awaited = CloneFragments.Call(slow, receiver: null, 41);
        var receiver = new ThisExpression(HandBuiltModel.Node(), owner);
        var next = CloneFragments.Method(owner, "Copied", owner, DeclarationFragments.Returning(receiver), DeclarationFragments.Public with { IsStatic = true });
        next.ParametersList.Add(new Parameter("n", integer));
        var indexer = new Indexer(integer, [new Parameter("i", integer)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = DeclarationFragments.Returning(counter) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        owner.IndexersList.Add(indexer);
        var other = CloneFragments.Method(fixture.Contract, "Other", integer, DeclarationFragments.Returning(literal));
        other.ParametersList.Add(new Parameter("n", integer));
        var spot = new LocalVariable("spot", integer);
        Expression held = shape switch
        {
            "sum" => new AssignmentExpression(HandBuiltModel.Node(), counter, new BinaryExpression(HandBuiltModel.Node(), counter, BinaryOperatorKind.Add, awaited, integer), integer),
            "compound" => new CompoundAssignmentExpression(HandBuiltModel.Node(), counter, BinaryOperatorKind.Add, awaited, integer, null, IncrementForm.None),
            "absent" => new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), spare), awaited, spare.Type, isCoalescing: true),
            "indexer" => new AssignmentExpression(HandBuiltModel.Node(), at(counter), awaited, integer),
            "indexer compound" => new CompoundAssignmentExpression(HandBuiltModel.Node(), at(counter), BinaryOperatorKind.Add, awaited, integer, null, IncrementForm.None),
            "awaited index" => new AssignmentExpression(HandBuiltModel.Node(), counter, at(awaited), integer),
            "whole" => new AssignmentExpression(HandBuiltModel.Node(), receiver, CloneFragments.Call(next, receiver: null, 44, awaited), owner),
            "bare default" => CloneFragments.Call(other, receiver: null, 45, awaited),
            "lent local" => CloneFragments.Call(move, receiver, 42, CloneFragments.Ref(spot), awaited),
            _ => CloneFragments.Call(move, new ThisExpression(HandBuiltModel.Node(), owner), 42, counter, awaited),
        };
        return HandBuiltModel.Block(new LocalDeclarationStatement(spot, literal), new ExpressionStatement(held),
            new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), counter, literal, integer)), CloneFragments.Return(counter));

        IndexExpression at(Expression index)
        {
            return new IndexExpression(HandBuiltModel.Node(), receiver, index, integer) { Indexer = indexer, ParameterType = integer };
        }
    }

    private static bool Refusals(InvocationExpression call)
    {
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitBlock(HandBuiltModel.Block(new ExpressionStatement(call)), new CSharpWriter(), diagnostics);
        return diagnostics.ToImmutableArray().Any(each => each.Number == BackendDiagnostics.AsyncLenderUnavailable.Number);
    }

    internal static IDisposable Entered(QualifiedFixture shape, params ConcreteType[] structures)
    {
        var unit = new CompilationUnit { SourcePath = "default.mist" };
        unit.Types.AddRange(structures);
        var model = shape.Fragment.Built.Model;
        model.AddSelfAssembly("Refusal").CompilationUnits.Add(unit);
        return AsyncReceiverSignatures.Enter(model);
    }

    private static (QualifiedFixture Shape, Method Twice, StructType Structure) PromotedChild(bool writes, bool reads)
    {
        var shape = new QualifiedFixture();
        var slot = CloneFragments.Method(shape.Contract, "Make", shape.Integer, body: null);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        var call = CloneFragments.Call(slot, receiver: null, 30);
        var twice = CloneFragments.Method(child, "Twice", shape.Integer, reads ? DeclarationFragments.Returning(call)
            : HandBuiltModel.Block(new ExpressionStatement(call), CloneFragments.Return(HandBuiltModel.Literal(shape.Integer))));
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.Add(child);
        var field = new Field("Counter", shape.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = structure };
        structure.FieldsList.Add(field);
        structure.ConstructorsList.Add(new Constructor(structure.Name, structure, [], DeclarationFragments.Public) { DeclaringType = structure });
        var literal = HandBuiltModel.Literal(shape.Integer);
        var own = CloneFragments.Method(structure, "Make", shape.Integer, DeclarationFragments.Returning(writes
            ? new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), literal, shape.Integer) : literal));
        shape.Fragment.Built.Model.TaskDrops.RecordDrop(own);
        return (shape, twice, structure);
    }

    private static (QualifiedFixture Shape, Method Twice, StructType Structure) AsyncChild(bool qualified, bool asyncDefault, bool writes, bool plain = false,
        Func<StructType, QualifiedFixture, Block>? body = null)
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Contract.MethodsList.Remove(shape.Slot);
        var slot = CloneFragments.Method(shape.Contract, "Pick", shape.Slot.ReturnType, shape.Slot.Body, DeclarationFragments.Public with { IsAsync = true });
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        var twice = CloneFragments.Method(child, "Twice", shape.Integer, DeclarationFragments.Returning(CloneFragments.Call(slot, receiver: null, 30)),
            DeclarationFragments.Public with { IsAsync = asyncDefault });
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange(plain ? [child] : [child, shape.OfText]);
        var field = new Field("Counter", shape.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = structure };
        structure.FieldsList.Add(field);
        structure.ConstructorsList.Add(new Constructor(structure.Name, structure, [], DeclarationFragments.Public) { DeclaringType = structure });
        var literal = HandBuiltModel.Literal(shape.Integer);
        Expression answer = writes
            ? new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), literal, shape.Integer) : literal;
        var member = new Method(qualified || plain ? "Pick" : "Next", shape.Integer, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclaringType = structure,
            DeclarationNode = HandBuiltModel.Node(50),
            Body = body?.Invoke(structure, shape) ?? DeclarationFragments.Returning(answer),
            ImplementedClosing = qualified ? shape.OfInt : null,
        };
        structure.MethodsList.Add(member);
        if(!qualified && !plain)
        {
            var closed = new Method("Pick", shape.Integer, [], DeclarationFragments.Public) { DeclaringType = shape.Contract };
            structure.ConformancesList.Add(new ConformanceDeclaration(structure, shape.OfInt, "Refusal",
                [new MethodMapping(member, closed, shape.OfInt)], [], HandBuiltModel.Node(70)));
        }

        return (shape, twice, structure);
    }
}