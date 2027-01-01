using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DeclarationPredicateDecisionTests
{
    private readonly DeclarationFragments fragment = new();
    private ClassType Int => fragment.Built.Type("Int32");
    private ClassType Bool => fragment.Built.Type("Boolean");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Senior")]
    [InlineData("Letter")]
    [InlineData("Warm")]
    [InlineData("Yes")]
    [InlineData("NonEmpty")]
    [InlineData("Aged")]
    [InlineData("Denied")]
    [InlineData("Real")]
    [InlineData("LetterParameter")]
    [InlineData("Named")]
    [InlineData("Narrow")]
    [InlineData("unresolved")]
    public void OrderedAndEqualityPredicatesAreCompatible(string name)
    {
        var tone = Enum("Tone", Int);
        tone.MembersList.AddRange([new EnumMember("Low", false, Literal(Int, 1L)), new EnumMember("High", false, Literal(Int, 2L))]);
        var high = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), tone), "High", tone);
        var adult = RefinePattern(Int, Minimum(Int, Literal(Int, 18L)), "Adult");
        var letter = fragment.Built.Type("Char");
        var text = fragment.Built.Type("String");
        var real = fragment.Built.Type("Double");
        var narrow = fragment.Built.Type("Byte");
        Pattern predicate = name switch
        {
            "Senior" => Minimum(adult, Literal(Int, 65L)),
            "Letter" => new ConjunctionPattern(Node(), letter, [Minimum(letter, Literal(letter, 'a')),
                new ComparisonPattern(Node(), letter, ComparisonKind.LessThanOrEqual, Literal(letter, 'z'))]),
            "Warm" => Minimum(tone, high),
            "Yes" => Equal(Bool, Literal(Bool, true)),
            "NonEmpty" => new NegatedPattern(Node(), text, Equal(text, Literal(text, ""))),
            "Aged" => Minimum(adult, Literal(Int, 30L)),
            "Denied" => new NegatedPattern(Node(), Bool, Equal(Bool, Literal(Bool, false))),
            "Real" => Equal(real, Literal(real, 0.5)),
            "LetterParameter" => Equal(letter, Literal(letter, 'a')),
            "Named" => Equal(tone, high),
            "Narrow" => new NegatedPattern(Node(), narrow, Equal(narrow, Literal(Int, 300L))),
            "unresolved" => Minimum(ErrorType.Instance, Literal(Int, 3L)),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        Assert.Null(Comparability.Misordered(predicate));
        Assert.Null(Comparability.Mismatched(predicate, fragment.Built.Interner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void NestedComparisonOnAReadonlyStringFieldIsAdmitted()
    {
        var tagged = fragment.Struct("Tagged");
        tagged.Modifiers = Public with { IsReadonly = true };
        var text = fragment.Built.Type("String");
        var field = ReadonlyField(tagged, "Name", text);
        var comparison = new ComparisonPattern(Node(), text, ComparisonKind.GreaterThan, Literal(text, "m"));
        var read = new PropertySubpattern(Node(30), field.Name, comparison, text, new FieldResult(field, tagged, []));
        var predicate = new PropertyPattern(Node(), tagged, [read]);
        _ = fragment.Alias("Late", RefinePattern(tagged, predicate, "Late"), access: Accessibility.Internal);

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OrderedEnumBoundIsAdmittedOnAMethodParameter()
    {
        var tone = Enum("Tone", Int);
        tone.MembersList.AddRange([new EnumMember("Low", false, Literal(Int, 1L)), new EnumMember("High", false, Literal(Int, 2L))]);
        var high = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), tone), "High", tone);
        _ = Method(fragment.Class("Bounded"), "Loud", Int, RefinePattern(tone, Minimum(tone, high), null));

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void BoundsOnNumericParametersAndIndexerKeysAreAdmitted()
    {
        var owner = fragment.Class("Bounded");
        void bound(string name, string type, ComparisonKind kind, Expression value)
        {
            var input = fragment.Built.Type(type);
            _ = Method(owner, name, Int, RefinePattern(input, new ComparisonPattern(Node(), input, kind, value), null));
        }

        bound("Small", "Byte", ComparisonKind.LessThan, Literal(Int, 10L));
        bound("Wide", "UInt64", ComparisonKind.LessThanOrEqual, Literal(Int, 100L));
        bound("Money", "Decimal", ComparisonKind.GreaterThanOrEqual, Literal(Int, 0L));
        bound("Half", "Double", ComparisonKind.GreaterThan, Literal(fragment.Built.Type("Double"), 0.5));
        bound("Lower", "Char", ComparisonKind.GreaterThanOrEqual, Literal(fragment.Built.Type("Char"), 'a'));
        var key = RefinePattern(Int, Minimum(Int, Literal(Int, 0L)), null);
        owner.IndexersList.Add(new Indexer(Int, [new Parameter("i", key)], Public) { DeclaringType = owner, Getter = new PropertyAccessor() });

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void GenericParameterMayBeComparedForEqualityAndInequality()
    {
        var owner = fragment.Class("Ranged<>");
        var k = Parameter(owner, owner.Scope, "K");
        _ = Method(owner, "Same", Int, RefinePattern(k, Equal(k, Literal(Int, 18L)), null));
        _ = Method(owner, "Other", Int, RefinePattern(k, new NegatedPattern(Node(), k, Equal(k, Literal(Int, 18L))), null));

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Sized")]
    [InlineData("Flagged")]
    public void DependentParameterUsesItsDomain(string name)
    {
        var owner = fragment.Class(name + "<>");
        var sized = name == "Sized";
        var parameter = Parameter(owner, owner.Scope, sized ? "N" : "F");
        parameter.Domain = sized ? Int : Bool;
        parameter.IsDependent = true;
        parameter.Refinement = sized ? Minimum(Int, Literal(Int, 0L)) : Equal(Bool, Literal(Bool, true));
        var argument = sized ? new LiftedType(Int, 3L) : new LiftedType(Bool, true);
        fragment.Root = new NewExpression(Node(30), new ConstructedType(owner, [argument]), [], null, [], []);

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
        Assert.Empty(fragment.Run(new DefaultabilityAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PredicateOnNestedGettersIgnoresAnUnrelatedSetter()
    {
        var cork = fragment.Class("Cork");
        var width = Getter(cork, "Width", Int, new PropertyAccessor { IsAuto = true });
        var crock = fragment.Class("Crock");
        var top = Getter(crock, "Top", cork, new PropertyAccessor { IsAuto = true });
        _ = Getter(crock, "Size", Int, new PropertyAccessor { IsAuto = true }, new PropertyAccessor { IsAuto = true });
        var predicate = Read(top, Read(width, Below(3)));
        _ = fragment.Alias("Petite", RefinePattern(crock, predicate));

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ParameterBoundDoesNotReadThePropertyBeingAssigned()
    {
        var crock = fragment.Class("Crock");
        var size = Getter(crock, "Size", Int, new PropertyAccessor { IsAuto = true }, new PropertyAccessor { IsAuto = true });
        _ = fragment.Alias("Petite", crock);
        _ = fragment.Alias("Tiny", RefinePattern(Int, Below(3)));
        var sink = fragment.Class("Sink");
        var value = RefinePattern(Int, Below(3), null);
        var target = new MemberAccessExpression(Node(), Local(crock, "crock"), "Size", Int, member: new PropertyResult(size, crock, []));
        var input = Local(value, "size");
        sink.MethodsList.Add(new Method("Take", Int, [new Parameter("crock", crock), new Parameter("size", value)], Public with { IsStatic = true })
        {
            DeclaringType = sink,
            Body = Block(new ExpressionStatement(new AssignmentExpression(Node(), target, input, Int)), new ReturnStatement(input, Int)),
        });

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("auto-init")]
    [InlineData("computed-init")]
    [InlineData("twice")]
    [InlineData("expression")]
    [InlineData("chained")]
    [InlineData("array-length")]
    [InlineData("conditional")]
    [InlineData("intrinsic")]
    public void StableGetterMayBeReadInAPredicate(string shape)
    {
        var owner = fragment.Class(shape == "intrinsic" ? "Word" : "Crock");
        var size = ReadonlyField(owner, "size", Int);
        size.Initializer = Literal(Int, 1L);
        var read = new FieldReferenceExpression(Node(), size);
        var property = shape switch
        {
            "auto-init" => Getter(owner, "Size", Int, new PropertyAccessor { IsAuto = true }, new PropertyAccessor { IsAuto = true, IsInit = true }),
            "computed-init" => Getter(owner, "Size", Int, new PropertyAccessor { Body = Returning(read) }, new PropertyAccessor { IsInit = true, Body = Block() }),
            "twice" => Twice(owner, size),
            "expression" => Getter(owner, "Size", Int, new PropertyAccessor { ExpressionBody = read }),
            "chained" => Chained(owner),
            "array-length" => ArrayLength(owner),
            "conditional" => Conditional(owner, read),
            "intrinsic" => IntrinsicLength(owner),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        Pattern test = shape switch
        {
            "conditional" => Equal(Bool, Literal(Bool, false)),
            "intrinsic" => new ComparisonPattern(Node(), Int, ComparisonKind.GreaterThan, Literal(Int, 3L)),
            "twice" => Below(6),
            "array-length" => Below(9),
            _ => Below(3),
        };
        _ = fragment.Alias("Petite", RefinePattern(owner, Read(property, test)));

        Assert.Empty(fragment.Run(new DefaultabilityAnalyzer()));
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    private Property Twice(ClassType owner, Field size)
    {
        var getter = Getter(owner, "Size", Int, new PropertyAccessor { Body = Returning(new FieldReferenceExpression(Node(), size)) });
        var field = new MemberAccessExpression(Node(), new ThisExpression(Node(), owner), "size", Int, member: new FieldResult(size, owner, []));
        var sum = new BinaryExpression(Node(), new PropertyReferenceExpression(Node(), getter), BinaryOperatorKind.Add, field, Int);
        return Getter(owner, "Twice", Int, new PropertyAccessor { Body = Returning(sum) });
    }

    private Property Chained(ClassType owner)
    {
        var cork = fragment.Class("Cork");
        var top = ReadonlyField(owner, "top", cork);
        top.Initializer = new NewExpression(Node(), cork, [], null, [], []);
        var width = Getter(cork, "Width", Int, new PropertyAccessor { IsAuto = true });
        var read = new MemberAccessExpression(Node(), new FieldReferenceExpression(Node(), top), "Width", Int, member: new PropertyResult(width, cork, []));
        return Getter(owner, "Size", Int, new PropertyAccessor { Body = Returning(read) });
    }

    private Property ArrayLength(ClassType owner)
    {
        var definition = fragment.Built.Type("Array<,>");
        definition.Modifiers = Public with { IsIntrinsic = true };
        var array = new ConstructedType(definition, [Int, new LiftedType(Int, 3L)]);
        var cells = ReadonlyField(owner, "cells", array);
        cells.Initializer = new ArrayCreationExpression(Node(), Int, Literal(Int, 3L), array);
        var length = new MemberAccessExpression(Node(), new FieldReferenceExpression(Node(), cells), "Length", Int);
        return Getter(owner, "Size", Int, new PropertyAccessor { Body = Returning(length) });
    }

    private Property Conditional(ClassType owner, Expression read)
    {
        var condition = new BinaryExpression(Node(), read, BinaryOperatorKind.GreaterThan, Literal(Int, 2), Bool);
        var body = Block(new IfStatement(condition, Returning(Literal(Bool, true)), null), new ReturnStatement(Literal(Bool, false), Bool));
        return Getter(owner, "Big", Bool, new PropertyAccessor { Body = body });
    }

    private Property IntrinsicLength(ClassType owner)
    {
        owner.Modifiers = Public with { IsIntrinsic = true, IsReadonly = true };
        return Getter(owner, "Length", Int, new PropertyAccessor { IsAuto = true });
    }

    private static Field ReadonlyField(ConcreteType owner, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, Public with { IsReadonly = true }) { DeclaringType = owner, DeclarationNode = Node(15) };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Property Getter(ClassType owner, string name, IMistType type, PropertyAccessor getter, PropertyAccessor? setter = null)
    {
        var property = new Property(name, type, Public) { DeclaringType = owner, Getter = getter, Setter = setter, DeclarationNode = Node(20) };
        owner.PropertiesList.Add(property);
        return property;
    }

    private static PropertyPattern Read(Property property, Pattern test)
    {
        var owner = property.DeclaringType!;
        return new PropertyPattern(Node(), owner, [new PropertySubpattern(Node(30), property.Name, test, property.Type, new PropertyResult(property, owner, []))]);
    }

    private ComparisonPattern Below(long value)
    {
        return new ComparisonPattern(Node(), Int, ComparisonKind.LessThan, Literal(Int, value));
    }

    private static ComparisonPattern Minimum(IMistType type, Expression bound)
    {
        return new ComparisonPattern(Node(), type, ComparisonKind.GreaterThanOrEqual, bound);
    }

    private static ComparisonPattern Equal(IMistType type, Expression bound)
    {
        return new ComparisonPattern(Node(), type, ComparisonKind.Equal, bound);
    }
}