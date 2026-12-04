using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CloneRefusalSiteTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null);
    private readonly List<MistType> declared = [];

    [Fact]
    public void AnUnavailableCloneNamesTheSubclassAndFieldThatPreventDerivation()
    {
        var animal = Class("Animal");
        Hold(animal, "Legs", int32);
        var cat = Class("Cat", animal);
        Hold(cat, "Friend", animal);

        var diagnostic = Assert.Single(Clone(animal, 24));

        Assert.Equal("MIST0506", diagnostic.Number.Value);
        Assert.Equal(1, diagnostic.Position().Start.Line);
        Assert.Equal(25, diagnostic.Position().Start.Column);
        Assert.Equal(
            "Cannot clone this 'Animal': 'Animal' cannot be cloned: its subclass 'Cat' cannot be copied, because field 'Friend' of 'Cat' is not owned and holds 'Animal', which can change; declare the field's type owned, and the type that holds it, or give the type a 'Clone()' of its own.",
            diagnostic.Message);
    }

    [Fact]
    public void AnUnavailableCloneNamesTheBaseCloneThatPreventsDerivation()
    {
        var animal = Class("Animal");
        animal.MethodsList.Add(new Method("Clone", animal, [], DeclarationFragments.Public) { DeclaringType = animal });
        var dog = Class("Dog", animal);
        Hold(dog, "Name", int32);

        var diagnostic = Assert.Single(Clone(dog, 24));

        Assert.Contains(
            "Cannot clone this 'Dog': 'Dog' cannot be cloned: its base class 'Animal' declares 'Clone()', which copies every value as class 'Animal', and which 'Dog' cannot declare again.",
            diagnostic.Message);
    }

    [Fact]
    public void AnExplicitCloneOfAnInstantiationThatDoesNotDeriveIsRefusedAtTheCall()
    {
        var style = Class("Style");
        Hold(style, "Size", int32);
        var box = Class("Box");
        Hold(box, "Value", DeclarationFragments.Parameter(box, box.Scope, "T"));
        var boxOfStyle = model.Interner.GetOrCreateConstructedType(box, [style]);
        var diagnostic = Assert.Single(Clone(boxOfStyle, 40));
        Assert.Equal("MIST0506", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Equal(
            "Cannot clone this 'Box<Style>': 'Box<Style>' cannot be cloned: field 'Value' of 'Box' is not owned and holds 'Style', which can change; declare the field's type owned, and the type that holds it, or give the type a 'Clone()' of its own.",
            diagnostic.Message);
    }

    private IReadOnlyList<Diagnostic> Clone(IMistType type, int offset)
    {
        model.Model.Clones = new CloneDerivation(declared);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a", type));
        var access = new MemberAccessExpression(HandBuiltModel.Node(offset), source, "Clone", ErrorType.Instance, member: new NotFoundResult());
        var call = new InvocationExpression(HandBuiltModel.Node(offset), access, [], ErrorType.Instance, null, null);

        return model.Analyze(new OperatorAnalyzer(), HandBuiltModel.Block(new ExpressionStatement(call)), declared);
    }

    private ClassType Class(string name, MistType? baseType = null)
    {
        var type = new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public,
            BaseType = baseType,
        };
        declared.Add(type);
        return type;
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
    }
}