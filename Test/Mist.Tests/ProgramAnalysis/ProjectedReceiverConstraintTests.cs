using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ProjectedReceiverConstraintTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType test = new("Test<>", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
    private readonly ClassType check = new("Check", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
    private readonly AbstractType mark = new("IMark", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("struct", "enum", true)]
    [InlineData("struct", "struct", false)]
    [InlineData("none", "enum", false)]
    [InlineData("class", "struct", true)]
    [InlineData("class", "class", false)]
    [InlineData("new", "class", true)]
    [InlineData("new", "struct", false)]
    [InlineData("type", "struct", true)]
    [InlineData("type", "marked struct", false)]
    [InlineData("type", "built-in", true)]
    [InlineData("type", "marked built-in", false)]
    [InlineData("type", "built-in of unknown bases", false)]
    [InlineData("struct", "open", true)]
    [InlineData("class", "open", false)]
    [InlineData("class", "open struct", true)]
    [InlineData("new", "open", false)]
    [InlineData("type", "open", false)]
    [InlineData("type", "open struct", false)]
    [InlineData("type", "standard", true)]
    [InlineData("type", "newtype", true)]
    [InlineData("type", "marked newtype", false)]
    [InlineData("type", "union", true)]
    [InlineData("type", "open union", false)]
    [InlineData("new", "array", true)]
    public void AClrExtensionsReceiverMustSatisfyItsBlocksConstraintsAtSomeClosing(string constraint, string given, bool refused)
    {
        var receiver = Given(given);
        var method = Extension(constraint, receiver);
        var value = HandBuiltModel.Literal(receiver);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(method, value, 0)));
        Assert.Equal(refused, IsRefused(new FunctionReferenceExpression(HandBuiltModel.Node(), value, method, new FunctionType([], method.ReturnType))));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("none", 0, false)]
    [InlineData("struct", 0, false)]
    [InlineData("type", 0, true)]
    [InlineData("none", 1, true)]
    public void AFailedConstraintStandsWhereNoOtherExtensionOfTheNameApplies(string sibling, int parameters, bool refused)
    {
        var receiver = Given("struct");
        Declare(Extension(sibling, receiver, parameters));

        Assert.Equal(refused, IsRefused(FrameFragments.Call(Extension("class", receiver), HandBuiltModel.Literal(receiver), 0)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("App", "Other", false)]
    [InlineData("App", "Unseen", true)]
    [InlineData("App", "App", false)]
    [InlineData("App.Inner", "App", false)]
    [InlineData("Apple", "App", true)]
    [InlineData("App", "Other.Inner", true)]
    public void OnlyAnExtensionTheCallCanSeeTakesItOver(string enclosing, string declaring, bool refused)
    {
        var file = new FileScope(new ProgramScope(built.Model), built.Model, new DiagnosticBag());
        file.DeclareImport("Other");
        var receiver = Given("struct");
        Declare(Extension("none", receiver, declaring: declaring));
        var use = FrameFragments.Call(Extension("class", receiver), HandBuiltModel.Literal(receiver), 0);

        Assert.Equal(refused, IsRefused(use, new NamespaceScope(file, enclosing, built.Model)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("struct", false)]
    [InlineData("union", false)]
    [InlineData("class", true)]
    public void AnExtensionOfTheClrValueTypeTakesEveryValue(string given, bool refused)
    {
        var boxed = new ClassType("ValueType", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        Assert.True(built.Model.RegisterType(boxed));
        var receiver = Given(given);
        var other = Extension("none", receiver).ClosedBlock!;
        other.TypeParametersList.Clear();
        other.ResolvedReceiverType = boxed;
        Declare(other.MethodsList[0]);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(Extension("type", receiver), HandBuiltModel.Literal(receiver), 0)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", "Int32", true, false)]
    [InlineData("Int32", "Text", true, true)]
    [InlineData("Text", "Other", true, false)]
    [InlineData("Text", "Other", false, true)]
    public void ABaseClosedOverAnotherValueIsAnotherType(string held, string required, bool covariant, bool refused)
    {
        var sequence = new AbstractType("ISeq<>", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence) { ClrDeclaresOut = covariant });
        var receiver = HandBuiltModel.Class("Row");
        receiver.BaseAbstractTypes.Add(new ConstructedType(sequence, [built.Type(held)]));
        var method = Extension("none", receiver);
        method.ClosedBlock!.TypeParametersList[0].ConstraintsList.Add(new TypeConstraint(new ConstructedType(sequence, [built.Type(required)])));

        Assert.Equal(refused, IsRefused(FrameFragments.Call(method, HandBuiltModel.Literal(receiver), 0)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("delegate", "delegate", false)]
    [InlineData("delegate", "other delegate", true)]
    [InlineData("delegate", "function", true)]
    [InlineData("optional", "delegate", false)]
    [InlineData("tuple", "tuple", false)]
    [InlineData("nested", "nested", false)]
    [InlineData("projected", "projected", false)]
    public void ABaseClosedOverADelegateIsTheOneMetadataNames(string held, string required, bool refused)
    {
        var sequence = Sequence();
        var receiver = HandBuiltModel.Class("Row");
        receiver.BaseAbstractTypes.Add(new ConstructedType(sequence, [Written(held, sequence)]));
        var method = Extension("none", receiver);
        method.ClosedBlock!.TypeParametersList[0].ConstraintsList.Add(new TypeConstraint(new ConstructedType(sequence, [Projected(required, sequence)])));

        Assert.Equal(refused, IsRefused(FrameFragments.Call(method, HandBuiltModel.Literal(receiver), 0)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("delegate", "delegate", false)]
    [InlineData("delegate", "other delegate", true)]
    [InlineData("function", "delegate", true)]
    [InlineData("function", "function", false)]
    [InlineData("tuple", "tuple", false)]
    [InlineData("nested", "nested", false)]
    public void AnExtensionTakingADelegateTakesTheOneMetadataNames(string given, string taken, bool refused)
    {
        DeclareDelegateBase();
        var sequence = Sequence();
        var receiver = Written(given, sequence);
        var other = Extension("none", receiver).ClosedBlock!;
        other.TypeParametersList.Clear();
        other.ResolvedReceiverType = Projected(taken, sequence);
        Declare(other.MethodsList[0]);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(Extension("type", receiver), HandBuiltModel.Literal(receiver), 0)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("delegate", "delegate", false)]
    [InlineData("function", "delegate", true)]
    [InlineData("tuple", "tuple", false)]
    [InlineData("delegate", "tuple", true)]
    [InlineData("callback", "callback", false)]
    public void AnExtensionTakingAnOpenDelegateTakesItsClosings(string given, string taken, bool refused)
    {
        DeclareDelegateBase();
        var sequence = Sequence();
        var receiver = Written(given, sequence);
        var other = Extension("none", receiver).ClosedBlock!;
        other.ResolvedReceiverType = Shaped(taken, Projection(new ConstructedType(test, [other.TypeParametersList[0]])), sequence);
        Declare(other.MethodsList[0]);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(Extension("type", receiver), HandBuiltModel.Literal(receiver), 0)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Clr.Row`1", false)]
    [InlineData("Clr.Other`1", true)]
    public void ATypeMistDeclaresOverAClrOneIsTheOneMetadataNames(string metadataName, bool refused)
    {
        var receiver = new ConstructedType(Row("Standard", "Clr.Row`1"), [built.Type("Int32")]);
        var other = Extension("none", receiver).ClosedBlock!;
        other.ResolvedReceiverType = new ConstructedType(Row("Clr", metadataName), [other.TypeParametersList[0]]);
        Declare(other.MethodsList[0]);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(Extension("type", receiver), HandBuiltModel.Literal(receiver), 0)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnArrayIsReportedAsHavingNoValueToCreate()
    {
        var receiver = Given("array");
        var use = FrameFragments.Call(Extension("new", receiver), HandBuiltModel.Literal(receiver), 0);

        Assert.Equal(ProgramModelDiagnostics.ClosingHasNoValue.Number, Assert.Single(built.Analyze(new ConstraintAnalyzer(), use)).Number);
    }

    private void DeclareDelegateBase()
    {
        Assert.True(built.Model.RegisterType(new ClassType("MulticastDelegate", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient }));
    }

    private static ClassType Row(string declaring, string metadataName)
    {
        return new ClassType("Row<>", declaring, new Scope(null), null, null) { Assembly = MistAssembly.Ambient, ClrMetadataName = metadataName };
    }

    private static AbstractType Sequence()
    {
        var sequence = new AbstractType("ISeq<>", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
        return sequence;
    }

    private MistType Written(string shape, AbstractType sequence)
    {
        var closed = new ConstructedType(test, [built.Type("Int32")]);
        return shape == "projected" ? Projection(closed) : Shaped(shape, shape == "function" ? Function() : closed, sequence);
    }

    private MistType Projected(string shape, AbstractType sequence)
    {
        return Shaped(shape, shape == "function" ? Function() : Projection(shape == "other delegate" ? check : new ConstructedType(test, [built.Type("Int32")])), sequence);
    }

    private MistType Shaped(string shape, MistType held, AbstractType sequence)
    {
        return shape switch
        {
            "optional" => new UnionType([built.Type("Void"), held]),
            "tuple" => new TupleType([held, built.Type("Int32")]),
            "callback" => new FunctionType([held], built.Type("Int32")),
            "nested" => new ConstructedType(sequence, [new ConstructedType(sequence, [held])]),
            _ => held,
        };
    }

    private FunctionType Function()
    {
        return new FunctionType([built.Type("Int32")], built.Type("Boolean"));
    }

    private FunctionType Projection(IMistType named)
    {
        return new FunctionType([built.Type("Int32")], built.Type("Boolean"), clrDelegateType: named);
    }

    private bool IsRefused(Expression use, Scope? callSite = null)
    {
        return ProjectedReceiverConstraints.Refused(use, built.Context(new ConstraintAnalyzer(), new DiagnosticBag(), use).Model, callSite).Count > 0;
    }

    private void Declare(Method extension)
    {
        var block = extension.ClosedBlock!;
        built.Model.GetOrAddNamespace(block.NamespaceName).Extensions.Add(block.ResolvedReceiverType!, [block]);
    }

    private Method Extension(string constraint, IMistType given, int parameters = 0, string declaring = "Probe")
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(constraint switch
        {
            "struct" => [new KeywordConstraint(TypeParameterConstraintKind.Struct)],
            "class" => [new KeywordConstraint(TypeParameterConstraintKind.Class)],
            "new" => [new ConstructorConstraint([])],
            "type" => [new TypeConstraint(mark)],
            _ => Array.Empty<TypeParameterConstraint>(),
        });

        var block = new ExtensionBlock("c", declaring, new Scope(null), null) { ResolvedReceiverType = parameter };
        block.TypeParametersList.Add(parameter);
        var taken = Enumerable.Range(0, parameters).Select(index => new Parameter($"p{index}", built.Type("Int32"))).ToList();
        var method = new Method("Size", built.Type("Int32"), taken, new MemberModifiers { IsClrProjected = true })
        {
            ClosedBlock = block,
            BlockClosing = TypeSubstitution.ForParameters([parameter], [given]),
        };
        block.MethodsList.Add(method);
        return method;
    }

    private MistType Given(string given)
    {
        switch(given)
        {
            case "enum":
                return HandBuiltModel.Enum("Hue", built.Type("Int32"));

            case "class":
                var keyed = HandBuiltModel.Class("Keyed");
                keyed.ConstructorsList.Add(new Constructor("Keyed", keyed, [new Parameter("key", built.Type("Int32"))], new MemberModifiers()) { DeclaringType = keyed });
                return keyed;

            case "open" or "open struct":
                var open = new TypeParameter("U", 0, new Scope(null), null);
                open.ConstraintsList.AddRange(given == "open" ? [] : [new KeywordConstraint(TypeParameterConstraintKind.Struct)]);
                return open;

            case "union" or "open union":
                return new UnionType([built.Type("Int32"), given == "union" ? built.Type("String") : new TypeParameter("U", 0, new Scope(null), null)]);

            case "newtype" or "marked newtype":
                var renamed = HandBuiltModel.Struct("Renamed");
                renamed.CloneSource = HandBuiltModel.Struct("Point");
                renamed.BaseAbstractTypes.AddRange(given == "newtype" ? [] : [mark]);
                return renamed;

            case "array":
                var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null);
                array.ConstructorsList.Add(new Constructor("Array", array, [new Parameter("size", built.Type("Int32"))], new MemberModifiers()) { DeclaringType = array });
                array.TypeParametersList.Add(new TypeParameter("TValue", 0, array.Scope, array));
                array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true });
                return new ConstructedType(array, [built.Type("Int32"), new UnknownValueType(built.Type("Int32"))]);

            case "struct" or "marked struct":
                var cell = HandBuiltModel.Struct("Cell");
                cell.BaseAbstractTypes.AddRange(given == "struct" ? [] : [mark]);
                return cell;

            default:
                return new StructType("Number", "Standard", new Scope(null), null, null)
                {
                    Assembly = new MistAssembly(MistAssembly.StandardName, MistAssemblyKind.Standard),
                    Modifiers = new MemberModifiers { IsIntrinsic = given != "standard" },
                    ClrBases = given is "standard" or "built-in of unknown bases" ? null : new Lazy<IReadOnlyList<IMistType>>(() => given == "built-in" ? [] : [mark]),
                };
        }
    }
}