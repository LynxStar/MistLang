using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A body a derived struct absorbs keeps the default its base ran (specs/struct-inheritance, introduction: struct
/// inheritance has no method overriding), as far as C# can hold that default on the derived struct.
/// </summary>
public sealed class KeptDefaultsTests
{
    private readonly HandBuiltModel model = new();
    private readonly AbstractType hold = new("IHold", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("plain", false, true)]
    [InlineData("async", false, true)]
    [InlineData("async that writes", false, false)]
    [InlineData("calls an async writer", false, false)]
    [InlineData("hands out this", false, true)]
    [InlineData("hands out this", true, false)]
    [InlineData("calls through this", true, true)]
    public void ADefaultTheDerivedStructAnswers_IsKeptWhereCSharpCanHoldIt(string body, bool isRef, bool kept)
    {
        var async = DeclarationFragments.Public with { IsAsync = true };
        var self = new ThisExpression(HandBuiltModel.Node(), hold);
        var step = Declare(hold, "Step", Number(), body == "calls an async writer" ? async : null);
        var taking = Declare(hold, "Taking", Number(), null, new Parameter("who", hold));
        var label = Declare(hold, "Label", body switch
        {
            "calls an async writer" => CloneFragments.Call(step, receiver: null, 40),
            "calls through this" => CloneFragments.Call(step, self, 40),
            "hands out this" => CloneFragments.Call(taking, receiver: null, 40, self),
            _ => Number(),
        }, body.StartsWith("async", StringComparison.Ordinal) ? async : null);
        var root = Struct("Root", null, hold);
        _ = Declare(root, "Go", CloneFragments.Call(label, receiver: null, 50));
        var leaf = Struct("Leaf", root);
        leaf.Modifiers = leaf.Modifiers with { IsRef = isRef };
        _ = Declare(leaf, "Label", Number(), label.Modifiers);
        var answer = Declare(leaf, "Step", Number(), step.Modifiers);
        using var signatures = AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool>
        {
            [(label, leaf)] = body == "async that writes",
            [(answer, leaf)] = body == "calls an async writer",
        });

        var copies = DefaultMemberDuplication.For(leaf, leaf.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, label));

        Assert.Equal(kept ? [root] : [], copies.SelectMany(entry => entry.CalledFrom!));
    }

    private LiteralExpression Number()
    {
        return HandBuiltModel.Literal(model.Type("Int32"), 4L);
    }

    private static Method Declare(MemberType owner, string name, Expression value, MemberModifiers? modifiers = null, params Parameter[] parameters)
    {
        return CloneFragments.Method(owner, name, value.Type, HandBuiltModel.Block(new ReturnStatement(value, value.Type)), modifiers, parameters);
    }

    private static StructType Struct(string name, StructType? baseType, params AbstractType[] abstracts)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }
}