using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    public void ADefaultWhoseAsyncAnswerWritesTheStruct_IsRefusedOnlyWhereTheDefaultIsAsyncAndTheAnswerQualified(bool qualified, bool asyncDefault, bool writes)
    {
        var (shape, twice, structure) = AsyncChild(qualified, asyncDefault, writes);
        using var signatures = Entered(shape, structure);

        var declared = new DiagnosticBag();
        TypeEmitter.EmitRestatedDefault(twice, new CSharpWriter(), declared, owner: structure);
        var stored = Refusals(CloneFragments.Call(twice, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", structure)), 40));
        var temporary = Refusals(CloneFragments.Call(twice, CloneFragments.New(structure), 40));

        Assert.Equal(writes && qualified && asyncDefault, declared.ToImmutableArray().Any(each => each.Number == BackendDiagnostics.AsyncLenderUnavailable.Number));
        Assert.Equal(writes && qualified && asyncDefault, stored || !declared.ToImmutableArray().IsEmpty);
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
        Assert.Equal(!asyncDefault, body.ToString().Contains("this = @this.Value;", StringComparison.Ordinal));
        Assert.Equal(asyncDefault, body.ToString().Contains(" Twice(System.Runtime.CompilerServices.StrongBox<Value> @this)", StringComparison.Ordinal));
        Assert.Contains(asyncDefault ? "Value.Twice(held)" : "held.Twice()", call.ToString(), StringComparison.Ordinal);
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

    private static bool Refusals(InvocationExpression call)
    {
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitBlock(HandBuiltModel.Block(new ExpressionStatement(call)), new CSharpWriter(), diagnostics);
        return diagnostics.ToImmutableArray().Any(each => each.Number == BackendDiagnostics.AsyncLenderUnavailable.Number);
    }

    private static IDisposable Entered(QualifiedFixture shape, params StructType[] structures)
    {
        var unit = new CompilationUnit { SourcePath = "default.mist" };
        unit.Types.AddRange(structures);
        var model = shape.Fragment.Built.Model;
        model.AddSelfAssembly("Refusal").CompilationUnits.Add(unit);
        return AsyncReceiverSignatures.Enter(model);
    }

    private static (QualifiedFixture Shape, Method Twice, StructType Structure) AsyncChild(bool qualified, bool asyncDefault, bool writes, bool plain = false)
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
            Body = DeclarationFragments.Returning(answer),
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