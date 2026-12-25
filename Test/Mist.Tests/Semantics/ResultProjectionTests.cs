using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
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
    [InlineData("refined-readonly-struct", true)]
    [InlineData("optional-refined-readonly-struct", true)]
    [InlineData("refined-owned-struct", false)]
    [InlineData("abstract", true)]
    [InlineData("enum", true)]
    [InlineData("function", true)]
    public void ACopyableArgumentSelectsTheOrdinaryProjection(string argument, bool ordinary)
    {
        var (result, variant, owner) = Projected();

        var selected = ClassType.Project(result, [Argument(argument, result)]).Definition;

        Assert.Equal(ordinary, ReferenceEquals(variant, selected));
        Assert.Equal(!ordinary && argument != "linear-class", ReferenceEquals(owner, selected));
    }

    [Theory]
    [InlineData("readonly-struct", "ordinary")]
    [InlineData("readonly-class", "ordinary")]
    [InlineData("owned-readonly-class", "ordinary")]
    [InlineData("optional-readonly-struct", "ordinary")]
    [InlineData("void", "ordinary")]
    [InlineData("plain-parameter", "ordinary")]
    [InlineData("owned-struct", "owner")]
    [InlineData("linear-class", "source")]
    [InlineData("refined-readonly-struct", "ordinary")]
    [InlineData("refined-linear-class", "source")]
    [InlineData("abstract", "ordinary")]
    public void AUserClassProjectsCopyableArgumentsByValue(string argument, string expected)
    {
        var (slots, ordinary, owner) = Projected("Demo", "Slots");

        var selected = ClassType.Project(slots, [Argument(argument, slots), shapes.Text]).Definition;

        Assert.Same(expected switch { "source" => slots, "owner" => owner, _ => ordinary }, selected);
    }

    [Theory]
    [InlineData("linear-class", "source")]
    [InlineData("owned-struct", "owner")]
    [InlineData("owned-parameter", "owner")]
    [InlineData("relevant-class", "ordinary")]
    [InlineData("readonly-struct", "ordinary")]
    [InlineData("optional-readonly-struct", "ordinary")]
    [InlineData("plain-parameter", "ordinary")]
    [InlineData("void", "ordinary")]
    public void AWrittenAndAnInferredSuccessProjectionOwnExactlyAnOwnedPayload(string argument, string expected)
    {
        var (written, ordinary, owner) = Projected(name: "ResultSuccess", arity: 1);
        var payload = Argument(argument, written);
        var selected = expected switch { "source" => written, "owner" => owner, _ => ordinary };

        Assert.Same(selected, ClassType.Project(written, [payload]).Definition);
        Assert.Same(selected, ClassType.Project(ordinary, [payload]).Definition);
        Assert.Same(payload, ResultTypes.Projection(new ConstructedType(selected, [payload]))?.Payload);
    }

    [Theory]
    [InlineData("linear-class", "source")]
    [InlineData("owned-parameter", "owner")]
    [InlineData("readonly-struct", "ordinary")]
    [InlineData("plain-parameter", "ordinary")]
    [InlineData("void", "ordinary")]
    [InlineData("refined-linear-class", "source")]
    [InlineData("refined-owned-struct", "owner")]
    [InlineData("refined-readonly-struct", "ordinary")]
    [InlineData("abstract", "ordinary")]
    public void TheOrdinaryProjectionSelectsAgainWhenAClosingGivesItAnOwnedArgument(string argument, string expected)
    {
        var (result, ordinary, owner) = Projected();

        var selected = ClassType.Project(ordinary, [Argument(argument, result), shapes.Text]).Definition;

        Assert.Same(expected switch { "source" => result, "owner" => owner, _ => ordinary }, selected);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AConstructionProjectionTakesTheDisciplineOfALinearConstrainedPayload(bool success, bool holder)
    {
        var token = new TypeParameter("T", 0, new Scope(null), null);
        token.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var closed = holder ? Holder(token) : shapes.Projection(token, success);

        var violations = ClosedContainment.FindViolations([new ClosedTypeUse(closed, Node(), null, "", null, HoldsStorage: true)], shapes.Built.Interner);

        Assert.Equal(holder, violations.Any());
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
    [InlineData("Other.Outcome", 0, true)]
    [InlineData("Outcome", 0, false)]
    [InlineData("Other.Token", 0, false)]
    [InlineData("Holder.Outcome", 0, true)]
    public void ANameAnAliasMayAnswerIsAskedWhetherItIsTheWholeResult(string written, int arity, bool alias)
    {
        var aliases = new Dictionary<(string, int), IMistType>
        {
            [("Answer", 0)] = Alias("Answer"),
            [("Risky", 1)] = Alias("Risky<>"),
            [("Token", 0)] = Class("Token"),
            [("Other.Outcome", 0)] = Alias("Outcome"),
            [("Other.Token", 0)] = Class("Token"),
        };
        var arguments = arity == 0 ? null : new TypeArgumentListNode { TypeArguments = [] };
        var named = new NamedSingleTypeRefSingleTypeRefNode { Name = Qualified(written), TypeArgs = arguments };
        var single = new TypeReferenceNode { First = named };
        var union = new TypeReferenceNode { First = named, SingleTypeRefs = [new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("Token") }] };
        IMistType? definition(string stem, int count)
        {
            return aliases.GetValueOrDefault((stem, count));
        }

        Assert.Equal(alias, ResultPatterns.NamesAlias(single, definition));
        Assert.False(ResultPatterns.NamesAlias(union, definition));
    }

    [Theory]
    [InlineData("Other.Outcome", true)]
    [InlineData("Other.Wrong", false)]
    [InlineData("Outcome", false)]
    [InlineData("String", false)]
    public void AQualifiedAliasSeesTheWholeResultOnlyWhenItResolvesToTheScrutineesResult(string written, bool whole)
    {
        Assert.Equal(whole, QualifiedAliases()(Single(written)));
    }

    [Theory]
    [InlineData("Other.Outcome", false)]
    [InlineData("Other.Wrong", true)]
    public void AStandaloneQualifiedAliasTestsValueOnlyWhenItNamesAnotherResult(string written, bool throughValue)
    {
        Assert.Equal(throughValue, ResultPatterns.MatchesValue([TypePattern(written)], QualifiedAliases()));
    }

    [Fact]
    public void AMixedSwitchKeepsAQualifiedAliasOfTheScrutineesResultAsAWholeArm()
    {
        var isWhole = QualifiedAliases();
        PatternNode[] mixed = [TypePattern("String"), TypePattern("Other.Outcome")];
        PatternNode[] payloads = [TypePattern("String"), TypePattern("Other.Wrong")];

        Assert.Equal([true, false], ResultPatterns.MixedPayloadArms(mixed, isWhole));
        Assert.False(ResultPatterns.MatchesValue(mixed, isWhole));
        Assert.Null(ResultPatterns.MixedPayloadArms(payloads, isWhole));
        Assert.True(ResultPatterns.MatchesValue(payloads, isWhole));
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

    private Func<TypeReferenceNode, bool> QualifiedAliases()
    {
        var scrutinee = shapes.Result(shapes.Integer, shapes.Text);
        var named = new Dictionary<string, (IMistType Definition, IMistType Resolved)>
        {
            ["Other.Outcome"] = (Alias("Outcome"), scrutinee),
            ["Other.Wrong"] = (Alias("Wrong"), shapes.Result(shapes.Text, shapes.Integer)),
            ["String"] = (shapes.Text, shapes.Text),
        };
        bool isWhole(TypeReferenceNode type)
        {
            var written = QualifiedNameHelper.Build(((NamedSingleTypeRefSingleTypeRefNode)type.First).Name);
            return ResultPatterns.NamesWhole(type, scrutinee,
                (stem, arity) => arity == 0 && named.TryGetValue(stem, out var found) ? found.Definition : null,
                () => named.TryGetValue(written, out var found) ? found.Resolved : throw new InvalidOperationException($"{written} is not resolved"));
        }

        return isWhole;
    }

    private static TypeAlias Alias(string name)
    {
        return new TypeAlias(name, "Probe", new Scope(null), null, new TypeAliasDeclarationNode());
    }

    private static QualifiedIdentifierNode Qualified(string written)
    {
        var parts = written.Split('.');
        return new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token(parts[0]), IDENTIFIERs = [.. parts.Skip(1).Select(BindingFragments.Token)] };
    }

    private static TypeReferenceNode Single(string written)
    {
        return new TypeReferenceNode { First = new NamedSingleTypeRefSingleTypeRefNode { Name = Qualified(written) } };
    }

    private static PatternNode TypePattern(string written)
    {
        var primary = new TypePatternPrimaryPatternNode { Type = Single(written), Name = BindingFragments.Token("bound") };
        return new PatternNode
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };
    }

    private static (ClassType Result, ClassType Ordinary, ClassType Owner) Projected(string space = "Standard", string name = "Result", int arity = 2)
    {
        var slots = arity == 1 ? "<>" : "<,>";
        var result = new ClassType($"{name}{slots}", space, new Scope(null), null, null);
        result.TypeParametersList.Add(new TypeParameter("T", 0, result.Scope, result) { ProjectedOwnership = OwnershipKind.Owned });
        if(arity == 2)
        {
            result.TypeParametersList.Add(new TypeParameter("E", 1, result.Scope, result));
        }

        var ordinary = new ClassType($"{name}ʹUnrestricted{slots}", space, result.Scope, null, null)
        { ProjectionSource = result, ProjectionMode = OwnershipKind.Unrestricted, IsUndisciplinedProjection = true };
        var owner = new ClassType($"{name}ʹOwned{slots}", space, result.Scope, null, null)
        { ProjectionSource = result, ProjectionMode = OwnershipKind.Owned, IsUndisciplinedProjection = true };
        result.UndisciplinedProjections.Add(OwnershipKind.Unrestricted, ordinary);
        result.UndisciplinedProjections.Add(OwnershipKind.Owned, owner);
        return (result, ordinary, owner);
    }

    private IMistType Argument(string name, ClassType result)
    {
        if(name.Contains("refined-", StringComparison.Ordinal))
        {
            var refined = new RefinedType(Argument(name[(name.IndexOf("refined-", StringComparison.Ordinal) + "refined-".Length)..], result), Node(), "Narrowed");
            return name.StartsWith("optional-", StringComparison.Ordinal) ? new UnionType([refined, shapes.Void]) : refined;
        }

        var value = new StructType("Amount", "Probe", null, null, new BodyTypeTypeDeclarationNode());
        value.Modifiers = value.Modifiers with { IsOwned = true, IsReadonly = name != "owned-struct" };
        if(name == "owned-struct")
        {
            value.FieldsList.Add(new Field("State", OwnedClass("State"), default, default) { DeclaringType = value });
        }

        var text = new ClassType("Text", "Probe", null, null, new BodyTypeTypeDeclarationNode());
        text.Modifiers = text.Modifiers with { IsReadonly = true, IsOwned = name == "owned-readonly-class" };
        var token = Class("Token");
        token.Modifiers = token.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        var relevant = Class("Signal");
        relevant.Modifiers = relevant.Modifiers with { Discipline = SubstructuralDiscipline.Relevant };
        var owned = new TypeParameter("U", 0, result.Scope, Class("Holder<>"));
        owned.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        return name switch
        {
            "readonly-struct" or "owned-struct" => value,
            "readonly-class" or "owned-readonly-class" => text,
            "optional-readonly-struct" => new UnionType([value, shapes.Void]),
            "void" => shapes.Void,
            "relevant-class" => relevant,
            "plain-parameter" => new TypeParameter("U", 0, result.Scope, Class("Holder<>")),
            "owned-parameter" => owned,
            "abstract" => new AbstractType("IShape", "Probe", new Scope(null), null, null),
            "enum" => Enum("Colour", shapes.Integer),
            "function" => shapes.Built.Interner.GetOrCreateFunctionType([shapes.Integer], shapes.Text),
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

    private ConstructedType Holder(IMistType payload)
    {
        var definition = new ClassType("Holder<>", "Standard", null, null, null);
        var parameter = new TypeParameter("T", 0, definition.Scope, definition);
        definition.TypeParametersList.Add(parameter);
        definition.FieldsList.Add(new Field("Payload", parameter, default, default));
        return shapes.Built.Interner.GetOrCreateConstructedType(definition, [payload]);
    }
}