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
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class NestedUnionSpecializationTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType integer = new("Int32", "Standard", null, null, null) { Modifiers = Public };
    private readonly StructType boolean = new("Boolean", "Standard", null, null, null) { Modifiers = Public };

    [Fact]
    public void EachReferencedNestedCopyIsDeclaredInItsOwnerWithAClosedCarrier()
    {
        var outer = Declare("Outer");
        var inner = Declare("Inner<>", outer);
        var parameter = AddParameter(inner, "T");
        AddUnionField(inner, parameter, built.Type("String"));
        var intInner = built.Interner.GetOrCreateConstructedType(inner, [integer]);
        var boolInner = built.Interner.GetOrCreateConstructedType(inner, [boolean]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var emitted = Emit(outer, diagnostics);

        Assert.Contains("    public class Inner__Standard_Int32", emitted, StringComparison.Ordinal);
        Assert.Contains("    public class Inner__Standard_Boolean", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("class Inner<T>", emitted, StringComparison.Ordinal);
        Assert.Equal("Probe.Outer.Inner__Standard_Int32", TypeNameEmitter.Emit(intInner));
        Assert.Equal("Probe.Outer.Inner__Standard_Boolean", TypeNameEmitter.Emit(boolInner));
        AssertCarrier(emitted, integer, built.Type("String"), "Union_Int32_String");
        AssertCarrier(emitted, boolean, built.Type("String"), "Union_Boolean_String");
    }

    [Fact]
    public void AClosedNestedCopyUsesTheCarrierAndScopeOfItsEnclosingInstance()
    {
        var outer = Declare("Outer<>");
        var outerParameter = AddParameter(outer, "A");
        var inner = Declare("Inner<>", outer);
        var parameter = AddParameter(inner, "T");
        AddUnionField(inner, parameter, outerParameter);
        var closing = built.Interner.GetOrCreateConstructedType(outer, [boolean]);
        var innerClosing = built.Interner.GetOrCreateConstructedType(inner, [integer], closing);
        _ = built.Interner.GetOrCreateConstructedType(inner, [integer]);
        _ = built.Interner.GetOrCreateConstructedType(inner, [], closing);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var emitted = Emit(outer, diagnostics);

        Assert.Equal("Probe.Outer__Standard_Boolean.Inner__Standard_Int32", TypeNameEmitter.Emit(innerClosing));
        Assert.StartsWith("public class Outer__Standard_Boolean", emitted, StringComparison.Ordinal);
        Assert.Contains("\n    public class Inner__Standard_Int32", emitted, StringComparison.Ordinal);
        _ = Assert.Single(emitted.Split('\n'), line => line.Contains("class Inner", StringComparison.Ordinal));
        AssertCarrier(emitted, integer, boolean, "Union_Boolean_Int32");
    }

    [Fact]
    public void ACarrierForAnImplicitlyEnclosedTypeRequiresTheEnclosingArguments()
    {
        var outer = Declare("Outer<>");
        _ = AddParameter(outer, "A");
        var inner = Declare("Inner<>", outer);
        var parameter = AddParameter(inner, "T");
        var text = built.Type("String");
        AddUnionField(inner, parameter, text);
        var innerReference = built.Interner.GetOrCreateConstructedType(inner, [integer]);
        var openUnion = Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([innerReference, text]));
        AddUnionField(outer, innerReference, text);
        var closing = built.Interner.GetOrCreateConstructedType(outer, [boolean]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var emitted = Emit(outer, diagnostics);

        Assert.True(CSharpEmitterV2.IsOpen(openUnion));
        var closedUnion = Assert.Single(built.Interner.UnionTypes, union => union.Constituents.Any(
            type => type is ConstructedType nested && ReferenceEquals(nested.Definition, inner) && nested.Enclosing == closing));
        Assert.False(CSharpEmitterV2.IsOpen(closedUnion));
        Assert.StartsWith("public class Outer__Standard_Boolean", emitted, StringComparison.Ordinal);
        Assert.Contains("\n    public class Inner__Standard_Int32", emitted, StringComparison.Ordinal);
        Assert.Contains($"public {TypeNameEmitter.Emit(closedUnion)} Value;", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Private, "private")]
    [InlineData(Accessibility.Public, Accessibility.Protected, "protected")]
    [InlineData(Accessibility.Internal, Accessibility.Protected, "protected")]
    public void ACarrierForARestrictedNestedCopyIsDeclaredInTheCopyOwner(
        Accessibility ownerAccess, Accessibility access, string modifier)
    {
        var outer = Declare("Outer<>");
        outer.Modifiers = Public with { Accessibility = ownerAccess };
        var outerParameter = AddParameter(outer, "A");
        var inner = Declare("Inner<>", outer);
        inner.Modifiers = Public with { Accessibility = access };
        var parameter = AddParameter(inner, "T");
        var text = built.Type("String");
        AddUnionField(outer, outerParameter, text);
        AddUnionField(inner, parameter, text);
        var innerReference = built.Interner.GetOrCreateConstructedType(inner, [integer]);
        var union = built.Interner.GetOrCreateUnionType([innerReference, integer, text]);
        outer.FieldsList.Add(new Field("Held", union, OwnershipKind.Unrestricted, Public with { Accessibility = access })
        {
            DeclaringType = outer,
        });
        var closing = built.Interner.GetOrCreateConstructedType(outer, [boolean]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var unions = built.Interner.UnionTypes.Where(candidate => !CSharpEmitterV2.IsOpen(candidate)).ToList();
        using var names = UnionCarrierNames.Disambiguating(unions);
        using var carriers = UnionCarriers.Enter(unions);
        var emitted = Emit(outer, diagnostics);
        var global = new CSharpWriter();
        UnionCarriers.EmitGlobal(global);

        var closedUnion = Assert.Single(unions, candidate => candidate.Constituents.Any(
            type => type is ConstructedType nested && ReferenceEquals(nested.Definition, inner) && nested.Enclosing == closing));
        var name = UnionCarrierNames.CarrierName(closedUnion);
        Assert.Contains($"\n    {modifier} class Inner__Standard_Int32", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {modifier} readonly struct {name}", emitted, StringComparison.Ordinal);
        Assert.Contains($"{modifier} Probe.Outer__Standard_Boolean.{name} Held;", emitted, StringComparison.Ordinal);
        Assert.Contains($"operator {name}(Union_Int32_String value)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(name, global.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, "private")]
    [InlineData(Accessibility.Protected, "protected")]
    public void ClosedNestedCopyAndCarrierRespectTheArgumentAccessibility(Accessibility argumentAccess, string modifier)
    {
        var outer = Declare("Outer");
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = argumentAccess };
        var inner = Declare("Inner<>", outer);
        var parameter = AddParameter(inner, "T");
        var text = built.Type("String");
        AddUnionField(inner, parameter, text);
        _ = built.Interner.GetOrCreateConstructedType(inner, [token]);
        _ = built.Interner.GetOrCreateConstructedType(inner, [integer]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var unions = built.Interner.UnionTypes.Where(candidate => !CSharpEmitterV2.IsOpen(candidate)).ToList();
        using var names = UnionCarrierNames.Disambiguating(unions);
        using var carriers = UnionCarriers.Enter(unions);

        var emitted = Emit(outer, diagnostics);
        Assert.Contains($"\n    {modifier} class Inner__Probe_Outer_Token", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {modifier} readonly struct Union_String_Token", emitted, StringComparison.Ordinal);
        Assert.Contains("public Outer.Union_String_Token Value;", emitted, StringComparison.Ordinal);
        Assert.Contains("\n    public class Inner__Standard_Int32", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, "private")]
    [InlineData(Accessibility.Protected, "protected")]
    public void CopiesUsingAnAncestorsRestrictedArgumentShareItsScopeAndKeepDistinctNames(Accessibility access, string modifier)
    {
        var outer = Declare("Outer");
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = access };
        var left = Declare("Left", outer);
        var right = Declare("Right", outer);
        var leftInner = Declare("Inner<>", left);
        var rightInner = Declare("Inner<>", right);
        var text = built.Type("String");
        AddUnionField(leftInner, AddParameter(leftInner, "T"), text);
        AddUnionField(rightInner, AddParameter(rightInner, "T"), text);
        var leftCopy = built.Interner.GetOrCreateConstructedType(leftInner, [token]);
        var rightCopy = built.Interner.GetOrCreateConstructedType(rightInner, [token]);
        var publicCopy = built.Interner.GetOrCreateConstructedType(leftInner, [integer]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var unions = built.Interner.UnionTypes.Where(candidate => !CSharpEmitterV2.IsOpen(candidate)).ToList();
        using var names = UnionCarrierNames.Disambiguating(unions);
        using var carriers = UnionCarriers.Enter(unions);

        var emitted = Emit(outer, diagnostics);
        var leftName = TypeNameEmitter.Emit(leftCopy);
        var rightName = TypeNameEmitter.Emit(rightCopy);
        Assert.NotEqual(leftName, rightName);
        Assert.StartsWith("Probe.Outer.", leftName, StringComparison.Ordinal);
        Assert.StartsWith("Probe.Outer.", rightName, StringComparison.Ordinal);
        Assert.Equal(3, leftName.Split('.').Length);
        Assert.Equal(3, rightName.Split('.').Length);
        Assert.Contains($"\n    {modifier} class {leftName.Split('.')[^1]}", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {modifier} class {rightName.Split('.')[^1]}", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    {modifier} readonly struct Union_String_Token", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.ReplaceLineEndings("\n").Split('\n').Count(line => line == "        public Outer.Union_String_Token Value;"));
        Assert.Equal("Probe.Outer.Left.Inner__Standard_Int32", TypeNameEmitter.Emit(publicCopy));
        Assert.Contains("\n        public class Inner__Standard_Int32", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, "Probe.Outer.__MistUnion", "private", "private")]
    [InlineData(Accessibility.Protected, "Probe.Outer.Middle.Leaf", "protected internal", "protected")]
    public void ARelocatedBodyAndCarrierCanNameTheRestrictedSpecializationTheyUse(
        Accessibility access, string prefix, string usedModifier, string unusedModifier)
    {
        var outer = Declare("Outer");
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.Add(outer);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = Accessibility.Private };
        var middle = Declare("Middle", outer);
        var inner = Declare("Inner<>", middle);
        var leaf = Declare("Leaf<>", middle);
        leaf.Modifiers = Public with { Accessibility = access };
        var text = built.Type("String");
        AddUnionField(inner, AddParameter(inner, "T"), text);
        AddUnionField(leaf, AddParameter(leaf, "P"), text);
        _ = built.Interner.GetOrCreateConstructedType(inner, [token]);
        var used = built.Interner.GetOrCreateConstructedType(leaf, [integer]);
        var unused = built.Interner.GetOrCreateConstructedType(leaf, [boolean]);
        var union = Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([used, text]));
        var mixed = Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([used, token]));
        var creation = new NewExpression(HandBuiltModel.Node(), used, [], null, [], []);
        inner.MethodsList.Add(new Method("Go", integer, [], Public)
        {
            DeclaringType = inner,
            Body = HandBuiltModel.Block(new ExpressionStatement(creation), new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer)),
        });

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var unions = built.Interner.UnionTypes.Where(candidate => !CSharpEmitterV2.IsOpen(candidate)).ToList();
        using var names = UnionCarrierNames.Disambiguating(unions);
        using var carriers = UnionCarriers.Enter(unions);
        var emitted = Emit(outer, diagnostics);
        var usedName = TypeNameEmitter.Emit(used);

        var indent = access == Accessibility.Private ? "    " : "        ";
        Assert.StartsWith(prefix, usedName, StringComparison.Ordinal);
        Assert.Equal("Probe.Outer.Middle.Leaf__Standard_Boolean", TypeNameEmitter.Emit(unused));
        Assert.Contains($"\n{indent}{usedModifier} class {usedName.Split('.')[^1]}", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n        {unusedModifier} class Leaf__Standard_Boolean", emitted, StringComparison.Ordinal);
        Assert.Contains($"new {usedName}()", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n{indent}{usedModifier} readonly struct {UnionCarrierNames.CarrierName(union)}", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    private readonly struct {UnionCarrierNames.CarrierName(mixed)}", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, false, "Probe.Outer.__MistUnion")]
    [InlineData(Accessibility.Public, false, "Probe.Outer.Middle.Leaf__")]
    [InlineData(Accessibility.Private, true, "Probe.Outer.Middle.Leaf__")]
    public void AHelperNamedOnlyByACopyNestedInARelocatedOneMovesWithIt(Accessibility argumentAccess, bool unmetCondition, string prefix)
    {
        var outer = Declare("Outer");
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.Add(outer);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = argumentAccess };
        var middle = Declare("Middle", outer);
        var leaf = Declare("Leaf<>", middle);
        leaf.Modifiers = Public with { Accessibility = Accessibility.Private };
        var inner = Declare("Inner<>", middle);
        var nested = Declare("Nested<>", inner);
        var text = built.Type("String");
        AddUnionField(leaf, AddParameter(leaf, "P"), text);
        AddUnionField(inner, AddParameter(inner, "T"), text);
        AddUnionField(nested, AddParameter(nested, "Q"), text);
        var helper = built.Interner.GetOrCreateConstructedType(leaf, [integer]);
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token]);
        _ = built.Interner.GetOrCreateConstructedType(nested, [unmetCondition ? Declare("Held") : boolean], copy);
        var creation = new NewExpression(HandBuiltModel.Node(), helper, [], null, [], []);
        var go = new Method("Go", integer, [], Public)
        {
            DeclarationNode = HandBuiltModel.Node(),
            DeclaringType = nested,
            Body = HandBuiltModel.Block(new ExpressionStatement(creation), new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer)),
        };
        nested.MethodsList.Add(go);
        if(unmetCondition)
        {
            var condition = new TypeParameter("Q", 0, nested.Scope, nested) { EnclosingParameter = nested.TypeParametersList[0] };
            condition.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
            go.EnclosingConditions.Add(condition);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(helper), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public, "Probe.Outer.__MistUnion")]
    [InlineData(Accessibility.Private, "Probe.Outer.Middle.Inner__")]
    public void ACopysConstructorConstraintMovesItOnlyWhenAnExposedConstructorTakesTheFactory(Accessibility access, string prefix)
    {
        var (_, inner, token) = DeclareStoring(Accessibility.Private);
        var made = AddParameter(inner, "K", ordinal: 1);
        made.ConstraintsList.Add(new ConstructorConstraint([inner.TypeParametersList[0]]));
        inner.ConstructorsList.Add(new Constructor(".ctor", inner, [], Public with { Accessibility = access }) { DeclaringType = inner });
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token, integer]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public, "Probe.Outer.__MistUnion")]
    [InlineData(Accessibility.Private, "Probe.Outer.Middle.Inner__")]
    public void TheArgumentAnExposedConstructorsFactoryBuildsMovesTheCopy(Accessibility access, string prefix)
    {
        var (_, inner, token) = DeclareStoring(Accessibility.Private);
        inner.TypeParametersList[0].ConstraintsList.Add(new ConstructorConstraint([integer]));
        inner.ConstructorsList.Add(new Constructor(".ctor", inner, [], Public with { Accessibility = access }) { DeclaringType = inner });
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Probe.Outer.Middle.Inner__")]
    [InlineData(false, "Probe.Outer.__MistUnion")]
    public void AProtectedConstructorsFactoryMovesTheCopyOnlyWhenItDoesNotDeriveFromTheArgumentsOwner(bool derives, string prefix)
    {
        var (_, inner, token) = DeclareStoring(Accessibility.Private);
        token.Modifiers = Public with { Accessibility = Accessibility.Protected };
        inner.BaseType = derives ? token.DeclaringType : null;
        AddParameter(inner, "K", ordinal: 1).ConstraintsList.Add(new ConstructorConstraint([inner.TypeParametersList[0]]));
        inner.ConstructorsList.Add(new Constructor(".ctor", inner, [], Public with { Accessibility = Accessibility.Protected }) { DeclaringType = inner });
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token, integer]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructorConstraintOfASeparatelySpecializedNestedTypeMovesNeitherTheCopyNorAHelper()
    {
        var (middle, inner, token) = DeclareStoring(Accessibility.Private);
        var text = built.Type("String");
        var leaf = Declare("Leaf<>", middle);
        leaf.Modifiers = Public with { Accessibility = Accessibility.Private };
        AddUnionField(leaf, AddParameter(leaf, "P"), text);
        var helper = built.Interner.GetOrCreateConstructedType(leaf, [integer]);
        var moving = Declare("Moving<>", middle);
        AddUnionField(moving, AddParameter(moving, "M"), text);
        foreach(var (owner, input) in new (ClassType, IMistType)[] { (inner, inner.TypeParametersList[0]), (moving, helper) })
        {
            var nested = Declare("Nested<>", owner);
            var parameter = AddParameter(nested, "U");
            parameter.ConstraintsList.Add(new ConstructorConstraint([input]));
            AddUnionField(nested, parameter, text);
        }

        var copy = built.Interner.GetOrCreateConstructedType(inner, [token]);
        var moved = built.Interner.GetOrCreateConstructedType(moving, [token]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith("Probe.Outer.Middle.Inner__", TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
        Assert.StartsWith("Probe.Outer.__MistUnion", TypeNameEmitter.Emit(moved), StringComparison.Ordinal);
        Assert.StartsWith("Probe.Outer.Middle.Leaf__", TypeNameEmitter.Emit(helper), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a separately specialized nested type")]
    [InlineData("an uncalled specialized method")]
    [InlineData("a called specialized method's constraint")]
    [InlineData("a method whose condition the copy does not meet")]
    [InlineData("the copy's own constraint")]
    public void AProtectedArgumentNamedOnlyWhereTheCopyWritesNothingDoesNotMoveIt(string place)
    {
        var (_, inner, hidden) = DeclareStoring(Accessibility.Private);
        var shown = Declare("Shown", (ClassType)hidden.DeclaringType!);
        shown.Modifiers = Public with { Accessibility = Accessibility.Protected };
        var argument = AddParameter(inner, "B", ordinal: 1);
        var text = built.Type("String");
        IMistType[] arguments = [hidden, shown];
        switch(place)
        {
            case "a separately specialized nested type":
                var nested = Declare("Nested<>", inner);
                AddUnionField(nested, AddParameter(nested, "Q"), argument);
                break;
            case "an uncalled specialized method":
                var generic = AddMethod(inner, argument);
                var own = new TypeParameter("U", 0, inner.Scope, null) { DeclaringMethod = generic };
                generic.TypeParametersList.Add(own);
                generic.ParametersList.Add(new Parameter("u", built.Interner.GetOrCreateUnionType([own, text])));
                break;
            case "a called specialized method's constraint":
                var called = AddMethod(inner, integer);
                var bounded = new TypeParameter("U", 0, inner.Scope, null) { DeclaringMethod = called };
                bounded.ConstraintsList.Add(new TypeConstraint(argument));
                called.TypeParametersList.Add(bounded);
                called.ParametersList.Add(new Parameter("u", built.Interner.GetOrCreateUnionType([bounded, text])));
                built.Model.GenericCalls.Record(called, [integer]);
                break;
            case "a method whose condition the copy does not meet":
                var condition = new TypeParameter("A", 0, inner.Scope, inner) { EnclosingParameter = inner.TypeParametersList[0] };
                condition.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
                AddMethod(inner, argument).EnclosingConditions.Add(condition);
                break;
            default:
                AddParameter(inner, "K", ordinal: 2).ConstraintsList.Add(new TypeConstraint(argument));
                arguments = [hidden, shown, integer];
                break;
        }

        var copy = built.Interner.GetOrCreateConstructedType(inner, arguments);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith("Probe.Outer.Middle.Inner__", TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Fact]
    public void AnArgumentNamedByASeparatelySpecializedNestedTypeStillMovesTheCopy()
    {
        var (_, inner, token) = DeclareStoring(Accessibility.Private);
        var nested = Declare("Nested<>", inner);
        AddUnionField(nested, AddParameter(nested, "Q"), inner.TypeParametersList[0]);
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.StartsWith("Probe.Outer.__MistUnion", TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("the skipped owner", "return Middle.Zed()")]
    [InlineData("a base of the skipped owner", "return Far.Zed()")]
    [InlineData("the destination", "return Zed()")]
    [InlineData("the copy itself", "return Zed()")]
    public void ARelocatedBodyQualifiesABareStaticCallOnlyWhenItsOwnerWasLeftBehind(string declaring, string expected)
    {
        var (middle, inner, token) = DeclareStoring(Accessibility.Public);
        var far = Declare("Far");
        middle.BaseType = far;
        var owner = declaring switch
        {
            "the skipped owner" => middle,
            "a base of the skipped owner" => far,
            "the destination" => (ClassType)token.DeclaringType!,
            _ => inner,
        };
        var zed = new Method("Zed", integer, [], Public with { IsStatic = true }) { DeclarationNode = HandBuiltModel.Node(), DeclaringType = owner };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), zed), [], integer, zed, []);
        inner.MethodsList.Add(new Method("Go", integer, [], Public) { DeclaringType = inner, Body = HandBuiltModel.Block(new ReturnStatement(call, integer)) });
        _ = built.Interner.GetOrCreateConstructedType(inner, [token]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Contains(expected, Emit((ClassType)token.DeclaringType!, diagnostics), StringComparison.Ordinal);
    }

    [Fact]
    public void AWidenedHelperGrantsAccessToWhatACopyNestedInItExposes()
    {
        var (middle, inner, token) = DeclareStoring(Accessibility.Public);
        var hidden = Public with { Accessibility = Accessibility.Private };
        var helper = Declare("Helper", middle);
        var named = Declare("Named", middle);
        helper.Modifiers = named.Modifiers = hidden;
        var nested = Declare("Nested<>", helper);
        AddUnionField(nested, AddParameter(nested, "Q"), named);
        _ = built.Interner.GetOrCreateConstructedType(nested, [integer]);
        inner.FieldsList.Add(new Field("Held", helper, OwnershipKind.Unrestricted, hidden) { DeclaringType = inner });
        _ = built.Interner.GetOrCreateConstructedType(inner, [token]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.GrantsAssemblyAccess(named));
    }

    [Fact]
    public void ARelocatedBodyRetainsProtectedAccessInheritedThroughAClosedBase()
    {
        var outer = Declare("Outer");
        var parent = Declare("Parent<>");
        var text = built.Type("String");
        AddUnionField(parent, AddParameter(parent, "A"), text);
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.Add(outer);
        unit.Types.Add(parent);
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var parentClosing = built.Interner.GetOrCreateConstructedType(parent, [integer]);
        var intermediate = Declare("Intermediate");
        intermediate.BaseType = parentClosing;
        var middle = Declare("Middle", outer);
        middle.BaseType = intermediate;
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = Accessibility.Private };
        var inner = Declare("Inner<>", middle);
        var leaf = Declare("Leaf<>", parent);
        leaf.Modifiers = Public with { Accessibility = Accessibility.Protected };
        AddUnionField(inner, AddParameter(inner, "T"), text);
        AddUnionField(leaf, AddParameter(leaf, "P"), text);
        var relocated = built.Interner.GetOrCreateConstructedType(inner, [token]);
        var helper = built.Interner.GetOrCreateConstructedType(leaf, [integer], parentClosing);
        var creation = new NewExpression(HandBuiltModel.Node(), helper, [], null, [], []);
        inner.MethodsList.Add(new Method("Go", helper, [], Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = inner,
            Body = HandBuiltModel.Block(new ReturnStatement(creation, helper)),
        });

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.StartsWith("Probe.Outer.__MistUnion", TypeNameEmitter.Emit(relocated), StringComparison.Ordinal);
        Assert.Contains("protected internal class Leaf__Standard_Int32", Emit(parent, diagnostics), StringComparison.Ordinal);
        Assert.Contains($"new {TypeNameEmitter.Emit(helper)}()", Emit(outer, diagnostics), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyUsingAnAncestorsPrivateArgumentOnlyInPrivateStorageStaysInItsParent()
    {
        var outer = Declare("Outer");
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = Accessibility.Private };
        var middle = Declare("Middle", outer);
        var inner = Declare("Inner<>", middle);
        var parameter = AddParameter(inner, "T");
        var union = built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]);
        inner.FieldsList.Add(new Field("Value", union, OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = inner,
        });
        inner.ConstructorsList.Add(new Constructor(".ctor", inner, [], Public) { DeclaringType = inner });
        var cloneable = new AbstractType("IClonable<>", "Standard", null, null, null) { Modifiers = Public };
        var openCopy = built.Interner.GetOrCreateConstructedType(inner, [parameter]);
        var cloneConformance = built.Interner.GetOrCreateConstructedType(cloneable, [openCopy]);
        inner.DerivedCloneConformance = cloneConformance;
        inner.BaseAbstractTypes.Add(cloneConformance);
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var emitted = Emit(outer, diagnostics);

        Assert.Equal("Probe.Outer.Middle.Inner__Probe_Outer_Token", TypeNameEmitter.Emit(copy));
        Assert.Contains("\n        internal class Inner__Probe_Outer_Token", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DerivedCarrierWidensFromTheProtectedCarrierOfItsClosedBase(bool nestedBase)
    {
        var container = nestedBase ? Declare("Container") : null;
        var outer = Declare("Outer<>", container);
        var outerParameter = AddParameter(outer, "A");
        var inner = Declare("Inner<>", outer);
        inner.Modifiers = Public with { Accessibility = Accessibility.Protected };
        var innerParameter = AddParameter(inner, "T");
        var text = built.Type("String");
        AddUnionField(outer, outerParameter, text);
        AddUnionField(inner, innerParameter, text);

        var baseClosing = built.Interner.GetOrCreateConstructedType(outer, [boolean]);
        var innerClosing = built.Interner.GetOrCreateConstructedType(inner, [integer], baseClosing);
        var derived = Declare("Derived");
        derived.BaseType = baseClosing;
        var token = Declare("Token", derived);
        token.Modifiers = Public with { Accessibility = Accessibility.Private };
        var narrow = Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([innerClosing, text]));
        var wide = Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([innerClosing, text, token]));

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var unions = built.Interner.UnionTypes.Where(candidate => !CSharpEmitterV2.IsOpen(candidate)).ToList();
        using var names = UnionCarrierNames.Disambiguating(unions);
        using var carriers = UnionCarriers.Enter(unions);

        var narrowName = UnionCarrierNames.CarrierName(narrow);
        var wideName = UnionCarrierNames.CarrierName(wide);
        var baseSource = Emit(container ?? outer, diagnostics);
        var derivedSource = Emit(derived, diagnostics);
        Assert.Contains($"protected readonly struct {narrowName}", baseSource, StringComparison.Ordinal);
        Assert.DoesNotContain($"struct {wideName}", baseSource, StringComparison.Ordinal);
        Assert.Contains($"private readonly struct {wideName}", derivedSource, StringComparison.Ordinal);
        Assert.Contains($"operator {wideName}({TypeNameEmitter.Emit(baseClosing)}.{narrowName} value)",
            derivedSource, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Public)]
    [InlineData(Accessibility.Internal)]
    public void ACarrierOfAProtectedDotNetTypeIsDeclaredInEachMistClassThatEntersItsHierarchy(Accessibility access)
    {
        var native = Declare("Native");
        var part = Declare("Part", native);
        part.Modifiers = Public with { Accessibility = Accessibility.Protected };
        native.Assembly = part.Assembly = new MistAssembly("Framework", MistAssemblyKind.Ambient);
        var (entry, leaf, other) = (Declare("Entry"), Declare("Leaf"), Declare("Other"));
        (entry.BaseType, leaf.BaseType, other.BaseType) = (native, entry, native);
        entry.Modifiers = Public with { Accessibility = access };
        var union = Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([part, built.Type("String")]));
        foreach(var type in new[] { entry, leaf })
        {
            type.FieldsList.Add(new Field("Held", union, OwnershipKind.Unrestricted, Public with { Accessibility = Accessibility.Protected }) { DeclaringType = type });
        }

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        using var names = UnionCarrierNames.Disambiguating([union]);
        using var carriers = UnionCarriers.Enter([union], [entry, leaf, other]);
        var (inEntry, inLeaf) = (Emit(entry, diagnostics), Emit(leaf, diagnostics));

        Assert.Contains("\n    protected readonly struct Union_Part_String", inEntry.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("struct Union_Part_String", Emit(other, diagnostics), StringComparison.Ordinal);
        Assert.DoesNotContain("struct Union_Part_String", inLeaf, StringComparison.Ordinal);
        Assert.Contains("protected Union_Part_String Held;", inEntry, StringComparison.Ordinal);
        Assert.Contains("protected Union_Part_String Held;", inLeaf, StringComparison.Ordinal);
    }

    private ClassType Declare(string name, ClassType? declaring = null)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null) { Modifiers = Public };
        declaring?.NestedTypes.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private (ClassType Middle, ClassType Inner, ClassType Token) DeclareStoring(Accessibility access)
    {
        var outer = Declare("Outer");
        var token = Declare("Token", outer);
        token.Modifiers = Public with { Accessibility = Accessibility.Private };
        var middle = Declare("Middle", outer);
        var inner = Declare("Inner<>", middle);
        var union = built.Interner.GetOrCreateUnionType([AddParameter(inner, "T"), built.Type("String")]);
        inner.FieldsList.Add(new Field("Value", union, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = inner });
        return (middle, inner, token);
    }

    private Method AddMethod(ClassType owner, IMistType parameter)
    {
        var method = new Method("Pick", integer, [new Parameter("value", parameter)], Public) { DeclarationNode = HandBuiltModel.Node(), DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private static TypeParameter AddParameter(ClassType owner, string name, int ordinal = 0)
    {
        var parameter = new TypeParameter(name, ordinal, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private void AddUnionField(ClassType owner, IMistType first, IMistType second)
    {
        var union = built.Interner.GetOrCreateUnionType([first, second]);
        owner.FieldsList.Add(new Field("Value", union, OwnershipKind.Unrestricted, Public) { DeclaringType = owner });
    }

    private void AssertCarrier(string emitted, IMistType first, IMistType second, string name)
    {
        Assert.Contains($"public {name} Value;", emitted, StringComparison.Ordinal);
        Assert.Contains(built.Interner.UnionTypes, union =>
            union.Constituents.Count == 2 && union.Constituents.Contains(first) && union.Constituents.Contains(second));
    }

    private static string Emit(ClassType type, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TypeEmitter.Emit(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}