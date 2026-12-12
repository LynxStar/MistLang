using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ByReferenceArgumentDecisionTests
{
    [Theory]
    [InlineData("type", "bound", false)]
    [InlineData("derived", "base", false)]
    [InlineData("int", "long", false)]
    [InlineData("int", "int", true)]
    [InlineData("int", "refinedInt", true)]
    [InlineData("refinedInt", "int", true)]
    [InlineData("otherRefinedInt", "refinedInt", true)]
    [InlineData("refinedInt", "refinedLong", false)]
    [InlineData("type", "type", true)]
    [InlineData("error", "long", true)]
    public void ReferenceArgumentsRequireTheSameStorageType(string location, string target, bool accepted)
    {
        var scope = new Scope(null);
        var bound = new TypeParameter("A", 0, scope, null);
        var type = new TypeParameter("T", 1, scope, null);
        type.ConstraintsList.Add(new TypeConstraint(bound));

        var baseType = HandBuiltModel.Class("Base");
        var integer = new ClassType("Int32", "Standard", scope, null, null);
        var longInteger = new ClassType("Int64", "Standard", scope, null, null);
        var types = new Dictionary<string, IMistType>
        {
            ["bound"] = bound,
            ["type"] = type,
            ["base"] = baseType,
            ["derived"] = HandBuiltModel.Class("Derived", baseType),
            ["int"] = integer,
            ["long"] = longInteger,
            ["refinedInt"] = new RefinedType(integer, HandBuiltModel.Node()),
            ["otherRefinedInt"] = new RefinedType(integer, HandBuiltModel.Node()),
            ["refinedLong"] = new RefinedType(longInteger, HandBuiltModel.Node()),
            ["error"] = ErrorType.Instance,
        };

        Assert.Same(accepted ? null : ProgramAnalysisDiagnostics.NoImplicitConversion,
            Assignability.JudgeByReference(types[location], types[target]));
    }
}