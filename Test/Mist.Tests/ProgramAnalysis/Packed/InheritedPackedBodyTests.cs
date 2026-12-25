using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "2")]
public sealed class InheritedPackedBodyTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InheritedBodiesApplyComponentReferenceRules(bool packed, bool explicitlyThis)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var field = (Field)InheritedPackedStorageTests.Stored(ancestor, new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } }, property: false);
        var owner = InheritedPackedStorageTests.Derived(ancestor, packed);
        var read = explicitlyThis ? (Expression)new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), ancestor), field.Name,
            field.Type, member: new FieldResult(field, ancestor, [])) : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var local = new LocalVariable("alias", field.Type) { IsRef = true };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, read));
        ancestor.MethodsList.Add(new Method("Run", built.Type("Void"), [], default) { DeclaringType = ancestor, Body = body });

        var errors = built.Analyze(new PackedStorageAnalyzer(), body, types: [ancestor, owner], owner: ancestor);

        Assert.Equal(packed ? 1 : 0, errors.Count);
        if(packed)
        {
            Assert.Equal("MIST0209", errors[0].Number.ToString());
            Assert.Contains("packed field", errors[0].Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedMutatingCallUsesTheReadonlyComponentRule(bool mutates)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var part = HandBuiltModel.Struct("Part");
        var number = (Field)InheritedPackedStorageTests.Stored(part, new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } }, property: false);
        var method = new Method("Change", built.Type("Void"), [], new MemberModifiers { IsReadonly = !mutates })
        {
            DeclaringType = part,
            Body = mutates ? HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
                new FieldReferenceExpression(HandBuiltModel.Node(), number), HandBuiltModel.Literal(number.Type, 9L), number.Type))) : HandBuiltModel.Block(),
        };
        part.MethodsList.Add(method);
        var field = (Field)InheritedPackedStorageTests.Stored(ancestor, part, property: false);
        var receiver = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, built.Type("Void"));
        var call = new InvocationExpression(HandBuiltModel.Node(25), access, [], built.Type("Void"), method, []);
        var body = HandBuiltModel.Block(new ExpressionStatement(call));
        var run = new Method("Run", built.Type("Void"), [], default) { DeclaringType = ancestor, Body = body };
        ancestor.MethodsList.Add(run);
        var owner = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        var bodies = new SourceRoot[] { new(body, ancestor, MistAssembly.Synthetic, run), new(method.Body!, part, MistAssembly.Synthetic, method) };

        var errors = built.Analyze(new PackedStorageAnalyzer(), bodies, types: [ancestor, part, owner]);

        Assert.Equal(mutates ? 1 : 0, errors.Count);
        if(mutates)
        {
            Assert.Equal("MIST0253", errors[0].Number.ToString());
            Assert.Equal(25, Assert.IsType<SourceRange>(errors[0].Location).Offset);
        }
    }

    [Fact]
    public void AnOverriddenOrdinaryBodyIsNotJudgedAsAnInheritedPackedBody()
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var field = (Field)InheritedPackedStorageTests.Stored(ancestor, new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } }, property: false);
        var body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), field), field.Type, isRef: true));
        ancestor.MethodsList.Add(new Method("Run", field.Type, [], new MemberModifiers { IsRef = true }) { DeclaringType = ancestor, Body = body });
        var owner = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        owner.MethodsList.Add(new Method("Run", field.Type, [], new MemberModifiers { IsRef = true }) { DeclaringType = owner, Body = HandBuiltModel.Block() });

        Assert.Empty(built.Analyze(new PackedStorageAnalyzer(), body, types: [ancestor, owner], owner: ancestor));
    }
}