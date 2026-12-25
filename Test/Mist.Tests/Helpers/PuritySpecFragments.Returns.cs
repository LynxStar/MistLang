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
    private IReadOnlyList<Diagnostic>? Returns(string name)
    {
        if(!name.StartsWith("owned-return-of-", StringComparison.Ordinal))
        {
            return null;
        }

        var box = HandBuiltModel.OwnedClass("Box");
        _ = Field(box, "N", integer);
        var borrowed = Input("x", box, OwnershipKind.Borrowed);
        var owned = Input("x", box, OwnershipKind.Owned);
        var b = Variable("b", box, OwnershipKind.Owned);

        var method = name switch
        {
            "owned-return-of-this" => OwnedReturn(box, "Same", box, Public, Returning(new ThisExpression(Node(37), box))),
            "owned-return-of-a-borrowed-parameter" => OwnedReturn(box, "Id", box, Static, Returning(Ref(borrowed, 37)), borrowed),
            "owned-return-of-a-fresh-allocation" => OwnedReturn(box, "Make", box, Static, Returning(Alloc(box, null, 37))),
            "owned-return-of-an-owned-local" => OwnedReturn(box, "Build", box, Static, HandBuiltModel.Block(Declare(b, Alloc(box, null)), Return(Ref(b, 37)))),
            "owned-return-of-an-owned-parameter" => OwnedReturn(box, "Pass", box, Static, Returning(Ref(owned, 37)), owned),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        if(name == "owned-return-of-this")
        {
            method.DeclaredThisTier = ThisTier.ReadonlyRef;
        }

        return Judge(new OwnershipCheckAnalyzer(), method);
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