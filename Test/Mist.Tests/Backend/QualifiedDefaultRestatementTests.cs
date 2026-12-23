using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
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
public sealed class QualifiedDefaultRestatementTests
{
    [Theory]
    [InlineData(Accessibility.Public, false, "protected")]
    [InlineData(Accessibility.Internal, false, "private protected")]
    [InlineData(Accessibility.Public, true, "protected")]
    [InlineData(Accessibility.Internal, true, "private protected")]
    public void MappedRelaysRespectTheirSignatureAccessibility(Accessibility access, bool nested, string modifiers)
    {
        var shape = new QualifiedFixture();
        IMistType payload = shape.Fragment.Class("Payload", access: access);
        if(nested)
        {
            var outer = shape.Fragment.Class("Outer");
            _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
            var inner = shape.Fragment.Class("Inner", parent: outer);
            payload = new ConstructedType(inner, [], new ConstructedType(outer, [payload]));
        }

        var source = DeclarationFragments.Method(shape.Concrete, "Read", payload);
        var target = DeclarationFragments.Method(shape.Contract, "Get", payload);
        var storage = new Property("Stored", payload, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            Getter = new PropertyAccessor(),
        };
        var slot = new Property("Item", payload, DeclarationFragments.Public) { Getter = new PropertyAccessor() };
        shape.Concrete.BaseAbstractTypes.Clear();
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.OfInt, "Fixture",
            [new MethodMapping(source, target, shape.OfInt), new PropertyMapping(storage, slot, shape.OfInt)], [], HandBuiltModel.Node()));
        var writer = new CSharpWriter();
        var emitted = false;

        InheritedDefaultBridges.EmitRelays(shape.Concrete, writer, new DiagnosticBag(), ref emitted);

        var prefix = $"{modifiers} {TypeNameEmitter.Emit(payload)} __conformance\u03bb";
        var output = writer.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Collection(output,
            method => Assert.StartsWith(prefix, method, StringComparison.Ordinal),
            property => Assert.StartsWith(prefix, property, StringComparison.Ordinal));
    }

    [Fact]
    public void SeparateDefaultOverloadsCanCallAStructRestatementWithoutBoxing()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);

        var restatements = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal([shape.OfInt.FullyQualifiedName, shape.OfText.FullyQualifiedName],
            restatements.Select(entry => entry.Closing.FullyQualifiedName));
        Assert.All(restatements, entry =>
        {
            Assert.False(entry.Explicit);
            Assert.Null(QualifiedCall.ThroughSelectedDefault(structure, shape.Slot, entry.Closing));
        });
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Struct, true)]
    [InlineData(null, false)]
    public void DefaultsOnlyAConstraintSeparatesAreRestatedUnderGeneratedNames(TypeParameterConstraintKind? constraint, bool restates)
    {
        var fragment = new DeclarationFragments();
        var number = fragment.Built.Type("Int32");
        var structure = fragment.Struct("Value");
        var defaults = new[] { "IA", "IB" }.Select(name =>
        {
            var method = QualifiedFixture.Default(fragment.Abstract(name), "Take", number);
            method.TypeParametersList.Add(new TypeParameter("U", 0, method.Scope, null));
            method.ParametersList.Add(new Parameter("u", method.TypeParametersList[0]));
            structure.BaseAbstractTypes.Add(method.DeclaringType!);
            return method;
        }).ToList();
        if(constraint is { } kind)
        {
            defaults[1].TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(kind));
        }

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal(restates ? defaults : [], restated.Select(entry => entry.Method));
        Assert.All(restated, entry => Assert.Equal(entry.GeneratedName, QualifiedCall.Name(structure, entry.Method, entry.Closing)));
        Assert.All(restated, entry => Assert.NotNull(entry.GeneratedName));
        Assert.All(restated, entry => Assert.True(entry.AnswersClosing));
        Assert.All(restated, entry => Assert.Null(QualifiedCall.ThroughSelectedDefault(structure, entry.Method, entry.Closing)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATiedDefaultCalledOnThisByOneAConstraintSeparates_IsReachedOnTheStructWithoutBoxing(bool grouped)
    {
        var (_, structure, add, note, unused) = Separated((shape, note) => grouped
            ? new FunctionReferenceExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), note.DeclaringType!), note, new FunctionType([], shape.Integer))
            : CloneFragments.Call(note, receiver: null, 30));

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        var copy = Assert.Single(restated, entry => ReferenceEquals(entry.Method, note));
        Assert.NotNull(copy.GeneratedName);
        Assert.False(copy.AnswersClosing);
        Assert.DoesNotContain(restated, entry => ReferenceEquals(entry.Method, unused));
        using var restating = QualifiedCall.Restating(structure, add, []);
        Assert.Equal(copy.GeneratedName, QualifiedCall.Name(structure, note));
        Assert.Null(QualifiedCall.Through(structure, note));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ATiedDefaultCalledOnThisByARestatedOne_RunsOnTheStructUnlessItHandsOutItsReceiver(bool shares, bool rival)
    {
        var shape = new QualifiedFixture();
        var (first, second) = (shape.Fragment.Abstract("IFirst"), shape.Fragment.Abstract("ISecond"));
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([first, second]);
        first.Assembly = new MistAssembly("Refusal", MistAssemblyKind.Self);
        var held = DeclarationFragments.Method(first, "Held", shape.Integer);
        if(rival)
        {
            var wide = new HandBuiltModel().Type("Int64");
            held.ParametersList.Add(new Parameter("value", wide));
            _ = CloneFragments.Method(structure, "Held", shape.Integer, HandBuiltModel.Block(), null, new Parameter("value", wide));
            _ = CloneFragments.Method(structure, "Held", shape.Integer, HandBuiltModel.Block(), null, new Parameter("value", shape.Integer));
        }

        Expression answer = shares ? new ThisExpression(HandBuiltModel.Node(), first)
            : CloneFragments.Call(held, receiver: null, 40, rival ? [HandBuiltModel.Literal(shape.Integer, 1L)] : []);
        var note = CloneFragments.Method(first, "Note", answer.Type, DeclarationFragments.Returning(answer));
        _ = CloneFragments.Method(second, "Note", answer.Type, DeclarationFragments.Returning(answer));
        var add = CloneFragments.Method(first, "Add", answer.Type, DeclarationFragments.Returning(CloneFragments.Call(note, receiver: null, 30)));

        var copy = DefaultMemberDuplication.For(structure, structure.MethodsList).Find(entry => ReferenceEquals(entry.Method, note));

        Assert.Equal(shares, copy is null);
        Assert.Equal(!shares, copy is { AnswersClosing: true });
        Assert.Equal(rival, copy?.SelfName is not null);
        using var restating = QualifiedCall.Restating(structure, add, []);
        Assert.Equal(copy?.GeneratedName, QualifiedCall.Name(structure, note));
        Assert.Same(shares ? first : null, QualifiedCall.Through(structure, note));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultAConstraintSeparates_IsNotCopiedWhereATiedDefaultItCallsNeedsTheReceiversStorage(bool writes)
    {
        var (shape, structure, add, note, _) = Separated((_, note) => CloneFragments.Call(note, receiver: null, 30), asyncNote: true, writes);
        using var signatures = Entered(shape, structure);

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.All(restated.FindAll(entry => ReferenceEquals(entry.Method, add)), entry =>
        {
            Assert.Equal(writes, entry.NeedsAsyncStorage);
            Assert.Equal(writes, entry.GeneratedName is null);
            Assert.Equal(!writes, entry.AnswersClosing);
        });
        Assert.Equal(!writes, restated.Exists(entry => ReferenceEquals(entry.Method, note)));
    }

    [Fact]
    public void SplitStructOverloadsUseTheirSelectedBodiesWithoutBoxing()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        var qualified = QualifiedFixture.Qualified(structure, shape.OfInt, "Pick", shape.Integer);
        qualified.ParametersList.Add(new Parameter("value", shape.Integer));

        var restated = Assert.Single(DefaultMemberDuplication.For(structure, structure.MethodsList));
        Assert.Same(shape.OfText, restated.Closing);
        Assert.NotNull(restated.GeneratedName);
        Assert.False(restated.Explicit);
        Assert.Equal(QualifiedCall.HiddenName(qualified), QualifiedCall.Name(structure, shape.Slot, shape.OfInt));
        Assert.Null(QualifiedCall.ThroughSelectedDefault(structure, shape.Slot, shape.OfInt));
        Assert.Equal(restated.GeneratedName, QualifiedCall.Name(structure, shape.Slot, shape.OfText));
        Assert.Null(QualifiedCall.ThroughSelectedDefault(structure, shape.Slot, shape.OfText));

        using var closing = QualifiedCall.Restating(structure, restated.Method, restated.Path);
        Assert.Equal(restated.GeneratedName, QualifiedCall.Name(structure, shape.Slot));
        Assert.Null(QualifiedCall.Through(structure, shape.Slot));
    }

    [Fact]
    public void ADefaultRestatedAtAClosingListedAgain_CallsTheStructsOwnMemberThere()
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        var root = new StructType("Root", "Refusal", null, null, null);
        root.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        _ = QualifiedFixture.Qualified(root, shape.OfInt, "Pick", shape.Integer);
        var text = QualifiedFixture.Qualified(root, shape.OfText, "Pick", shape.Text);
        var again = new StructType("Again", "Refusal", null, null, null) { BaseType = root };
        again.BaseAbstractTypes.Add(shape.OfInt);
        _ = DeclarationFragments.Method(again, "Pick", shape.Integer);

        var called = DefaultMemberDuplication.For(again, again.MethodsList).ToDictionary(entry => entry.Closing.FullyQualifiedName, entry =>
        {
            using var restating = QualifiedCall.Restating(again, entry.Method, entry.Path);
            return QualifiedCall.Name(again, shape.Slot);
        });

        Assert.Equal(2, called.Count);
        Assert.Null(called[shape.OfInt.FullyQualifiedName]);
        Assert.Equal(QualifiedCall.HiddenName(text), called[shape.OfText.FullyQualifiedName]);
    }

    [Fact]
    public void ADefaultRestatedOnAClassThatListsTheClosingAgain_CallsThatClassesOwnMember()
    {
        var shape = new QualifiedFixture();
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var again = shape.Fragment.Class("Again");
        again.BaseType = shape.Concrete;
        again.BaseAbstractTypes.Add(shape.OfInt);
        var own = DeclarationFragments.Method(again, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(again, shape.Fragment.Abstract("IOther"), "Pick", shape.Integer);

        var restated = Assert.Single(DefaultMemberDuplication.For(again, again.MethodsList));

        Assert.Same(twice, restated.Method);
        using var restating = QualifiedCall.Restating(again, twice, restated.Path);
        Assert.Null(QualifiedCall.Name(again, shape.Slot));
        using var names = OverloadNames.Enter([again.MethodsList]);
        Assert.NotNull(OverloadNames.Of(own));
        Assert.Equal(OverloadNames.Of(own), QualifiedCall.Name(again, shape.Slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultRestatedAtAClosingAPlainMemberFills_CallsItAndNotAnotherClosingsQualifiedMember(bool structure)
    {
        var shape = new QualifiedFixture();
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        var shout = QualifiedFixture.Default(child, "Shout", shape.Integer);
        ConcreteType solo = structure ? new StructType("Solo", "Refusal", null, null, null) : shape.Fragment.Class("Solo");
        solo.BaseAbstractTypes.AddRange([child, shape.OfText]);
        _ = QualifiedFixture.Qualified(solo, shape.OfText, "Pick", shape.Text);
        var plain = DeclarationFragments.Method(solo, "Pick", shape.Integer);
        using var names = OverloadNames.Enter([solo.MethodsList]);
        using var restating = QualifiedCall.Restating(solo, shout, []);

        Assert.NotNull(OverloadNames.Of(plain));
        Assert.Equal(OverloadNames.Of(plain), QualifiedCall.Name(solo, shape.Slot));
        Assert.Null(QualifiedCall.Through(solo, shape.Slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GeneratedHelpersDoNotClaimDeclaredStructMemberNames(bool field)
    {
        const string occupied = "__mistDefault0";
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        _ = DeclarationFragments.Method(shape.Contract, "Other", shape.Integer);
        _ = QualifiedFixture.Qualified(structure, shape.OfInt, "Other", shape.Integer);
        _ = QualifiedFixture.Qualified(structure, shape.OfText, "Other", shape.Integer);
        if(field)
        {
            structure.FieldsList.Add(new Field(occupied, shape.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public));
        }
        else
        {
            _ = DeclarationFragments.Method(structure, occupied, shape.Integer, shape.Integer);
        }

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal(2, restated.Count);
        Assert.Equal(2, restated.Select(entry => entry.GeneratedName).Distinct().Count());
        Assert.All(restated, entry =>
        {
            Assert.NotNull(entry.GeneratedName);
            Assert.NotEqual(occupied, entry.GeneratedName);
            Assert.Equal(entry.GeneratedName, QualifiedCall.Name(structure, shape.Slot, entry.Closing));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASelectedSplitAsyncDefaultRefusesMissingConcreteStorageOnlyAtUse(bool writes)
    {
        var shape = new QualifiedFixture();
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        var touch = DeclarationFragments.Method(shape.Contract, "Touch", shape.Integer);
        _ = DeclarationFragments.Method(shape.Contract, "Other", shape.Integer);
        _ = QualifiedFixture.Qualified(structure, shape.OfInt, "Other", shape.Integer);
        _ = QualifiedFixture.Qualified(structure, shape.OfText, "Other", shape.Integer);
        var field = new Field("Counter", shape.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public);
        structure.FieldsList.Add(field);
        var literal = HandBuiltModel.Literal(shape.Integer);
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        Expression answer = writes ? new AssignmentExpression(HandBuiltModel.Node(), target, literal, shape.Integer) : literal;
        _ = CloneFragments.Method(structure, "Touch", shape.Integer, DeclarationFragments.Returning(answer));
        var read = CloneFragments.Method(shape.Contract, "Read", shape.Integer,
            DeclarationFragments.Returning(CloneFragments.Call(touch, receiver: null, 30)),
            DeclarationFragments.Public with { IsAsync = true }, new Parameter("value", shape.Slot.ReturnType));

        var unit = new CompilationUnit { SourcePath = "default.mist" };
        unit.Types.Add(structure);
        var model = shape.Fragment.Built.Model;
        model.AddSelfAssembly("Refusal").CompilationUnits.Add(unit);
        using var signatures = AsyncReceiverSignatures.Enter(model);

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, read));

        Assert.Equal(2, restated.Count);
        Assert.All(restated, entry => Assert.Equal(writes, entry.NeedsAsyncStorage));
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics, HandBuiltModel.Node());
        Assert.Same(writes ? shape.OfInt : null, QualifiedCall.ThroughSelectedDefault(structure, read, shape.OfInt));
        Assert.Equal(writes ? 1 : 0, diagnostics.ToImmutableArray().Length);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void ADefaultWhoseAsyncAnswerWritesTheStruct_IsRefusedOnlyWhereTheAnswerIsQualified(bool qualified, bool asyncDefault, bool writes)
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

    [Fact]
    public void AGeneratedStructDefaultHonorsItsClosedSignatureAccessibility()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var payload = shape.Fragment.Class("Payload", access: Accessibility.Internal);
        var closing = new ConstructedType(shape.Contract, [payload]);
        using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing));
        var writer = new CSharpWriter();
        var type = TypeNameEmitter.Emit(payload);

        TypeEmitter.EmitRestatedDefault(shape.Slot, writer, new DiagnosticBag(), generatedName: "__default");

        Assert.StartsWith($"internal {type} __default({type} value)", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbstractQualifiedAtOneOfTwoClosings_HasNoDefaultRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Empty(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));
    }

    [Fact]
    public void AClosingAWithBlockEstablishes_CountsTowardTwo()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.OfText, "Restatement", [], [], HandBuiltModel.Node(70)));

        Assert.Empty(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));
    }

    [Fact]
    public void AnAbstractQualifiedAtItsOnlyClosing_HasItsOtherDefaultsRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        var restated = Assert.Single(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));

        Assert.Same(twice, restated.Method);
    }

    [Fact]
    public void ADerivedClassRelistingAClosingItsBaseQualified_HasThatSlotsDefaultNotRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var twice = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;
        derived.BaseAbstractTypes.Add(shape.OfInt);

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.Same(twice, restated.Method);
    }

    [Fact]
    public void ADerivedClassRelistingAClosingNoBaseQualifies_HasTheDefaultRestated()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;
        derived.BaseAbstractTypes.Add(shape.OfInt);

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.Same(shape.Slot, restated.Method);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnfilledDefaultDoesNotHideTheInheritedFillerOfAnotherSlot(bool distinctAbstract)
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Integer));
        if(distinctAbstract)
        {
            _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
            var other = shape.Fragment.Abstract("IOther");
            QualifiedFixture.Default(other, "Pick", shape.Text).ParametersList.Add(new Parameter("value", shape.Integer));
            shape.Concrete.BaseAbstractTypes.Add(other);
        }

        var parent = shape.Fragment.Class("Parent");
        var argument = DeclarationFragments.Parameter(parent, parent.Scope, "U");
        _ = DeclarationFragments.Method(parent, "Pick", argument, argument);
        var middle = shape.Fragment.Class("Middle");
        middle.BaseType = new ConstructedType(parent, [shape.Integer]);
        shape.Concrete.BaseType = middle;

        Assert.Empty(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));
    }

    [Fact]
    public void AnInheritedOverloadDoesNotSuppressADefaultWithDifferentParameters()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var parent = shape.Fragment.Class("Parent");
        _ = DeclarationFragments.Method(parent, "Pick", shape.Integer, shape.Integer);
        shape.Concrete.BaseType = parent;

        var restated = Assert.Single(DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList));

        Assert.False(restated.Explicit);
        Assert.Same(shape.OfText, restated.Closing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIntermediateRestatementDoesNotHideTheSelectedFiller(bool constrained)
    {
        var shape = new QualifiedFixture(withDefault: true);
        var parent = shape.Fragment.Class("Parent");
        var parameter = DeclarationFragments.Parameter(parent, parent.Scope, "U");
        var filler = DeclarationFragments.Method(parent, "Pick", parameter);
        var closedParent = new ConstructedType(parent, [shape.Integer]);
        var middle = shape.Fragment.Class("Middle");
        middle.BaseType = closedParent;
        middle.BaseAbstractTypes.Add(shape.OfText);
        shape.Concrete.BaseType = middle;
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var constrainedType = new TypeParameter("TValue", 0, shape.Concrete.Scope, shape.Concrete);
        constrainedType.ConstraintsList.Add(new TypeConstraint(shape.Concrete));

        Assert.Null(HiddenBaseCall.ReceiverType(middle, filler));
        Assert.Equal(TypeNameEmitter.Emit(closedParent),
            TypeNameEmitter.Emit(HiddenBaseCall.ReceiverType(constrained ? constrainedType : shape.Concrete, filler)!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInheritedMemberSuppressesTheDefaultOnlyWhenItsClosedSignatureMatches(bool matches)
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var baseType = shape.Fragment.Class("Parent");
        var parameter = DeclarationFragments.Parameter(baseType, baseType.Scope, "U");
        _ = DeclarationFragments.Method(baseType, "Pick", parameter);
        var middle = shape.Fragment.Class("Middle");
        middle.BaseType = new ConstructedType(baseType, [matches ? shape.Integer : shape.Text]);
        shape.Concrete.BaseType = middle;

        var restated = DefaultMemberDuplication.For(shape.Concrete, shape.Concrete.MethodsList);

        Assert.Equal(matches ? 0 : 1, restated.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInheritedDefaultClosingIsReimplementedOnlyForAMatchingMember(bool matches)
    {
        var shape = new QualifiedFixture(withDefault: true);
        var parent = shape.Fragment.Abstract("IParent");
        parent.BaseAbstractTypes.Add(shape.OfInt);
        var first = shape.Fragment.Class("First");
        first.BaseAbstractTypes.Add(parent);
        var middle = shape.Fragment.Class("Middle");
        middle.BaseType = first;
        _ = DeclarationFragments.Method(middle, "Pick", matches ? shape.Integer : shape.Text);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = middle;
        derived.BaseAbstractTypes.Add(shape.OfText);

        var reimplemented = InheritedDefaultConformances.ReimplementedBy(middle).ToList();

        Assert.Equal(matches ? [shape.OfInt.FullyQualifiedName] : [], reimplemented.Select(closing => closing.FullyQualifiedName));
        Assert.Empty(InheritedDefaultConformances.ReimplementedBy(derived));
    }

    [Fact]
    public void ANewMemberReimplementsOnlyTheInheritedClosingWhereTheDefaultStillAnswers()
    {
        var shape = new QualifiedFixture(withDefault: true);
        var other = shape.Fragment.Abstract("IOther");
        _ = QualifiedFixture.Default(other, "Pick", shape.Integer);
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        shape.Concrete.BaseAbstractTypes.Add(other);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = shape.Concrete;
        _ = DeclarationFragments.Method(derived, "Pick", shape.Integer);

        Assert.Same(other, Assert.Single(InheritedDefaultConformances.ReimplementedBy(derived)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReimplementingADefaultPreservesOtherExplicitAnswers(bool qualified)
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = DeclarationFragments.Method(shape.Contract, "Measure", shape.Integer);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = shape.Concrete;
        _ = DeclarationFragments.Method(derived, "Pick", shape.Integer);
        _ = DeclarationFragments.Method(derived, "Measure", shape.Integer);
        Method? answer = null;
        if(qualified)
        {
            answer = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Measure", shape.Integer);
        }
        else
        {
            var source = DeclarationFragments.Method(shape.Concrete, "Read", shape.Integer);
            var slot = shape.Contract.MethodsList.Single(method => method.Name == "Measure");
            shape.Concrete.BaseAbstractTypes.Clear();
            shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.OfInt, "Fixture",
                [new MethodMapping(source, slot, shape.OfInt)], [], HandBuiltModel.Node()));
        }

        var writer = new CSharpWriter();
        var emitted = false;
        var reimplemented = InheritedDefaultConformances.ReimplementedBy(derived).ToList();
        InheritedDefaultBridges.EmitInherited(derived, reimplemented, writer, new DiagnosticBag(), ref emitted);

        var output = writer.ToString();
        if(answer is not null)
        {
            Assert.Contains($".Measure() => this.{QualifiedCall.HiddenName(answer)}();", output, StringComparison.Ordinal);
        }
        else
        {
            var relayWriter = new CSharpWriter();
            var relayEmitted = false;
            InheritedDefaultBridges.EmitRelays(shape.Concrete, relayWriter, new DiagnosticBag(), ref relayEmitted);
            var relay = Regex.Match(relayWriter.ToString(), @"\b(__conformance\u03bb[a-f0-9]+_0_0)\(").Groups[1].Value;

            Assert.NotEmpty(relay);
            Assert.Contains($".Measure() => this.{relay}();", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ANewClosingKeepsItsDefaultWhenACompetingDefaultWasRestatedOnTheBase()
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = shape.Concrete;
        derived.BaseAbstractTypes.Add(shape.OfText);

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.True(restated.Explicit);
        Assert.Equal(shape.OfText.FullyQualifiedName, restated.Closing.FullyQualifiedName);
        Assert.Same(name, restated.Method);
    }

    [Fact]
    public void AWithClosingKeepsItsUnmappedDefaultAndItsMappedAnswer()
    {
        var shape = new QualifiedFixture(withDefault: true);
        var name = QualifiedFixture.Default(shape.Contract, "Name", shape.Text);
        var marker = QualifiedFixture.Default(shape.Contract, "Marker", shape.Integer);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = shape.Concrete;
        var source = DeclarationFragments.Method(derived, "Read", shape.Integer);
        derived.ConformancesList.Add(new ConformanceDeclaration(derived, shape.OfText, "Fixture",
            [new MethodMapping(source, marker, shape.OfText)], [], HandBuiltModel.Node()));

        var restated = Assert.Single(DefaultMemberDuplication.For(derived, derived.MethodsList));

        Assert.True(restated.Explicit);
        Assert.Same(shape.OfText, restated.Closing);
        Assert.Same(name, restated.Method);
    }

    [Fact]
    public void ARestatedDefaultsCallOfASplitSlot_RunsTheQualifiedMemberAtTheClosingItReaches()
    {
        var (shape, shout) = Child();
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);

        Assert.Null(QualifiedCall.Name(shape.Concrete, shape.Slot));

        using(QualifiedCall.Restating(shape.Concrete, shout, []))
        {
            Assert.Equal(QualifiedCall.HiddenName(qualified), QualifiedCall.Name(shape.Concrete, shape.Slot));
            Assert.Null(QualifiedCall.Through(shape.Concrete, shape.Slot));
        }
    }

    [Fact]
    public void ARestatedDefaultsCallOfASplitSlot_GoesThroughTheClosingItReachesWhereTheDefaultAnswers()
    {
        var (shape, shout) = Child();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Text);

        using(QualifiedCall.Restating(shape.Concrete, shout, []))
        {
            Assert.Null(QualifiedCall.Name(shape.Concrete, shape.Slot));
            Assert.Same(shape.OfInt, QualifiedCall.Through(shape.Concrete, shape.Slot));
        }

        Assert.Null(QualifiedCall.Through(shape.Concrete, shape.Slot));
    }

    [Fact]
    public void AClassDefaultCallsAnotherDefaultThroughItsClosing()
    {
        var (shape, shout) = Child();
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);

        using(QualifiedCall.Restating(shape.Concrete, shout, []))
        {
            Assert.Same(shape.OfInt, QualifiedCall.Through(shape.Concrete, shape.Slot));
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void AStructsRestatedDefaultCallsTheMappedMembersRelay(bool twoClosings, bool qualified)
    {
        var (shape, shout, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings);
        if(qualified)
        {
            _ = QualifiedFixture.Qualified(owner, shape.OfText, "Pick", shape.Text);
        }

        var relay = Relay(owner);

        using(QualifiedCall.Restating(owner, shout, []))
        {
            var group = new FunctionReferenceExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), shout.DeclaringType!),
                shape.Slot, new FunctionType([], shape.Integer));

            Assert.Equal(relay.Name, QualifiedCall.Name(owner, shape.Slot));
            Assert.Null(QualifiedCall.Through(owner, shape.Slot));
            Assert.Equal(relay.Name, BodyEmitter.FunctionName(group));
        }
    }

    [Fact]
    public void AClassesRestatedDefaultReachesTheMappedMemberThroughTheClosingASubclassCanAnswerAgain()
    {
        var (shape, shout, owner) = MappedChild(new ClassType("Holder", "Refusal", null, null, null), twoClosings: true);

        using(QualifiedCall.Restating(owner, shout, []))
        {
            Assert.Null(QualifiedCall.Name(owner, shape.Slot));
            Assert.Same(shape.OfInt, QualifiedCall.Through(owner, shape.Slot));
        }
    }

    [Fact]
    public void TheRelayOfAMappedMemberTakesTheSlotsParametersWhateverOverloadsTheMemberHas()
    {
        var (shape, shout, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings: true);
        var mapping = (MethodMapping)owner.ConformancesList[0].Mappings[0];
        foreach(var method in new[] { shape.Slot, mapping.Target, mapping.Source })
        {
            method.ParametersList.Add(new Parameter("value", shape.Text));
        }

        _ = DeclarationFragments.Method(owner, "Next", shape.Integer, shape.Integer);
        var relay = Relay(owner);

        Assert.EndsWith($"({TypeNameEmitter.Emit(shape.Text)} value) => this.Next(value);", relay.Declaration, StringComparison.Ordinal);
        using(QualifiedCall.Restating(owner, shout, []))
        {
            Assert.Equal(relay.Name, QualifiedCall.Name(owner, shape.Slot));
        }
    }

    [Fact]
    public void ClosingsOneCSharpTypeSpellsEachHaveTheirOwnRelay()
    {
        var (shape, _, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings: false);
        var refined = shape.Interner.GetOrCreateConstructedType(shape.Contract, [HandBuiltModel.Refined(shape.Integer, "Small")]);
        var other = shape.Fragment.Abstract("IOther");
        other.BaseAbstractTypes.Add(refined);
        owner.BaseAbstractTypes.Add(other);
        var mapping = (MethodMapping)owner.ConformancesList[0].Mappings[0];
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, refined, "Restatement",
            [new MethodMapping(DeclarationFragments.Method(owner, "Prev", shape.Integer), mapping.Target, refined)], [], HandBuiltModel.Node(90)));
        var writer = new CSharpWriter();
        var emitted = false;

        InheritedDefaultBridges.EmitRelays(owner, writer, new DiagnosticBag(), ref emitted);

        Assert.Equal(TypeNameEmitter.Emit(shape.OfInt), TypeNameEmitter.Emit(refined));
        Assert.Contains("this.Next();", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("this.Prev();", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AGroupWrittenAsALambdaReachesTheRelayOnTheStructItIsRestatedOn()
    {
        var (shape, shout, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings: true);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), shout.DeclaringType!),
            shape.Slot, new FunctionType([], shape.Integer));

        using(QualifiedCall.Restating(owner, shout, []))
        {
            var lambda = RespelledGroups.Lambda(group, "this", new DiagnosticBag());

            Assert.Contains($"Func<{TypeNameEmitter.Emit(owner)}, ", lambda, StringComparison.Ordinal);
            Assert.Contains($"{Relay(owner).Name}()", lambda, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ALocalOfTheMappedMembersNameDoesNotCaptureTheCall()
    {
        var (shape, shout, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings: true);
        var local = new LocalVariable("Next", shape.Integer);

        var output = Restated(owner, shout, new LocalDeclarationStatement(local, HandBuiltModel.Literal(shape.Integer)),
            CloneFragments.Return(CloneFragments.Call(shape.Slot, receiver: null, 40)));

        Assert.Contains($"return {Relay(owner).Name}();", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocalOfTheMappedPropertysNameDoesNotCaptureTheRead(bool structure)
    {
        ConcreteType receiver = structure ? new StructType("Value", "Refusal", null, null, null) : new ClassType("Holder", "Refusal", null, null, null);
        var (shape, shout, owner) = MappedChild(receiver, twoClosings: true);
        var slot = new Property("Item", shape.Integer, DeclarationFragments.Public) { DeclaringType = shape.Contract, Getter = new PropertyAccessor() };
        shape.Contract.PropertiesList.Add(slot);
        var mapped = new Property("Other", shape.Integer, DeclarationFragments.Public) { DeclaringType = owner, Getter = new PropertyAccessor() };
        owner.PropertiesList.Add(mapped);
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, shape.OfInt, "Restatement",
            [new PropertyMapping(mapped, slot, shape.OfInt)], [], HandBuiltModel.Node(80)));
        _ = QualifiedFixture.Qualified(owner, shape.OfText, "Pick", shape.Text);
        var local = new LocalVariable("Other", shape.Integer);

        var output = Restated(owner, shout, new LocalDeclarationStatement(local, HandBuiltModel.Literal(shape.Integer)),
            CloneFragments.Return(new PropertyReferenceExpression(HandBuiltModel.Node(), slot)));

        Assert.Contains("return this.Other;", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AMappedMemberWithoutTheSlotsHiddenArgumentsIsReachedByARelayThatTakesThem()
    {
        var (shape, shout, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings: true);
        var constrained = new TypeParameter("U", 0, shape.Contract.Scope, null);
        constrained.ConstraintsList.Add(new ConstructorConstraint([shape.Integer]));
        shape.Slot.TypeParametersList.Add(constrained);
        var mapping = (MethodMapping)owner.ConformancesList[0].Mappings[0];
        mapping.Target.TypeParametersList.Add(constrained);
        mapping.Source.TypeParametersList.Add(new TypeParameter("U", 0, shape.Contract.Scope, null));
        var relay = Relay(owner);

        Assert.DoesNotContain("<U>()", relay.Declaration.Split("=>")[0], StringComparison.Ordinal);
        Assert.EndsWith("this.Next<U>();", relay.Declaration, StringComparison.Ordinal);
        using(QualifiedCall.Restating(owner, shout, []))
        {
            Assert.Equal(relay.Name, QualifiedCall.Name(owner, shape.Slot));
            Assert.Null(QualifiedCall.Through(owner, shape.Slot));
        }
    }

    [Fact]
    public void AStructsPlainMemberKeepsAnsweringARestatedDefaultAtItsOnlyClosing()
    {
        var (shape, shout, owner) = MappedChild(new StructType("Value", "Refusal", null, null, null), twoClosings: false);
        _ = DeclarationFragments.Method(owner, "Pick", shape.Integer);

        using(QualifiedCall.Restating(owner, shout, []))
        {
            Assert.Null(QualifiedCall.Name(owner, shape.Slot));
            Assert.Null(QualifiedCall.Through(owner, shape.Slot));
        }
    }

    private static (QualifiedFixture Shape, StructType Structure, Method Add, Method Note, Method Unused) Separated(
        Func<QualifiedFixture, Method, Expression> body, bool asyncNote = false, bool writes = false)
    {
        var shape = new QualifiedFixture();
        var structure = new StructType("Value", "Refusal", null, null, null);
        var field = new Field("Counter", shape.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = structure };
        structure.FieldsList.Add(field);
        var literal = HandBuiltModel.Literal(shape.Integer);
        Expression answer = writes
            ? new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), literal, shape.Integer) : literal;
        var defaults = new[] { TypeParameterConstraintKind.Struct, TypeParameterConstraintKind.Class }.Select(kind =>
        {
            var owner = shape.Fragment.Abstract($"I{kind}");
            structure.BaseAbstractTypes.Add(owner);
            var note = CloneFragments.Method(owner, "Note", shape.Integer, DeclarationFragments.Returning(answer),
                DeclarationFragments.Public with { IsAsync = asyncNote });
            var unused = QualifiedFixture.Default(owner, "Unused", shape.Integer);
            var add = CloneFragments.Method(owner, "Add", shape.Integer, HandBuiltModel.Block(new ExpressionStatement(body(shape, note))));
            var parameter = new TypeParameter("U", 0, new MethodScope(owner.Scope), null);
            parameter.ConstraintsList.Add(new KeywordConstraint(kind));
            add.TypeParametersList.Add(parameter);
            add.ParametersList.Add(new Parameter("u", parameter));
            return (add, note, unused);
        }).ToList();
        return (shape, structure, defaults[0].add, defaults[0].note, defaults[0].unused);
    }

    private static (string Name, string Declaration) Relay(ConcreteType owner)
    {
        var writer = new CSharpWriter();
        var emitted = false;
        InheritedDefaultBridges.EmitRelays(owner, writer, new DiagnosticBag(), ref emitted);
        var declaration = writer.ToString().Trim();
        return (Regex.Match(declaration, @"^private \S+ (__conformance\u03bb\w+)[<(]").Groups[1].Value, declaration);
    }

    private static string Restated(ConcreteType owner, Method inherited, params Statement[] body)
    {
        var method = new Method(inherited.Name, inherited.ReturnType, [], DeclarationFragments.Public)
        {
            DeclarationNode = inherited.DeclarationNode,
            DeclaringType = inherited.DeclaringType,
            Scope = inherited.Scope,
            Body = HandBuiltModel.Block(body),
        };
        var writer = new CSharpWriter();
        using var restating = QualifiedCall.Restating(owner, method, []);
        TypeEmitter.EmitRestatedDefault(method, writer, new DiagnosticBag(), owner: owner);
        return writer.ToString();
    }

    private static bool Refusals(InvocationExpression call)
    {
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitBlock(HandBuiltModel.Block(new ExpressionStatement(call)), new CSharpWriter(), diagnostics);
        return diagnostics.ToImmutableArray().Any(each => each.Number == BackendDiagnostics.AsyncLenderUnavailable.Number);
    }

    private static IDisposable Entered(QualifiedFixture shape, StructType structure)
    {
        var unit = new CompilationUnit { SourcePath = "default.mist" };
        unit.Types.Add(structure);
        var model = shape.Fragment.Built.Model;
        model.AddSelfAssembly("Refusal").CompilationUnits.Add(unit);
        return AsyncReceiverSignatures.Enter(model);
    }

    private static (QualifiedFixture Shape, Method Twice, StructType Structure) AsyncChild(bool qualified, bool asyncDefault, bool writes)
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Contract.MethodsList.Remove(shape.Slot);
        var slot = CloneFragments.Method(shape.Contract, "Pick", shape.Slot.ReturnType, shape.Slot.Body, DeclarationFragments.Public with { IsAsync = true });
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        var twice = CloneFragments.Method(child, "Twice", shape.Integer, DeclarationFragments.Returning(CloneFragments.Call(slot, receiver: null, 30)),
            DeclarationFragments.Public with { IsAsync = asyncDefault });
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([child, shape.OfText]);
        var field = new Field("Counter", shape.Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = structure };
        structure.FieldsList.Add(field);
        structure.ConstructorsList.Add(new Constructor(structure.Name, structure, [], DeclarationFragments.Public) { DeclaringType = structure });
        var literal = HandBuiltModel.Literal(shape.Integer);
        Expression answer = writes
            ? new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), literal, shape.Integer) : literal;
        var member = new Method(qualified ? "Pick" : "Next", shape.Integer, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclaringType = structure,
            DeclarationNode = HandBuiltModel.Node(50),
            Body = DeclarationFragments.Returning(answer),
            ImplementedClosing = qualified ? shape.OfInt : null,
        };
        structure.MethodsList.Add(member);
        if(!qualified)
        {
            var closed = new Method("Pick", shape.Integer, [], DeclarationFragments.Public) { DeclaringType = shape.Contract };
            structure.ConformancesList.Add(new ConformanceDeclaration(structure, shape.OfInt, "Refusal",
                [new MethodMapping(member, closed, shape.OfInt)], [], HandBuiltModel.Node(70)));
        }

        return (shape, twice, structure);
    }

    private static (QualifiedFixture Shape, Method Shout, ConcreteType Owner) MappedChild(ConcreteType owner, bool twoClosings)
    {
        var (shape, shout) = Child();
        owner.BaseAbstractTypes.Add(shout.DeclaringType!);
        if(twoClosings)
        {
            owner.BaseAbstractTypes.Add(shape.OfText);
        }

        var next = DeclarationFragments.Method(owner, "Next", shape.Integer);
        var closed = new Method("Pick", shape.Integer, [], DeclarationFragments.Public) { DeclaringType = shape.Contract };
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, shape.OfInt, "Restatement",
            [new MethodMapping(next, closed, shape.OfInt)], [], HandBuiltModel.Node(70)));
        return (shape, shout, owner);
    }

    private static (QualifiedFixture Shape, Method Shout) Child()
    {
        var shape = new QualifiedFixture(withDefault: true);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);
        var shout = QualifiedFixture.Default(child, "Shout", shape.Integer);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfInt);
        shape.Concrete.BaseAbstractTypes.Insert(0, child);
        return (shape, shout);
    }
}