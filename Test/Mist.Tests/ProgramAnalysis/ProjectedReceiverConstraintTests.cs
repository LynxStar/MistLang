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

[Trait("Tier", "1")]
public sealed class ProjectedReceiverConstraintTests
{
    private readonly HandBuiltModel built = new();
    private readonly AbstractType mark = new("IMark", "Probe", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };

    [Theory]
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
    public void AClrExtensionsReceiverMustSatisfyItsBlocksConstraintsAtSomeClosing(string constraint, string given, bool refused)
    {
        var receiver = Given(given);
        var method = Extension(constraint, receiver);
        var value = HandBuiltModel.Literal(receiver);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(method, value, 0)));
        Assert.Equal(refused, IsRefused(new FunctionReferenceExpression(HandBuiltModel.Node(), value, method, new FunctionType([], method.ReturnType))));
    }

    [Theory]
    [InlineData("none", 0, false)]
    [InlineData("struct", 0, false)]
    [InlineData("type", 0, true)]
    [InlineData("none", 1, true)]
    public void AFailedConstraintStandsWhereNoOtherExtensionOfTheNameApplies(string sibling, int parameters, bool refused)
    {
        var receiver = Given("struct");
        var other = Extension(sibling, receiver, parameters).ClosedBlock!;
        built.Model.GetOrAddNamespace("Probe").Extensions.Add(other.ResolvedReceiverType!, [other]);

        Assert.Equal(refused, IsRefused(FrameFragments.Call(Extension("class", receiver), HandBuiltModel.Literal(receiver), 0)));
    }

    private bool IsRefused(Expression use)
    {
        return ProjectedReceiverConstraints.Refused(use, built.Context(new ConstraintAnalyzer(), new DiagnosticBag(), use).Model).Count > 0;
    }

    private Method Extension(string constraint, IMistType given, int parameters = 0)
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

        var block = new ExtensionBlock("c", "Probe", new Scope(null), null) { ResolvedReceiverType = parameter };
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

            case "struct" or "marked struct":
                var cell = HandBuiltModel.Struct("Cell");
                cell.BaseAbstractTypes.AddRange(given == "struct" ? [] : [mark]);
                return cell;

            default:
                return new StructType("Number", "Standard", new Scope(null), null, null)
                {
                    Assembly = new MistAssembly(MistAssembly.StandardName, MistAssemblyKind.Standard),
                    ClrBases = given == "built-in of unknown bases" ? null : new Lazy<IReadOnlyList<IMistType>>(() => given == "built-in" ? [] : [mark]),
                };
        }
    }
}