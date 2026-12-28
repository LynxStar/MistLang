using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DeclarationConstraintDecisionTests
{
    private readonly DeclarationFragments fragment = new();
    private ClassType Int => fragment.Built.Type("Int32");
    private ClassType Text => fragment.Built.Type("String");
    private ConstraintClosureRegistry Registry => fragment.Built.Model.ConstructorConstraintClosures;

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("readonly-int")]
    [InlineData("readonly-class")]
    [InlineData("mutable")]
    [InlineData("new-int")]
    [InlineData("new-empty")]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("affine")]
    [InlineData("shape")]
    [InlineData("default-pair")]
    [InlineData("default-int")]
    [InlineData("unresolved")]
    public void OrdinaryClosingIsAdmitted(string shape)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        Int.Modifiers = Public with { IsReadonly = true, IsIntrinsic = true };
        (IMistType Type, TypeParameterConstraint Constraint) input = shape switch
        {
            "readonly-int" => (Int, new KeywordConstraint(TypeParameterConstraintKind.Readonly)),
            "readonly-class" => (Frozen(), new KeywordConstraint(TypeParameterConstraintKind.Readonly)),
            "mutable" => (Class("Mutable"), new KeywordConstraint(TypeParameterConstraintKind.Mutable)),
            "new-int" => (HasIntCtor(), new ConstructorConstraint([Int])),
            "new-empty" => (Class("Mutable"), new ConstructorConstraint([])),
            "class" => (Class("Mutable"), new KeywordConstraint(TypeParameterConstraintKind.Class)),
            "struct" => (Struct("SomeStruct"), new KeywordConstraint(TypeParameterConstraintKind.Struct)),
            "affine" => (Token(), new KeywordConstraint(TypeParameterConstraintKind.Affine)),
            "shape" => Shape(),
            "default-pair" => (Pair(), new KeywordConstraint(TypeParameterConstraintKind.Default)),
            "default-int" => (Int, new KeywordConstraint(TypeParameterConstraintKind.Default)),
            "unresolved" => (ErrorType.Instance, new KeywordConstraint(TypeParameterConstraintKind.Readonly)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var closing = new TypeArgumentClosing(parameter, input.Type, Node(), TypeSubstitution.Empty.With(parameter, input.Type));

        Assert.Null(ConstraintAnalyzer.Decide(closing, input.Constraint, fragment.Built.Interner, fragment.Built.Model.Clones));
    }

    private static ClassType Frozen()
    {
        var frozen = Class("Frozen");
        frozen.Modifiers = Public with { IsReadonly = true };
        return frozen;
    }

    private static ClassType Token()
    {
        var token = Class("Token");
        token.Modifiers = Public with { IsOwned = true, Discipline = SubstructuralDiscipline.Linear };
        return token;
    }

    private ClassType HasIntCtor()
    {
        var type = Class("HasIntCtor");
        _ = GenericDefaultShapes.Constructor(type, Int);
        return type;
    }

    private StructType Pair()
    {
        var pair = Struct("Pair");
        _ = GenericDefaultShapes.Slot(pair, "a", Int, Literal(Int, 1));
        _ = GenericDefaultShapes.Slot(pair, "b", Int, Literal(Int, 2));
        return pair;
    }

    private (IMistType, TypeParameterConstraint) Shape()
    {
        var shape = fragment.Abstract("IShape");
        var square = Class("Square");
        square.BaseAbstractTypes.Add(shape);
        return (square, new TypeConstraint(shape));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void MutableArgumentViolatesReadonlyOnce()
    {
        var needs = fragment.Class("NeedsReadonly<>");
        Parameter(needs, needs.Scope, "T").ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Readonly));
        Registry.RecordType(needs, [fragment.Class("Mutable")], Node(50));

        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        Check("'readonly' constraint on type parameter 'T'");
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("construction", "Score", null)]
    [InlineData("declared-and-constructed", "Score", null)]
    [InlineData("base", "Score", null)]
    [InlineData("pack", "Score", null)]
    [InlineData("construction", "Grade", "'IRank<Grade>' constraint on type parameter 'T'")]
    [InlineData("base", "Grade", "'IRank<Grade>' constraint on type parameter 'T'")]
    [InlineData("pack", "Grade", "'IRank<Grade>' constraint on type parameter 'Ts'")]
    public void RecursiveBoundUsesEachActualArgument(string site, string name, string? expected)
    {
        var (rank, score, grade) = Rankings();
        var argument = name == "Grade" ? grade : score;
        var pack = site == "pack";
        var owner = fragment.Class(pack ? "Row<>" : "Sorted<>");
        var parameter = Parameter(owner, owner.Scope, pack ? "Ts" : "T");
        parameter.ConstraintsList.Add(new TypeConstraint(new ConstructedType(rank, [parameter])));
        var at = Node(50);
        if(site == "base")
        {
            var board = fragment.Class("Board");
            board.BaseType = new ConstructedType(owner, [argument]);
            Registry.MarkSite(at, ClosingSite.ImplementsList, board);
            Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
        }
        else if(site == "declared-and-constructed")
        {
            Registry.RecordType(owner, [argument], Node(30));
        }

        if(pack)
        {
            parameter.PackKind = TypePackKind.Unbracketed;
        }

        Registry.RecordType(owner, [pack ? Pack(score, argument) : argument], at);
        Check(expected);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("qualified-parameter", "Score", null)]
    [InlineData("inherited-construction", "Score", null)]
    [InlineData("inherited-parameter", "Score", null)]
    [InlineData("qualified-parameter", "Grade", "'IRank<Grade>' constraint on type parameter 'U'")]
    [InlineData("inherited-construction", "Grade", "'IRank<Grade>' constraint on type parameter 'U'")]
    [InlineData("inherited-parameter", "Grade", "'IRank<Grade>' constraint on type parameter 'U'")]
    public void NestedBoundUsesTheEnclosingArgument(string site, string name, string? expected)
    {
        var (rank, score, grade) = Rankings();
        var hive = fragment.Class("Hive<>");
        var outer = Parameter(hive, hive.Scope, "T");
        var cell = fragment.Class("Cell<>", hive);
        var inner = Parameter(cell, cell.Scope, "U");
        inner.ConstraintsList.Add(new TypeConstraint(new ConstructedType(rank, [outer])));
        var enclosing = new ConstructedType(hive, [name == "Grade" ? grade : score]);
        var owner = fragment.Class(site == "qualified-parameter" ? "Taker" : "Swarm");
        if(site != "qualified-parameter")
        {
            owner.BaseType = enclosing;
        }

        var method = site == "inherited-construction"
            ? Method(owner, "Make", Int)
            : Method(owner, "Take", Int, new ConstructedType(cell, [score], enclosing));
        Registry.RecordType(cell, [score], Node(50), enclosing, method.Scope);

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
        Assert.Empty(fragment.Run(new AccessibilityAnalyzer()));
        Check(expected);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, null)]
    [InlineData(false, "'Dog' constraint on type parameter 'U'")]
    public void SiblingIsTheRequiredBase(bool derived, string? expected)
    {
        var animal = fragment.Class("Animal");
        var dog = fragment.Class("Dog");
        dog.BaseType = animal;
        var kin = fragment.Class("Kin<,>");
        var t = Parameter(kin, kin.Scope, "T");
        Parameter(kin, kin.Scope, "U").ConstraintsList.Add(new TypeConstraint(t));
        Registry.RecordType(kin, derived ? [animal, dog] : [dog, animal], Node(50));

        Check(expected);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("int", null)]
    [InlineData("string", "'new(string)' constraint on type parameter 'T'")]
    [InlineData("failed", null)]
    public void ConstructorSignatureUsesTheSiblingArgument(string signature, string? expected)
    {
        var widget = fragment.Class("Widget");
        _ = GenericDefaultShapes.Constructor(widget, Int);
        var factory = fragment.Class("Factory<,>");
        var t = Parameter(factory, factory.Scope, "T");
        var a = Parameter(factory, factory.Scope, "A");
        t.ConstraintsList.Add(new ConstructorConstraint([a]));
        IMistType type = signature switch { "int" => Int, "string" => Text, _ => ErrorType.Instance };
        Registry.RecordType(factory, [widget, type], Node(50));

        Check(expected, "MIST0179");
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Link", "string", null)]
    [InlineData("Link", "int", "'IKeyed<int>' constraint on type parameter 'V'")]
    [InlineData("Link", "failed", null)]
    [InlineData("Keys", "string", null)]
    [InlineData("Keys", "int", "'IKeyed<int>' constraint on type parameter 'Vs'")]
    [InlineData("Tie", "string", null)]
    [InlineData("Tie", "int", "'IKeyed<int>' constraint on type parameter 'V'")]
    [InlineData("Tie", "failed", null)]
    public void KeyedBoundUsesTheSiblingInsideTheConstruction(string use, string key, string? expected)
    {
        var keyed = fragment.Abstract("IKeyed<>");
        _ = Parameter(keyed, keyed.Scope, "K");
        var badge = fragment.Class("Badge");
        badge.BaseAbstractTypes.Add(new ConstructedType(keyed, [Text]));
        IMistType argument = key switch { "int" => Int, "string" => Text, _ => ErrorType.Instance };
        var pack = use == "Keys";
        var owner = fragment.Class(use == "Tie" ? "Ranks" : use + "<,>");
        var method = use == "Tie" ? StaticMethod(owner, "Tie") : null;
        IHasTypeParameters target = method is null ? owner : method;
        var k = Parameter(target, owner.Scope, "K");
        var v = Parameter(target, owner.Scope, pack ? "Vs" : "V");
        v.ConstraintsList.Add(new TypeConstraint(new ConstructedType(keyed, [k])));
        if(method is not null)
        {
            k.DeclaringMethod = v.DeclaringMethod = method;
            method.ParametersList.AddRange([new Parameter("key", k), new Parameter("value", v)]);
            Registry.RecordMethod(method, [argument, badge], TypeSubstitution.ForParameters([k, v], [argument, badge]), Node(50));
            if(key != "failed")
            {
                Registry.RecordMethod(method, [argument, badge], TypeSubstitution.Empty.With(k, argument).With(v, badge), Node(70));
                CheckPair(expected);
                return;
            }
        }
        else
        {
            IMistType value = badge;
            if(pack)
            {
                v.PackKind = TypePackKind.Unbracketed;
                value = key == "string" ? Pack(badge, badge) : Pack(badge);
            }

            Registry.RecordType(owner, [argument, value], Node(50));
        }

        Check(expected);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Sides", "Square", null)]
    [InlineData("Sides", "Mutable", "'IShape' constraint on type parameter 'T'")]
    [InlineData("Pick", "Score", null)]
    [InlineData("Pick", "Grade", "'IRank<Grade>' constraint on type parameter 'T'")]
    [InlineData("PickGroup", "Score", null)]
    [InlineData("PickGroup", "Grade", "'IRank<Grade>' constraint on type parameter 'T'")]
    public void MethodClosingChecksTheSelectedTypeArgument(string name, string argument, string? expected)
    {
        var owner = fragment.Class(name == "Sides" ? "Shapes" : "Ranks");
        var method = StaticMethod(owner, name == "Sides" ? "Sides" : "Pick");
        var t = Parameter(method, owner.Scope, "T");
        t.DeclaringMethod = method;
        method.ParametersList.Add(new Parameter("value", t));
        ClassType chosen;
        if(name == "Sides")
        {
            var shape = fragment.Abstract("IShape");
            chosen = fragment.Class(argument);
            if(argument == "Square")
            {
                chosen.BaseAbstractTypes.Add(shape);
            }

            t.ConstraintsList.Add(new TypeConstraint(shape));
        }
        else
        {
            var (rank, score, grade) = Rankings();
            chosen = argument == "Score" ? score : grade;
            t.ConstraintsList.Add(new TypeConstraint(new ConstructedType(rank, [t])));
        }

        var at = Node(50);
        if(name != "Pick")
        {
            fragment.Root = Group(at, method, chosen, new TypeReferenceExpression(Node(), owner));
        }

        Registry.RecordMethod(method, [chosen], TypeSubstitution.Empty.With(t, chosen), at);
        Check(expected);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Shelf", "Animal", "Dog", null)]
    [InlineData("Shelf", "Dog", "Animal", "'Dog' constraint on type parameter 'U'")]
    [InlineData("ShelfGroup", "Animal", "Dog", null)]
    [InlineData("ShelfGroup", "Dog", "Animal", "'Dog' constraint on type parameter 'U'")]
    [InlineData("Rack", "Animal", "Dog", null)]
    [InlineData("Rack", "Animal", "Score", "'Animal' constraint on type parameter 'U'")]
    [InlineData("Tray", "Animal", "Dog", null)]
    [InlineData("Tray", "Dog", "Animal", "'Dog' constraint on type parameter 'U'")]
    public void PutUsesTheReceiverOrExtensionArgument(string owner, string bound, string item, string? expected)
    {
        var animal = fragment.Class("Animal");
        var dog = fragment.Class("Dog");
        dog.BaseType = animal;
        var required = bound == "Dog" ? dog : animal;
        var given = item switch { "Dog" => dog, "Animal" => animal, _ => fragment.Class(item) };
        var container = fragment.Class(owner == "Tray" ? "Tray<>" : "Shelf<>");
        var t = Parameter(container, container.Scope, "T");
        var receiver = new ConstructedType(container, [required]);
        var closing = TypeSubstitution.ForReceiver(receiver);
        Method put;
        if(owner == "Tray")
        {
            var block = new ExtensionBlock("self", "Refusal", new Scope(null), null);
            t = Parameter(block, block.Scope, "T");
            block.ResolvedReceiverType = new ConstructedType(container, [t]);
            put = new Method("Put", Int, [], Public) { ClosedBlock = block, BlockClosing = TypeSubstitution.Empty.With(t, required) };
            closing = TypeSubstitution.Empty;
        }
        else
        {
            put = Method(container, "Put", Int);
            if(owner == "Rack")
            {
                var rack = fragment.Class("Rack");
                rack.BaseType = receiver;
                Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
                closing = TypeSubstitution.ForPath(null, [receiver], fragment.Built.Interner);
            }
        }

        var u = Parameter(put, container.Scope, "U");
        u.DeclaringMethod = put;
        u.ConstraintsList.Add(new TypeConstraint(t));
        put.ParametersList.Add(new Parameter("item", u));
        var at = Node(50);
        if(owner == "ShelfGroup")
        {
            fragment.Root = Group(at, put, given, HandBuiltRefinements.Local(receiver));
        }

        Registry.RecordMethod(put, [given], closing.With(u, given), at);
        if(owner == "Shelf")
        {
            Registry.RecordMethod(put, [given], closing.Extend(TypeSubstitution.ForParameters([u], [given])), Node(70));
            CheckPair(expected);
            return;
        }

        Check(expected);
    }

    private Method StaticMethod(ClassType owner, string name)
    {
        var method = new Method(name, Int, [], Public with { IsStatic = true }) { DeclaringType = owner, DeclarationNode = Node(20) };
        owner.MethodsList.Add(method);
        return method;
    }

    private FunctionReferenceExpression Group(Storm.Runtime.SyntaxNode at, Method method, IMistType argument, Expression receiver)
    {
        return new FunctionReferenceExpression(at, receiver, method, new FunctionType([argument], Int))
        {
            TypeArguments = [argument],
            ClosedParameterTypes = [argument],
            ClosedReturnType = Int,
        };
    }

    private (AbstractType Rank, ClassType Score, ClassType Grade) Rankings()
    {
        var rank = fragment.Abstract("IRank<>");
        _ = Parameter(rank, rank.Scope, "T");
        var score = fragment.Class("Score");
        var grade = fragment.Class("Grade");
        var ranking = new ConstructedType(rank, [score]);
        score.BaseAbstractTypes.Add(ranking);
        grade.BaseAbstractTypes.Add(ranking);
        return (rank, score, grade);
    }

    private LiftedType Pack(params IMistType[] items)
    {
        return fragment.Built.Interner.LiftPack(fragment.Built.Type("Type"), new TypePackValue(items));
    }

    private void Check(string? expected, string id = "MIST0178")
    {
        var findings = fragment.Run(new ConstraintAnalyzer());
        if(expected is null)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal(id, finding.Number.Value);
        Assert.Contains(expected, finding.Message, StringComparison.Ordinal);
        Assert.Equal(51, finding.Position().Start.Column);
    }

    private void CheckPair(string? expected)
    {
        var findings = fragment.Run(new ConstraintAnalyzer());
        if(expected is null)
        {
            Assert.Empty(findings);
            return;
        }

        Assert.Equal([51, 71], findings.Select(f => f.Position().Start.Column));
        Assert.All(findings, f => Assert.Equal("MIST0178", f.Number.Value));
        Assert.Contains(expected, findings[0].Message, StringComparison.Ordinal);
        Assert.Equal(findings[0].Message, findings[1].Message);
    }
}