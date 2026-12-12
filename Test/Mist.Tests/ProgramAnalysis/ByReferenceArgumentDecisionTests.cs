using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ByReferenceArgumentDecisionTests
{
    [Theory]
    [InlineData(ByRefDirection.In, OwnershipKind.Unrestricted, true, true)]
    [InlineData(ByRefDirection.In, OwnershipKind.Unrestricted, false, false)]
    [InlineData(ByRefDirection.Ref, OwnershipKind.Unrestricted, true, true)]
    [InlineData(ByRefDirection.Out, OwnershipKind.Unrestricted, true, true)]
    [InlineData(ByRefDirection.Ref, OwnershipKind.Borrowed, true, false)]
    [InlineData(ByRefDirection.None, OwnershipKind.Unrestricted, false, false)]
    public void StorageIdentityFollowsThePassingMode(ByRefDirection direction, OwnershipKind ownership, bool writtenRef, bool required)
    {
        var modifier = new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, ownership, direction);

        Assert.Equal(required, modifier.RequiresStorageIdentity(writtenRef));
    }

    [Theory]
    [InlineData("type", "bound", false)]
    [InlineData("derived", "base", false)]
    [InlineData("short", "int", false)]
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
            ["short"] = new ClassType("Int16", "Standard", scope, null, null),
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