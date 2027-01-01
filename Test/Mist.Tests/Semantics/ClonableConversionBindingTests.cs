using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class ClonableConversionBindingTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Jaguar", null, false, "var entered = (Jaguar)tiger;", "tiger")]
    [InlineData("Jaguar", null, true, "var left = (Tiger)jaguar;", "jaguar")]
    [InlineData("IntCell", "Int32", false, "var enteredFromAConstruction = (IntCell)cell;", "cell")]
    [InlineData("IntCell", "Int32", true, "var leftForAConstruction = (Cell<int>)intCell;", "intCell")]
    [InlineData("Celled", "Int32", false, "var enteredAGenericNewtype = (Celled<int>)cell;", "cell")]
    [InlineData("Celled", "String", false, """var enteredAtAnotherInstance = (Celled<string>)new Cell<string>("s");""", null)]
    [InlineData("Celled", "String", true, "var leftAGenericNewtype = (Cell<string>)celled;", "celled")]
    [InlineData("Chain", null, false, "var aSelfTypedSlotClonedConditionally = (Chain)link;", "link")]
    [InlineData("Chain", null, true, "var aSelfTypedSlotClonedConditionallyBack = (Link)new Chain(1, void);", null)]
    [InlineData("Twig", "Int32", false, "var aSelfTypedSlotClonedUnderAPattern = (Twig<int>)branch;", "branch")]
    [InlineData("Twig", "Int32", true, "var aSelfTypedSlotClonedUnderAPatternBack = (Branch<int>)new Twig<int>(1, void);", null)]
    [InlineData("Step", null, false, "var aReadonlySourceWhoseCopyDoesNotHold = (Step)rung;", "rung")]
    [InlineData("Step", null, true, "var aReadonlySourceWhoseCopyDoesNotHoldBack = (Rung)step;", "step")]
    public void AClosedCastRecordsTheCorrectSidesOwnCopy(string family, string? argument, bool toSource, string statement, string? variable)
    {
        var f = new BindingFragments();
        var fixture = WrittenClone(f, family, argument);
        var (source, clone) = SignatureCopies(fixture);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        Assert.Null(fixture.Clone.UnheldCopy);
        var expectedOperand = toSource ? fixture.CloneType : fixture.SourceType;
        var constructor = variable is null ? Assert.Single((toSource ? fixture.Clone : fixture.Source).ConstructorsList) : null;
        var local = variable is null ? null : BindOriginalOperand(f, variable, expectedOperand).Local;

        var declaration = BindLocal(f, statement);
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);

        Assert.Equal(expectedOperand.FullyQualifiedName, cast.Operand.Type.FullyQualifiedName);
        if(local is not null)
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        }
        else
        {
            var created = Assert.IsType<NewExpression>(cast.Operand);
            Assert.Same(constructor, created.Constructor);
            Assert.Same(expectedOperand, created.Type);
            Assert.Empty(created.Initializer);
            if(family == "Celled")
            {
                var word = f.Built.Type("String");
                var argumentValue = Assert.IsType<LiteralExpression>(Assert.Single(created.Arguments));
                Assert.Same(word, argumentValue.Type);
                Assert.Equal("s", argumentValue.Value);
                Assert.Same(word, Assert.Single(created.ParameterTypes!));
            }
            else
            {
                var integer = f.Built.Type("Int32");
                var optional = f.Built.Interner.GetOrCreateUnionType([expectedOperand, f.Built.Type("Void")]);
                Assert.Collection(created.Arguments,
                    value =>
                    {
                        var literal = Assert.IsType<LiteralExpression>(value);
                        Assert.Same(integer, literal.Type);
                        Assert.Equal(1, literal.Value);
                    },
                    value =>
                    {
                        var absent = Assert.IsType<VoidLiteralExpression>(value);
                        Assert.Equal(VoidReading.Absence, absent.Reading);
                        Assert.Same(optional, absent.Type);
                    });
                Assert.Equal(new[] { integer, optional }, created.ParameterTypes);
            }
        }

        Assert.Same(toSource ? source : clone, cast.Operator?.ClonesThrough);
        var expectedResult = toSource ? fixture.SourceType : fixture.CloneType;
        Assert.Equal(expectedResult.FullyQualifiedName, cast.Type.FullyQualifiedName);
        Assert.Same(cast.Type, declaration.Local.Type);
        Assert.Equal(expectedOperand.FullyQualifiedName, cast.ParameterType?.FullyQualifiedName);
        Assert.True(cast.Operator!.IsCalled);
        Assert.False(cast.Operator.IsImplicit);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "var fromAnotherInstance = (Celled<string>)cell;", "cell")]
    [InlineData(true, "var toAnotherInstance = (Cell<int>)celled;", "celled")]
    public void ConversionSelectionKeepsDifferentSourceArgumentsDistinct(bool toSource, string statement, string variable)
    {
        var f = new BindingFragments();
        var fixture = WrittenClone(f, "Celled", "String");
        var (_, cloneCopy) = SignatureCopies(fixture);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        var integers = fixture.Close(fixture.Source, "Int32");
        var operand = toSource ? fixture.CloneType : integers;
        var target = toSource ? integers : fixture.CloneType;
        var local = BindOriginalOperand(f, variable, operand).Local;
        var cast = Assert.IsType<CastExpression>(BindLocal(f, statement).Initializer);

        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(operand, cast.Operand.Type);
        Assert.Equal(target.FullyQualifiedName, cast.TargetType.FullyQualifiedName);
        if(toSource)
        {
            Assert.Null(cast.Operator);
        }
        else
        {
            Assert.Same(cloneCopy, cast.Operator?.ClonesThrough);
            Assert.Equal(fixture.SourceType.FullyQualifiedName, cast.ParameterType?.FullyQualifiedName);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Jaguar", null, false, "Jaguar withoutACast = tiger;", "tiger")]
    [InlineData("Celled", "Int32", false, "Celled<int> genericWithoutACast = cell;", "cell")]
    [InlineData("Step", null, true, "Rung aReadonlySourceNoLongerLeavesImplicitly = step;", "step")]
    public void AnExplicitConversionLeavesTheWrittenImplicitCopyUnconverted(
        string family, string? closing, bool toSource, string statement, string variable)
    {
        var f = new BindingFragments();
        var fixture = WrittenClone(f, family, closing);
        _ = SignatureCopies(fixture);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        var operand = toSource ? fixture.CloneType : fixture.SourceType;
        var destination = toSource ? fixture.SourceType : fixture.CloneType;
        var local = BindOriginalOperand(f, variable, operand).Local;
        var declaration = BindLocal(f, statement);

        Assert.Equal(destination.FullyQualifiedName, declaration.Local.Type.FullyQualifiedName);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(declaration.Initializer).Local);
        Assert.Same(operand, declaration.Initializer!.Type);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Actor", "var noCopy = (Actor)entity;", "entity", false)]
    [InlineData("Actor", "var noCopyBack = (Entity)new Actor();", null, true)]
    [InlineData("Margay", "var inheritedCopyOnly = (Margay)ocelot;", "ocelot", false)]
    public void AWrittenCastHasNoSelectedCopyWhenTheSourceLacksItsOwn(
        string family, string statement, string? variable, bool toSource)
    {
        var f = new BindingFragments();
        var fixture = WrittenClone(f, family);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        var target = toSource ? fixture.Source : fixture.Clone;
        var operand = toSource ? fixture.Clone : fixture.Source;
        var constructor = variable is null ? Assert.Single(fixture.Clone.ConstructorsList) : null;
        var local = variable is null ? null : BindOriginalOperand(f, variable, operand).Local;

        var cast = Assert.IsType<CastExpression>(BindLocal(f, statement).Initializer);
        Assert.Same(target, cast.TargetType);
        Assert.Same(operand, cast.Operand.Type);
        if(local is null)
        {
            var created = Assert.IsType<NewExpression>(cast.Operand);
            Assert.Same(constructor, created.Constructor);
            Assert.Empty(created.Arguments);
            Assert.Empty(created.ParameterTypes!);
            Assert.Empty(created.Initializer);
        }
        else
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        }

        Assert.Null(cast.Operator);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Actor")]
    [InlineData("Margay")]
    public void NoOwnCopyProducesNoConversionOperators(string family)
    {
        var fixture = new ClonableCastModel(family);
        if(fixture.Source.BaseType is ClassType parent)
        {
            _ = DeclareCopy(parent, fixture.Built, "{ return this; }");
        }

        NewtypeConversions.Synthesize(fixture.Clone, fixture.Built.Interner);

        Assert.Empty(fixture.Clone.CastOperatorsList);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastToAConstructedSource_RunsItsCloneWithTheArgumentsInPlace()
    {
        var f = new BindingFragments();
        var fixture = WrittenClone(f, "IntCell", "Int32");
        var clone = fixture.Clone;
        Assert.Same(fixture.SourceType, clone.CloneSourceType);

        var sourceType = OwnType(fixture.Source, f.Built);
        var integer = f.Built.Type("Int32");
        var counter = Assert.Single(fixture.Source.FieldsList, field => field.Name == "made");
        var content = Assert.Single(clone.FieldsList, field => field.Name == "content");
        var constructor = Assert.Single(fixture.Source.ConstructorsList);
        Assert.Same(Assert.Single(fixture.Source.TypeParametersList), Assert.Single(constructor.ParametersList).Type);
        var copyMethod = Assert.Single(fixture.Source.MethodsList, method => method.Name == "Clone");
        Assert.Same(sourceType, copyMethod.ReturnType);
        NewtypeConversions.Synthesize(clone, f.Built.Interner);
        NewtypeConversions.Bind(clone, f.Builder);

        var input = BindLocal(f, "var intCell = new IntCell(2);");
        var cast = Assert.IsType<CastExpression>(BindLocal(f, "var leftForAConstruction = (Cell<int>)intCell;").Initializer);
        var conversion = Assert.IsType<CastOperator>(cast.Operator);
        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(copyMethod, conversion.ClonesThrough);
        Assert.Null(conversion.BindingFailure);
        Assert.Same(fixture.SourceType, conversion.TargetType);
        Assert.Same(fixture.SourceType, cast.Type);
        Assert.Same(clone, cast.ParameterType);

        var body = conversion.Body!;
        var increment = Assert.IsType<AssignmentExpression>(Assert.IsType<ExpressionStatement>(body.Statements[0]).Expression);
        Assert.Same(counter, Assert.IsType<FieldReferenceExpression>(increment.Target).Field);
        var returned = Assert.IsType<ReturnStatement>(body.Statements[1]);
        var copy = Assert.IsType<NewExpression>(returned.Value);
        Assert.Same(fixture.SourceType, copy.Type);
        Assert.Same(constructor, copy.Constructor);
        Assert.Same(integer, Assert.Single(copy.ParameterTypes!));
        Assert.Same(content, Assert.IsType<FieldReferenceExpression>(Assert.Single(copy.Arguments)).Field);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Chain", false)]
    [InlineData("Chain", true)]
    [InlineData("Twig", false)]
    [InlineData("Twig", true)]
    [InlineData("Step", false)]
    [InlineData("Step", true)]
    public void ACloneOfTheOperandWithinAConversionUsesThatConversion(string family, bool toSource)
    {
        var f = new BindingFragments();
        var pattern = family == "Twig";
        var fixture = WrittenClone(f, family, pattern ? "Int32" : null);
        var source = fixture.Source;
        var clone = fixture.Clone;
        var sourceMethod = Assert.Single(source.MethodsList, method => method.Name == "Clone");
        var cloneMethod = Assert.Single(clone.MethodsList, method => method.Name == "Clone");
        var sourceNext = optional(OwnType(source, f.Built));
        var cloneNext = optional(OwnType(clone, f.Built));
        NewtypeConversions.Synthesize(clone, f.Built.Interner);
        NewtypeConversions.Bind(clone, f.Builder);
        var into = Assert.Single(clone.CastOperatorsList, operation => operation.ClonesThrough == (toSource ? sourceMethod : cloneMethod));

        Assert.Null(into.BindingFailure);
        var returns = pattern
            ? Assert.IsType<ReturnStatement>(Assert.Single(Assert.IsType<IfStatement>(into.Body!.Statements[0]).ThenBranch.Statements))
            : Assert.IsType<ReturnStatement>(Assert.Single(into.Body!.Statements));
        var construction = Assert.IsType<NewExpression>(returns.Value);
        var cast = Assert.IsType<CastExpression>(construction.Arguments[1]);
        Assert.Same(into, cast.Operator);
        Assert.Equal(!pattern, cast.IsConditional);
        Assert.Same(into.TargetType, cast.TargetType);

        var operandType = toSource ? clone : source;
        var destination = toSource ? source : clone;
        Assert.Same(Assert.Single(destination.ConstructorsList), construction.Constructor);
        Assert.Same(into.TargetType, construction.Type);
        Assert.Equal(2, construction.Arguments.Count);
        var itemRead = Assert.IsType<MemberAccessExpression>(construction.Arguments[0]);
        Assert.Equal("Item", itemRead.MemberName);
        Assert.Same(into.SourceParameter.Type, Assert.IsType<ThisExpression>(itemRead.Receiver).Type);
        Assert.Same(into.SourceParameter.Type, cast.ParameterType);

        if(family == "Chain")
        {
            var next = Assert.IsType<MemberAccessExpression>(cast.Operand);
            Assert.Same(operandType.FieldsList.Single(field => field.Name == "Next"), Assert.IsType<FieldResult>(next.Member).Field);
            Assert.Same(operandType.FieldsList.Single(field => field.Name == "Item"), Assert.IsType<FieldResult>(itemRead.Member).Field);
            Assert.Same(operandType, Assert.IsType<ThisExpression>(next.Receiver).Type);
            Assert.Same(toSource ? cloneNext : sourceNext, next.Type);
            Assert.Same(toSource ? sourceNext : cloneNext, cast.Type);
            Assert.Equal(new[] { f.Built.Type("Int32"), toSource ? sourceNext : cloneNext }, construction.ParameterTypes);
        }

        if(family == "Step")
        {
            var next = Assert.IsType<MemberAccessExpression>(cast.Operand);
            var property = Assert.IsType<PropertyResult>(next.Member).Property;
            Assert.Same(operandType.PropertiesList.Single(slot => slot.Name == "Next"), property);
            Assert.Same(operandType, Assert.IsType<ThisExpression>(next.Receiver).Type);
            Assert.Same(operandType, OptionalUnion.InnerType(next.Type));
            Assert.Same(into.TargetType, OptionalUnion.InnerType(cast.Type));
        }

        IMistType optional(IMistType type)
        {
            return f.Built.Interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "var renamedField = (Puma)lion;", "lion")]
    [InlineData(true, "var renamedFieldBack = (Lion)puma;", "puma")]
    public void ACopyBodyRetainsTheRenamedMateDestination(bool toSource, string statement, string variable)
    {
        var f = new BindingFragments();
        var fixture = WrittenClone(f, "Puma");
        var result = toSource ? fixture.Source : fixture.Clone;
        var operand = toSource ? fixture.Clone : fixture.Source;
        var (sourceClone, renamedClone) = SignatureCopies(fixture);
        NewtypeConversions.Synthesize(fixture.Clone, f.Built.Interner);
        NewtypeConversions.Bind(fixture.Clone, f.Builder);
        var called = Assert.Single(fixture.Clone.CastOperatorsList, cast => cast.ClonesThrough == (toSource ? sourceClone : renamedClone));

        var local = BindOriginalOperand(f, variable, operand).Local;
        var cast = Assert.IsType<CastExpression>(BindLocal(f, statement).Initializer);
        Assert.Same(called, cast.Operator);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(result, cast.TargetType);
        Assert.Null(called.BindingFailure);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(called.Body!.Statements));
        var creation = Assert.IsType<NewExpression>(returned.Value);
        var assignment = Assert.Single(creation.Initializer);
        Assert.Same(result, Assert.IsType<FieldResult>(assignment.Member).Field.DeclaringType);
        Assert.Same(operand, Assert.IsType<FieldReferenceExpression>(assignment.Value).Field.DeclaringType);
        Assert.Same(f.Built.Interner.GetOrCreateUnionType([result, f.Built.Type("Void")]), assignment.TargetType);
    }

    private static LocalDeclarationStatement BindOriginalOperand(BindingFragments f, string variable, IMistType expectedType)
    {
        (string Statement, string? Absence, object? Literal) written = variable switch
        {
            "tiger" => ("""var tiger = new Tiger("Shere", 3);""", null, "Shere"),
            "jaguar" => ("""var jaguar = new Jaguar("Bagheera", 4);""", null, "Bagheera"),
            "lion" => ("var lion = new Lion();", null, null),
            "puma" => ("var puma = new Puma();", null, null),
            "ocelot" => ("var ocelot = new Ocelot();", null, null),
            "entity" => ("var entity = new Entity();", null, null),
            "cell" => ("var cell = new Cell<int>(1);", null, 1),
            "intCell" => ("var intCell = new IntCell(2);", null, 2),
            "celled" => ("""var celled = new Celled<string>("c");""", null, "c"),
            "link" => ("var link = new Link(1, noLink);", "Link? noLink = void;", 1),
            "branch" => ("var branch = new Branch<int>(1, noBranch);", "Branch<int>? noBranch = void;", 1),
            "rung" => ("var rung = new Rung(1, noRung);", "Rung? noRung = void;", 1),
            "step" => ("var step = new Step(1, void);", null, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(variable)),
        };
        var (statement, absence, literal) = written;
        var none = absence is null ? null : BindLocal(f, absence);
        var local = BindLocal(f, statement);
        var construction = Assert.IsType<NewExpression>(local.Initializer);
        var type = Assert.IsAssignableFrom<ConcreteType>((expectedType as ConstructedType)?.Definition ?? expectedType);
        Assert.Same(expectedType, local.Local.Type);
        Assert.Same(expectedType, construction.Type);
        Assert.Same(Assert.Single(type.ConstructorsList), construction.Constructor);

        if(literal is not null)
        {
            var first = Assert.IsType<LiteralExpression>(construction.Arguments[0]);
            Assert.Same(literal is string ? f.Built.Type("String") : f.Built.Type("Int32"), first.Type);
            Assert.Equal(literal, first.Value);
        }
        else
        {
            Assert.Empty(construction.Arguments);
        }

        if(none is not null)
        {
            Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(none.Initializer).Reading);
            Assert.Same(expectedType, OptionalUnion.InnerType(none.Local.Type));
            Assert.Same(none.Local, Assert.IsType<LocalReferenceExpression>(construction.Arguments[1]).Local);
        }

        if(variable is "tiger" or "jaguar")
        {
            var stripes = Assert.IsType<LiteralExpression>(construction.Arguments[1]);
            Assert.Same(f.Built.Type("Int32"), stripes.Type);
            Assert.Equal(variable == "tiger" ? 3 : 4, stripes.Value);
        }
        else if(variable == "step")
        {
            var absent = Assert.IsType<VoidLiteralExpression>(construction.Arguments[1]);
            Assert.Equal(VoidReading.Absence, absent.Reading);
            Assert.Same(expectedType, OptionalUnion.InnerType(absent.Type));
        }

        return local;
    }

    private static LocalDeclarationStatement BindLocal(BindingFragments f, string statement)
    {
        var bound = StatementBinder.BindStatement(ParsedSyntax.Statement(statement), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return Assert.IsType<LocalDeclarationStatement>(bound);
    }

    private static (Method Source, Method Clone) SignatureCopies(ClonableCastModel fixture)
    {
        return (Assert.Single(fixture.Source.MethodsList, method => method.Name == "Clone"),
            Assert.Single(fixture.Clone.MethodsList, method => method.Name == "Clone"));
    }

    private static Method DeclareCopy(ClassType owner, HandBuiltModel model, string body)
    {
        var syntax = Assert.IsType<BlockStatementStatementNode>(ParsedSyntax.Statement(body));
        var self = OwnType(owner, model);
        var clonable = new AbstractType("IClonable<>", "Standard", null, null, null);
        owner.BaseAbstractTypes.Add(model.Interner.GetOrCreateConstructedType(clonable, [self]));
        var method = new Method("Clone", self, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = new Block(syntax.BlockStatement),
            DeclarationNode = syntax,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static IMistType OwnType(ClassType type, HandBuiltModel model)
    {
        return type.TypeParametersList.Count == 0 ? type : model.Interner.GetOrCreateConstructedType(type, type.TypeParametersList);
    }

}