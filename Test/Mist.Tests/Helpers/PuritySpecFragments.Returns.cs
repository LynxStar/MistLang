using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySpecFragments
{
    public IReadOnlyList<Diagnostic> ReturningOwnedReceiver()
    {
        var box = ReturnBox();
        var method = OwnedReturn(box, "Same", box, Public, Returning(new ThisExpression(Node(37), box)));
        method.DeclaredThisTier = ThisTier.ReadonlyRef;
        return Judge(new OwnershipCheckAnalyzer(), method);
    }

    public IReadOnlyList<Diagnostic> ReturningOwnedArgument(OwnershipKind ownership)
    {
        var box = ReturnBox();
        var input = Input("x", box, ownership);
        var method = OwnedReturn(box, ownership is OwnershipKind.Owned ? "Pass" : "Id", box, Static, Returning(Ref(input, 37)), input);
        return Judge(new OwnershipCheckAnalyzer(), method);
    }

    public IReadOnlyList<Diagnostic> ReturningFreshAllocation()
    {
        var box = ReturnBox();
        var method = OwnedReturn(box, "Make", box, Static, Returning(Alloc(box, null, 37)));
        return Judge(new OwnershipCheckAnalyzer(), method);
    }

    public IReadOnlyList<Diagnostic> ReturningOwnedLocal()
    {
        var box = ReturnBox();
        var b = Variable("b", box, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(b, Alloc(box, null)), Return(Ref(b, 37)));
        return Judge(new OwnershipCheckAnalyzer(), OwnedReturn(box, "Build", box, Static, body));
    }

    private ClassType ReturnBox()
    {
        var box = HandBuiltModel.OwnedClass("Box");
        _ = Field(box, "N", Integer);
        return box;
    }

    private static Method OwnedReturn(ClassType box, string name, IMistType returns, MemberModifiers modifiers, Block body, params LocalVariable[] inputs)
    {
        var method = new Method(name, returns, [.. inputs.Select(input => input.Parameter!)], modifiers)
        {
            DeclaringType = box,
            ReturnOwnership = OwnershipKind.Owned,
            Body = body,
        };
        box.MethodsList.Add(method);
        return method;
    }
}