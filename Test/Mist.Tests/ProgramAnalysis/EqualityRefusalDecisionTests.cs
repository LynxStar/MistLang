using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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
public sealed class EqualityRefusalDecisionTests
{
    [Theory]
    [InlineData(false, "type", "bound")]
    [InlineData(true, "bound", "type")]
    [InlineData(false, "type", "type")]
    [InlineData(true, "type", "type")]
    [InlineData(false, "type", "int")]
    [InlineData(true, "string", "type")]
    [InlineData(false, "base", "base")]
    [InlineData(false, "derived", "base")]
    public void EqualityRequiresAnOperator(bool inequality, string left, string right)
    {
        var scope = new Scope(null);
        var bound = new TypeParameter("A", 0, scope, null);
        var type = new TypeParameter("T", 1, scope, null);
        type.ConstraintsList.Add(new TypeConstraint(bound));

        var assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var baseType = HandBuiltModel.Class("Base");
        baseType.Assembly = assembly;
        var derived = HandBuiltModel.Class("Derived", baseType);
        derived.Assembly = assembly;
        var types = new Dictionary<string, IMistType>
        {
            ["bound"] = bound,
            ["type"] = type,
            ["base"] = baseType,
            ["derived"] = derived,
            ["int"] = Primitive("Int32"),
            ["string"] = Primitive("String"),
        };
        var kind = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;

        Assert.Same(ProgramAnalysisDiagnostics.OperatorNotApplicable,
            OperatorDecision.Binary(kind, types[left], types[right], _ => Primitive("Boolean")));
    }

    [Theory]
    [InlineData(false, "Int32", "Int64")]
    [InlineData(true, "String", "String")]
    public void BuiltinEqualityRemainsAvailable(bool inequality, string left, string right)
    {
        var kind = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;

        Assert.Null(OperatorDecision.Binary(kind, Primitive(left), Primitive(right), _ => Primitive("Boolean")));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    public void EqualityUsesApplicableClassConstraintOperators(bool inequality, bool indirect, bool applicable)
    {
        var scope = new Scope(null);
        var baseType = HandBuiltModel.Class("Base");
        var intermediate = new TypeParameter("A", 0, scope, null);
        intermediate.ConstraintsList.Add(new TypeConstraint(baseType));
        var type = new TypeParameter("T", 1, scope, null);
        type.ConstraintsList.Add(new TypeConstraint(indirect ? intermediate : baseType));
        var boolean = Primitive("Boolean");
        var kind = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;
        var declaration = inequality ? OperatorKind.NotEqual : OperatorKind.EqualEqual;
        var right = applicable ? baseType : Primitive("Int32");
        baseType.OperatorsList.Add(new Operator(declaration, boolean, [new Parameter("left", baseType), new Parameter("right", right)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = baseType,
        });

        Assert.Same(applicable ? null : ProgramAnalysisDiagnostics.OperatorNotApplicable,
            OperatorDecision.Binary(kind, type, type, _ => boolean));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void DeclaredEqualityChecksSubstitutedGenericParameter(
        bool inequality, bool constrainedReceiver, bool canConvert)
    {
        var scope = new Scope(null);
        var token = HandBuiltModel.Class("Token");
        var item = new TypeParameter("TItem", 0, token.Scope, token);
        token.TypeParametersList.Add(item);
        var target = new TypeParameter("T", 0, scope, null);
        var receiver = new ConstructedType(token, [target]);
        var constrained = new TypeParameter("X", 1, scope, null);
        constrained.ConstraintsList.Add(new TypeConstraint(receiver));
        var operand = new TypeParameter("A", 2, scope, null);
        if(canConvert)
        {
            operand.ConstraintsList.Add(new TypeConstraint(target));
        }

        var boolean = Primitive("Boolean");
        var kind = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;
        var declaration = inequality ? OperatorKind.NotEqual : OperatorKind.EqualEqual;
        token.OperatorsList.Add(new Operator(declaration, boolean,
            [new Parameter("left", new ConstructedType(token, [item])), new Parameter("right", item)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = token,
        });
        IMistType left = constrainedReceiver ? constrained : receiver;

        Assert.Same(canConvert ? null : ProgramAnalysisDiagnostics.OperatorNotApplicable,
            OperatorDecision.Binary(kind, left, operand, _ => boolean));
    }

    [Theory]
    [InlineData(false, false, true, true, true)]
    [InlineData(true, false, true, true, true)]
    [InlineData(false, true, true, true, true)]
    [InlineData(false, false, false, true, false)]
    [InlineData(false, false, true, false, false)]
    public void EqualityUsesApplicableProjectedInterfaceOperators(
        bool inequality, bool inherited, bool constrainedDispatch, bool matchingOperands, bool accepted)
    {
        var scope = new Scope(null);
        var boolean = Primitive("Boolean");
        var contract = new AbstractType("IEqualityOperators", "System.Numerics", scope, null, null) { Assembly = MistAssembly.Ambient };
        var self = new TypeParameter("TSelf", 0, contract.Scope, null);
        contract.TypeParametersList.Add(self);
        contract.OperatorsList.Add(new Operator(inequality ? OperatorKind.NotEqual : OperatorKind.EqualEqual,
            boolean, [new Parameter("left", self), new Parameter("right", self)], new MemberModifiers { IsStatic = true })
        {
            UsesConstrainedDispatch = constrainedDispatch,
        });

        var type = new TypeParameter("T", 0, scope, null);
        if(inherited)
        {
            var derived = new AbstractType("INumber", "System.Numerics", scope, null, null) { Assembly = MistAssembly.Ambient };
            var number = new TypeParameter("TNumber", 0, derived.Scope, null);
            derived.TypeParametersList.Add(number);
            derived.BaseAbstractTypes.Add(new ConstructedType(contract, [number]));
            type.ConstraintsList.Add(new TypeConstraint(new ConstructedType(derived, [type])));
        }
        else
        {
            type.ConstraintsList.Add(new TypeConstraint(new ConstructedType(contract, [type])));
        }

        var kind = inequality ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal;
        IMistType right = matchingOperands ? type : Primitive("Int32");

        Assert.Same(accepted ? null : ProgramAnalysisDiagnostics.OperatorNotApplicable,
            OperatorDecision.Binary(kind, type, right, _ => boolean));
    }

    private static ClassType Primitive(string name)
    {
        return new ClassType(name, "Standard", new Scope(null), null, null);
    }
}