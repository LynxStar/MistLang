using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ResultProjectionTests
{
    private readonly ResultModel shapes = new();

    [Theory]
    [InlineData("readonly-struct", true)]
    [InlineData("readonly-class", true)]
    [InlineData("optional-readonly-struct", true)]
    [InlineData("void", true)]
    [InlineData("plain-parameter", true)]
    [InlineData("owned-parameter", false)]
    [InlineData("owned-struct", false)]
    [InlineData("linear-class", false)]
    public void ACopyableArgumentSelectsTheOrdinaryProjection(string argument, bool ordinary)
    {
        var (result, variant, owner) = Projected();

        var selected = ClassType.Project(result, [Argument(argument, result)]).Definition;

        Assert.Equal(ordinary, ReferenceEquals(variant, selected));
        Assert.Equal(!ordinary && argument != "linear-class", ReferenceEquals(owner, selected));
    }

    [Theory]
    [InlineData("linear-class", "source")]
    [InlineData("owned-parameter", "owner")]
    [InlineData("readonly-struct", "ordinary")]
    [InlineData("plain-parameter", "ordinary")]
    [InlineData("void", "ordinary")]
    public void TheOrdinaryProjectionSelectsAgainWhenAClosingGivesItAnOwnedArgument(string argument, string expected)
    {
        var (result, ordinary, owner) = Projected();

        var selected = ClassType.Project(ordinary, [Argument(argument, result), shapes.Text]).Definition;

        Assert.Same(expected switch { "source" => result, "owner" => owner, _ => ordinary }, selected);
    }

    [Fact]
    public void APayloadUnionIsItsOwnConstituentOnlyThroughAResultAndOnlyOverHeldMembers()
    {
        var result = ResultTypes.Of(shapes.Result(shapes.Integer, shapes.Text));
        var value = new UnionType([shapes.Integer, shapes.Text, shapes.Void]);
        var optional = new UnionType([shapes.Integer, shapes.Void]);
        var foreign = new UnionType([shapes.Integer, shapes.Boolean]);

        Assert.Same(optional, ResultPatterns.PayloadUnion(result, value, optional));
        Assert.Same(value, ResultPatterns.PayloadUnion(result, value, value));
        Assert.Null(ResultPatterns.PayloadUnion(null, value, optional));
        Assert.Null(ResultPatterns.PayloadUnion(result, value, foreign));
        Assert.Null(ResultPatterns.PayloadUnion(result, value, shapes.Integer));
    }

    [Fact]
    public void OnlyAUnionConstituentOverAUnionInputIsAPayloadUnionTest()
    {
        var value = new UnionType([shapes.Integer, shapes.Text, shapes.Void]);
        var optional = new UnionType([shapes.Integer, shapes.Void]);

        Assert.True(ResultPatterns.IsPayloadUnion(new TypeTestPattern(Node(), optional, null, optional) { UnionInput = value }));
        Assert.False(ResultPatterns.IsPayloadUnion(new TypeTestPattern(Node(), shapes.Integer, null, shapes.Integer) { UnionInput = value }));
        Assert.False(ResultPatterns.IsPayloadUnion(new TypeTestPattern(Node(), optional, null)));
    }

    [Theory]
    [InlineData(new[] { "Result" }, true)]
    [InlineData(new[] { "Standard", "Result" }, true)]
    [InlineData(new[] { "Token" }, false)]
    [InlineData(new[] { "Result", "Token" }, false)]
    public void OnlyATypeSpelledAsAResultIsAskedWhetherItIsTheWholeResult(string[] parts, bool names)
    {
        var name = new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token(parts[0]), IDENTIFIERs = [.. parts.Skip(1).Select(BindingFragments.Token)] };
        var single = new TypeReferenceNode { First = new NamedSingleTypeRefSingleTypeRefNode { Name = name } };
        var union = new TypeReferenceNode { First = single.First, SingleTypeRefs = [new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Token") }] };

        Assert.Equal(names, ResultPatterns.NamesResult(single));
        Assert.False(ResultPatterns.NamesResult(union));
    }

    [Theory]
    [InlineData("Answer", 0, true)]
    [InlineData("Risky", 1, true)]
    [InlineData("Risky", 0, false)]
    [InlineData("Token", 0, false)]
    [InlineData("Missing", 0, false)]
    public void ASingleNameAnAliasAnswersIsAskedWhetherItIsTheWholeResult(string written, int arity, bool alias)
    {
        var aliases = new Dictionary<(string, int), IMistType>
        {
            [("Answer", 0)] = new TypeAlias("Answer", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()),
            [("Risky", 1)] = new TypeAlias("Risky<>", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()),
            [("Token", 0)] = Class("Token"),
        };
        var arguments = arity == 0 ? null : new TypeArgumentListNode { TypeArguments = [] };
        var named = new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name(written), TypeArgs = arguments };
        var single = new TypeReferenceNode { First = named };
        var union = new TypeReferenceNode { First = named, SingleTypeRefs = [new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Token") }] };
        IMistType? definition(string stem, int count)
        {
            return aliases.GetValueOrDefault((stem, count));
        }

        Assert.Equal(alias, ResultPatterns.NamesAlias(single, definition));
        Assert.False(ResultPatterns.NamesAlias(union, definition));
    }

    [Fact]
    public void OnlyANonSlotParameterOfAProjectedClassIsACompanion()
    {
        var (result, _, _) = Projected();
        var companion = result.TypeParametersList[1];
        var plain = Class("Plain<>");
        var unprojected = new TypeParameter("E", 0, plain.Scope, plain);
        var method = new TypeParameter("U", 0, result.Scope, result) { DeclaringMethod = new Method("Map", shapes.Integer, [], default) };

        Assert.True(OwnedTypes.IsProjectedCompanion(companion));
        Assert.True(OwnedTypes.Holdable(companion, new CloneDerivation([])));
        Assert.False(OwnedTypes.IsProjectedCompanion(result.DisciplineSlot!));
        Assert.False(OwnedTypes.IsProjectedCompanion(unprojected));
        Assert.False(OwnedTypes.IsProjectedCompanion(method));
    }

    [Fact]
    public void AUnionPropertyIsProjectedStorageOnlyWhenEveryOtherMemberIsACompanion()
    {
        var (result, _, _) = Projected();
        var slot = result.DisciplineSlot!;
        var companion = result.TypeParametersList[1];

        Assert.True(Stored(result, new UnionType([slot, companion])).IsProjectedStorage);
        Assert.False(Stored(result, new UnionType([slot, shapes.Text])).IsProjectedStorage);
        Assert.False(Stored(result, companion).IsProjectedStorage);
    }

    [Fact]
    public void AStoreOfTheOtherAlternativeEntersTheUnionAsItself()
    {
        var page = Class("Page");
        var storage = new UnionType([QualifiedType.Create(page, OwnershipKind.Borrowed), shapes.Text]);

        Assert.Same(shapes.Text, BorrowedElements.OtherAlternative(storage, Literal(shapes.Text, "failed")));
        Assert.Null(BorrowedElements.OtherAlternative(storage, Literal(page)));
        Assert.Null(BorrowedElements.OtherAlternative(new UnionType([page, shapes.Text]), Literal(shapes.Text, "failed")));
    }

    [Theory]
    [InlineData("Int32", "String", "String", true)]
    [InlineData("Int32", "String", "Int32", false)]
    [InlineData("String", "String", "String", false)]
    public void OnlyATestNamingTheErrorAloneProvesAFailure(string success, string error, string tested, bool proves)
    {
        var result = ResultTypes.Of(shapes.Result(shapes.Built.Type(success), shapes.Built.Type(error)));

        Assert.Equal(proves, ResultPatterns.SelectsError(result, shapes.Built.Type(tested)));
        Assert.False(ResultPatterns.SelectsError(null, shapes.Built.Type(tested)));
    }

    [Fact]
    public void OnlyTheValueOfAResultIsAMatchedPayload()
    {
        var result = new LocalVariable("r", shapes.Result(shapes.Integer, shapes.Text));
        var value = shapes.Value(new LocalReferenceExpression(Node(), result));

        Assert.Same(shapes.Definition, ResultPatterns.Matched(value)?.Type.Definition);
        Assert.Null(ResultPatterns.Matched(new LocalReferenceExpression(Node(), result)));
        Assert.Null(ResultPatterns.Matched(new MemberAccessExpression(Node(), Literal(shapes.Text, "x"), "Value", shapes.Text)));
    }

    [Theory]
    [InlineData("Int32", true, "r.Value.AsInt32")]
    [InlineData("Int32", false, "r.Value.AsString")]
    [InlineData("Void", true, "default(Void)")]
    [InlineData("Void", false, "((string)r.Value)")]
    public void APayloadIsReadFromTheValueCarrierAsItsSelectedSlot(string success, bool succeeded, string read)
    {
        var result = ResultTypes.Of(shapes.Result(shapes.Built.Type(success), shapes.Text))!;

        Assert.Equal(read, ResultPayloads.Read("r", result, succeeded ? ResultCase.Success : ResultCase.Failure));
    }

    [Fact]
    public void TheExceptionKeyTableIsEmittedOnlyOnDemand()
    {
        ClrExceptionKeys.Reset();
        Assert.False(ClrExceptionKeys.Used());

        Assert.Equal("MistClrExceptions.Associate(key, exception)", ClrExceptionKeys.Rewrite("Associate", ["key", "exception"]));
        Assert.True(ClrExceptionKeys.Used());

        var writer = new CSharpWriter();
        ClrExceptionKeys.Emit(writer);
        Assert.StartsWith("#nullable enable", writer.ToString());
        Assert.Contains("ConditionalWeakTable<object, System.Exception>", writer.ToString());
        ClrExceptionKeys.Reset();
    }

    private static (ClassType Result, ClassType Ordinary, ClassType Owner) Projected()
    {
        var result = new ClassType("Result<,>", "Demo", new Scope(null), null, null);
        result.TypeParametersList.Add(new TypeParameter("T", 0, result.Scope, result) { ProjectedOwnership = OwnershipKind.Owned });
        result.TypeParametersList.Add(new TypeParameter("E", 1, result.Scope, result));
        var ordinary = new ClassType("ResultʹUnrestricted<,>", "Demo", result.Scope, null, null)
        { ProjectionSource = result, ProjectionMode = OwnershipKind.Unrestricted, IsUndisciplinedProjection = true };
        var owner = new ClassType("ResultʹOwned<,>", "Demo", result.Scope, null, null)
        { ProjectionSource = result, ProjectionMode = OwnershipKind.Owned, IsUndisciplinedProjection = true };
        result.UndisciplinedProjections.Add(OwnershipKind.Unrestricted, ordinary);
        result.UndisciplinedProjections.Add(OwnershipKind.Owned, owner);
        return (result, ordinary, owner);
    }

    private IMistType Argument(string name, ClassType result)
    {
        var value = Struct("Amount");
        value.Modifiers = value.Modifiers with { IsOwned = true, IsReadonly = name != "owned-struct" };
        var text = Class("Text");
        text.Modifiers = text.Modifiers with { IsReadonly = true };
        var token = Class("Token");
        token.Modifiers = token.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        var owned = new TypeParameter("U", 0, result.Scope, Class("Holder<>"));
        owned.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        return name switch
        {
            "readonly-struct" or "owned-struct" => value,
            "readonly-class" => text,
            "optional-readonly-struct" => new UnionType([value, shapes.Void]),
            "void" => shapes.Void,
            "plain-parameter" => new TypeParameter("U", 0, result.Scope, Class("Holder<>")),
            "owned-parameter" => owned,
            _ => token,
        };
    }

    private static Property Stored(ClassType holder, IMistType type)
    {
        var property = new Property("Value", type, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        holder.PropertiesList.Add(property);
        return property;
    }
}