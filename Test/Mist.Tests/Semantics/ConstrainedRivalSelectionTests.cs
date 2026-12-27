using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// Two abstracts one receiver reaches declare defaults of one signature that differ in what they require of a type
/// argument (generic-discipline-and-borrow-contracts Requirement 15.2).
/// </summary>
[Trait("Tier", "2")]
public sealed class ConstrainedRivalSelectionTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly ClassType text;
    private readonly StructType point;
    private readonly ClassType word;

    public ConstrainedRivalSelectionTests()
    {
        text = fragment.Built.Type("String");
        point = fragment.Struct("Point");
        word = fragment.Class("Word");
    }

    [Theory]
    [InlineData("parameter", false)]
    [InlineData("parameter", true)]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("struct", true)]
    [InlineData("abstract", false)]
    [InlineData("abstract", true)]
    public void ACallRunsTheDefaultWhoseConstraintItMeetsInAnyOrder(string held, bool reversed)
    {
        var forStruct = Take(fragment.Abstract("IA"), TypeParameterConstraintKind.Struct);
        var forClass = Take(fragment.Abstract("IB"), TypeParameterConstraintKind.Class);
        var receiver = Receiver(held, reversed ? [forClass.DeclaringType!, forStruct.DeclaringType!] : [forStruct.DeclaringType!, forClass.DeclaringType!]);

        foreach(var (argument, expected) in new (IMistType, Method)[] { (point, forStruct), (word, forClass) })
        {
            var selected = Select(receiver, "Take", argument).Selected;

            Assert.NotNull(selected);
            Assert.Same(expected, selected.DefaultDeclaration ?? selected);
            Assert.Same(held is "class" or "struct" ? expected.DeclaringType : null, selected.DefaultClosing);
            Assert.Null(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty,
                expected, receiver, HandBuiltModel.Node(50), selected.DefaultClosing, typeArguments: [argument]));
        }
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("class")]
    public void ACallBothDefaultsAdmitIsAmbiguous(string held)
    {
        var left = Take(fragment.Abstract("IA"), TypeParameterConstraintKind.Class);
        var right = Take(fragment.Abstract("IB"), TypeParameterConstraintKind.Class);
        var receiver = Receiver(held, left.DeclaringType!, right.DeclaringType!);

        var choice = Select(receiver, "Take", word);

        if(held == "class")
        {
            Assert.Equal([left.DeclaringType!, right.DeclaringType!], DefaultOverloads.TiedClosings(choice.Ambiguous));
        }
        else
        {
            Assert.Same(left, choice.Selected);
        }

        Assert.NotNull(QualifiedMemberAnalyzer.Ambiguity(CloneDerivation.Empty, left, receiver, HandBuiltModel.Node(50), left.DeclaringType, typeArguments: [word]));
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("class")]
    public void ACallNeitherDefaultAdmitsKeepsTheFirstForItsConstraintToRefuse(string held)
    {
        var left = Take(fragment.Abstract("IA"), TypeParameterConstraintKind.Class);
        var right = Take(fragment.Abstract("IB"), TypeParameterConstraintKind.Class);

        var selected = Select(Receiver(held, left.DeclaringType!, right.DeclaringType!), "Take", point).Selected;

        Assert.NotNull(selected);
        Assert.Same(left, selected.DefaultDeclaration ?? selected);
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("class")]
    public void ADefaultOneClosingDoesNotDeclareLeavesTheOther(string held)
    {
        var shape = new QualifiedFixture();
        var name = QualifiedFixture.Default(shape.Contract, "Name", text);
        var enclosing = shape.Contract.TypeParametersList[0];
        var condition = new TypeParameter("T", 0, name.Scope, shape.Contract) { EnclosingParameter = enclosing };
        condition.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        name.EnclosingConditions.Add(condition);
        var ofWord = shape.Interner.GetOrCreateConstructedType(shape.Contract, [word]);
        var ofPoint = shape.Interner.GetOrCreateConstructedType(shape.Contract, [point]);
        var receiver = Receiver(held, ofWord, ofPoint);

        var group = Found(receiver, "Name");
        var selected = Select(group, receiver).Selected;

        Assert.NotNull(selected);
        Assert.Same(name, selected.DefaultDeclaration ?? selected.ConstraintDeclaration ?? selected);
        Assert.Same(ofPoint, Assert.Single(group.Paths![selected]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodGroupTakesTheDefaultItsTargetAdmits(bool reference)
    {
        var forStruct = Take(fragment.Abstract("IA"), TypeParameterConstraintKind.Struct);
        var forClass = Take(fragment.Abstract("IB"), TypeParameterConstraintKind.Class);
        var receiver = Receiver("class", forStruct.DeclaringType!, forClass.DeclaringType!);
        var found = Found(receiver, "Take");
        var group = new MethodGroupExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(receiver), "Take", found.Methods, null) { Paths = found.Paths };

        var converted = MethodGroupConversion.Convert(group, new FunctionType([reference ? word : point], text), fragment.Built.Interner);

        Assert.Same(reference ? forClass : forStruct, Assert.IsType<FunctionReferenceExpression>(converted).Method);
    }

    private OverloadChoice<Method> Select(IMistType receiver, string name, params IMistType[] arguments)
    {
        return Select(Found(receiver, name), receiver, arguments);
    }

    private OverloadChoice<Method> Select(MethodGroupResult group, IMistType receiver, params IMistType[] arguments)
    {
        return OverloadResolution.Select(
            group.Methods, [.. arguments.Select(argument => HandBuiltModel.Literal(argument))], null, null, fragment.Built.Interner,
            paths: group.Paths, sourceReceiver: receiver);
    }

    private static MethodGroupResult Found(IMistType receiver, string name)
    {
        return Assert.IsType<MethodGroupResult>(TypeMemberLookup.Find(receiver, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null)));
    }

    private MistType Receiver(string held, params MistType[] abstracts)
    {
        if(held == "parameter")
        {
            var parameter = new TypeParameter("T", 0, new Scope(null), null);
            parameter.ConstraintsList.AddRange(abstracts.Select(bound => new TypeConstraint(bound)));
            return parameter;
        }

        MemberType type = held switch
        {
            "class" => fragment.Class("Thing"),
            "struct" => fragment.Struct("Thing"),
            _ => fragment.Abstract("IBoth"),
        };
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }

    private Method Take(AbstractType owner, TypeParameterConstraintKind constraint)
    {
        var method = QualifiedFixture.Default(owner, "Take", text);
        var parameter = new TypeParameter("U", 0, method.Scope, null);
        parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        method.TypeParametersList.Add(parameter);
        method.ParametersList.Add(new Parameter("u", parameter));
        return method;
    }
}