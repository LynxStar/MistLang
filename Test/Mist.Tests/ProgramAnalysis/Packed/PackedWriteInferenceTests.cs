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
public sealed class PackedWriteInferenceTests
{
    [Theory]
    [InlineData("direct", "assign")]
    [InlineData("direct", "compound")]
    [InlineData("direct", "increment")]
    [InlineData("explicit-this", "assign")]
    [InlineData("explicit-this", "compound")]
    [InlineData("explicit-this", "increment")]
    [InlineData("inherited", "assign")]
    [InlineData("inherited", "compound")]
    [InlineData("inherited", "increment")]
    [InlineData("ordinary-child", "assign")]
    [InlineData("ordinary-child", "compound")]
    [InlineData("ordinary-child", "increment")]
    [InlineData("deep-property", "assign")]
    [InlineData("deep-property", "compound")]
    [InlineData("deep-property", "increment")]
    public void WritingThroughStoredPropertiesCountsAsWritingThePackedReceiver(string path, string operation)
    {
        var method = Writer(path, operation);
        var inference = new ReadonlyInference();

        Assert.False(inference.IsReadonly(method));

        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", method.DeclaringType!) { IsReadonly = true });
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [], method.ReturnType, method, []);
        Assert.Equal("MIST0253", ReadonlyLocalReceivers.MutableCall(call, inference.IsReadonly)?.Diagnostic.Number.ToString());
    }

    [Theory]
    [InlineData("read", true)]
    [InlineData("copy", true)]
    [InlineData("computed", true)]
    [InlineData("local", true)]
    [InlineData("backing-storage", false)]
    public void OnlyWritesThatReachPackedStorageCountAsWritesToTheReceiver(string use, bool expected)
    {
        var method = Writer(use, "assign");

        Assert.Equal(expected, new ReadonlyInference().IsReadonly(method));
    }

    [Theory]
    [InlineData("direct", false)]
    [InlineData("direct", true)]
    [InlineData("inherited", false)]
    [InlineData("inherited", true)]
    [InlineData("ordinary-child", false)]
    [InlineData("ordinary-child", true)]
    [InlineData("deep-property", false)]
    [InlineData("deep-property", true)]
    public void AccessorsRetainTheirOwnerWhenJudgingAWriteThroughStoredProperties(string path, bool setter)
    {
        var method = Writer(path, "assign");
        var accessor = new PropertyAccessor { Body = method.Body };
        var property = new Property("Run", method.ReturnType, default)
        {
            DeclaringType = method.DeclaringType,
            Getter = setter ? null : accessor,
            Setter = setter ? accessor : null,
        };
        var inference = new ReadonlyInference();

        Assert.False(setter ? inference.IsReadonlySetter(accessor, property.DeclaringType) : inference.IsReadonlyGetter(property));
    }

    private static Method Writer(string path, string operation)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Packet");
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var declaring = owner;
        if(path is "inherited" or "ordinary-child")
        {
            declaring = HandBuiltModel.Struct("Base");
            owner.BaseType = declaring;
        }

        var part = HandBuiltModel.Struct("Part");
        var number = (Field)InheritedPackedStorageTests.Stored(part, PackedOwnBodyTests.Primitive(), property: false);
        var stored = (Property)InheritedPackedStorageTests.Stored(declaring, part, property: true);
        if(path == "ordinary-child")
        {
            owner = InheritedPackedStorageTests.Derived(owner, packed: false);
        }

        var root = path == "explicit-this" ? new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), owner),
            stored.Name, part, member: new PropertyResult(stored, declaring, [])) : PackedOwnBodyTests.Implicit(stored);
        if(ReferenceEquals(owner, declaring))
        {
            owner.PackedRegions[0].Entries.Add(new PackedEntry(stored, 0, HandBuiltModel.Node()));
        }

        var statements = new List<Statement>();
        if(path is "copy" or "local")
        {
            var local = new LocalVariable("copy", part);
            statements.Add(new LocalDeclarationStatement(local, path == "copy" ? root : new DefaultExpression(HandBuiltModel.Node(), part)));
            root = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        }
        else if(path is "deep-property" or "computed")
        {
            var outer = HandBuiltModel.Struct("Outer");
            var inner = new Property("Inner", part, default)
            {
                DeclaringType = outer,
                Getter = new PropertyAccessor { IsAuto = path == "deep-property", ExpressionBody = new DefaultExpression(HandBuiltModel.Node(), part) },
                Setter = path == "deep-property" ? new PropertyAccessor { IsAuto = true } : null,
            };
            outer.PropertiesList.Add(inner);
            var field = (Field)InheritedPackedStorageTests.Stored(owner, outer, property: false);
            owner.PackedRegions[0].Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
            root = new MemberAccessExpression(HandBuiltModel.Node(), PackedOwnBodyTests.Implicit(field), inner.Name, part, member: new PropertyResult(inner, outer, []));
        }
        else if(path == "backing-storage")
        {
            root = new BackingFieldReferenceExpression(HandBuiltModel.Node(), stored);
        }

        var target = new MemberAccessExpression(HandBuiltModel.Node(), root, number.Name, number.Type, member: new FieldResult(number, part, []));
        Expression expression = path == "read" ? target : operation == "assign"
            ? new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(number.Type, 3L), number.Type)
            : new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(number.Type, 1L),
                number.Type, null, operation == "increment" ? IncrementForm.Postfix : IncrementForm.None);
        statements.Add(new ExpressionStatement(expression));
        var method = new Method("Change", built.Type("Void"), [], default) { DeclaringType = owner, Body = HandBuiltModel.Block([.. statements]) };
        owner.MethodsList.Add(method);
        return method;
    }
}