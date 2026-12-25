using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "2")]
public sealed class PackedOwnBodyTests
{
    [Theory]
    [InlineData("method", false)]
    [InlineData("method", true)]
    [InlineData("constructor", false)]
    [InlineData("constructor", true)]
    [InlineData("getter", false)]
    [InlineData("getter", true)]
    [InlineData("local-function", false)]
    [InlineData("local-function", true)]
    [InlineData("ordinary-child", false)]
    [InlineData("ordinary-child", true)]
    [InlineData("inherited-by-ordinary-child", false)]
    [InlineData("inherited-by-ordinary-child", true)]
    [InlineData("generic", false)]
    [InlineData("generic", true)]
    public void OnlyAnImplicitInheritedFieldRefusesMutatingCallsInEveryBody(string site, bool property)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var part = HandBuiltModel.Struct("Part");
        var number = InheritedPackedStorageTests.Stored(part, Primitive(), property: false);
        var change = new Method("Change", built.Type("Void"), [], default)
        {
            DeclaringType = part,
            Body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
                new FieldReferenceExpression(HandBuiltModel.Node(), (Field)number), HandBuiltModel.Literal(Primitive(), 3L), Primitive()))),
        };
        part.MethodsList.Add(change);
        var stored = InheritedPackedStorageTests.Stored(ancestor, part, property);
        var packed = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        var child = InheritedPackedStorageTests.Derived(packed, packed: false);
        var owner = site == "ordinary-child" ? child : packed;
        if(site == "generic")
        {
            _ = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        }

        var read = Implicit(stored, owner);
        var call = new InvocationExpression(HandBuiltModel.Node(25),
            new MemberAccessExpression(HandBuiltModel.Node(), read, change.Name, built.Type("Void")), [], built.Type("Void"), change, []);
        var body = HandBuiltModel.Block(new ExpressionStatement(call));
        Install(owner, site, body, built.Type("Void"));
        var roots = new SourceRoot[] { new(body, owner, MistAssembly.Synthetic, null), new(change.Body!, part, MistAssembly.Synthetic, change) };

        var errors = built.Analyze(new ReadonlyAnalyzer(), roots,
            types: site == "inherited-by-ordinary-child" ? [ancestor, part, child] : [ancestor, part, owner]);

        if(property)
        {
            Assert.Empty(errors);
            return;
        }

        var error = Assert.Single(errors);
        Assert.Equal("MIST0253", error.Number.ToString());
        Assert.Equal(25, Assert.IsType<SourceRange>(error.Location).Offset);
    }

    [Theory]
    [InlineData("ref", false)]
    [InlineData("ref", true)]
    [InlineData("out", false)]
    [InlineData("out", true)]
    [InlineData("readonly-ref", false)]
    [InlineData("readonly-ref", true)]
    [InlineData("local", false)]
    [InlineData("local", true)]
    [InlineData("return", false)]
    [InlineData("return", true)]
    public void AnImplicitInheritedMemberCannotBecomeAReference(string use, bool property)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var stored = InheritedPackedStorageTests.Stored(ancestor, Primitive(), property);
        var owner = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        var read = Implicit(stored, owner);
        Statement statement;
        if(use is "local" or "return")
        {
            statement = use == "local" ? new LocalDeclarationStatement(new LocalVariable("alias", read.Type) { IsRef = true }, read)
                : new ReturnStatement(read, read.Type, isRef: true);
        }
        else
        {
            var parameter = new Parameter("value", read.Type, new ParameterModifier(use == "readonly-ref", true, OwnershipKind.Unrestricted,
                use == "out" ? ByRefDirection.Out : use == "readonly-ref" ? ByRefDirection.In : ByRefDirection.Ref));
            var callee = new Method("Use", built.Type("Void"), [parameter], new MemberModifiers { IsStatic = true });
            statement = new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(built.Type("Void")), [read],
                built.Type("Void"), callee, [parameter.Type]));
        }

        var body = HandBuiltModel.Block(statement);
        Install(owner, "method", body, built.Type("Void"));
        var error = Assert.Single(built.Analyze(new PositionAnalyzer(), body, types: [ancestor, owner], owner: owner));

        Assert.Equal("MIST0209", error.Number.ToString());
        Assert.Contains(property ? "property 'Value'" : "packed field", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void ANestedAssignmentReachesAnInheritedFieldAndNotAProperty(bool ordinaryChild, bool explicitlyThis, bool property)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var part = HandBuiltModel.Struct("Part");
        var leaf = (Property)InheritedPackedStorageTests.Stored(part, Primitive(), property: true);
        var stored = InheritedPackedStorageTests.Stored(ancestor, part, property);
        var packed = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        var owner = ordinaryChild ? InheritedPackedStorageTests.Derived(packed, packed: false) : packed;
        var root = explicitlyThis ? InheritedPackedStorageTests.Access(new ThisExpression(HandBuiltModel.Node(), owner), stored) : Implicit(stored, owner);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), root, leaf.Name, leaf.Type, member: new PropertyResult(leaf, part, []));
        var body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(leaf.Type, 3L), leaf.Type)));
        Install(owner, "method", body, built.Type("Void"));

        var errors = built.Analyze(new PositionAnalyzer(), body, owner: owner);

        Assert.Equal(property ? ["MIST0210"] : [], errors.Select(error => error.Number.ToString()));
        Assert.Same(property ? null : root, PackedComponents.Written(target));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("setter")]
    [InlineData("ref")]
    public void ABodyThatSeveralPackedStructsInheritIsRefusedOnce(string use)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var part = HandBuiltModel.Struct("Part");
        var number = (Field)InheritedPackedStorageTests.Stored(part, Primitive(), property: false);
        var writes = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
            new FieldReferenceExpression(HandBuiltModel.Node(), number), HandBuiltModel.Literal(Primitive(), 3L), Primitive())));
        var read = Implicit(InheritedPackedStorageTests.Stored(ancestor, part, property: false), ancestor);
        var change = new Method("Change", built.Type("Void"), [], default) { DeclaringType = part, Body = writes };
        var computed = new Property("Double", Primitive(), default) { DeclaringType = part, Setter = new PropertyAccessor { Body = writes } };
        Statement statement = use switch
        {
            "call" => new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(),
                new MemberAccessExpression(HandBuiltModel.Node(), read, change.Name, built.Type("Void")), [], built.Type("Void"), change, [])),
            "setter" => new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
                new MemberAccessExpression(HandBuiltModel.Node(), read, computed.Name, computed.Type, member: new PropertyResult(computed, part, [])),
                HandBuiltModel.Literal(Primitive(), 3L), Primitive())),
            _ => new LocalDeclarationStatement(new LocalVariable("alias", part) { IsRef = true }, read),
        };
        Install(ancestor, "method", HandBuiltModel.Block(statement), built.Type("Void"));
        var packed = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        var child = InheritedPackedStorageTests.Derived(packed, packed: false);

        var errors = built.Analyze(new PackedStorageAnalyzer(), types:
            [ancestor, part, packed, child, InheritedPackedStorageTests.Derived(child, packed: false), InheritedPackedStorageTests.Derived(ancestor, packed: true)]);

        Assert.Equal(use == "ref" ? "MIST0209" : "MIST0253", Assert.Single(errors).Number.ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AValueOutsideTheRangeOfAnImplicitInheritedFieldIsRefused(bool nested, bool compound)
    {
        var refinements = new HandBuiltRefinements();
        var ancestor = HandBuiltModel.Struct("Base");
        var part = HandBuiltModel.Struct("Part");
        var level = refinements.Between(refinements.Int, 0L, 7L);
        var owner = InheritedPackedStorageTests.Derived(ancestor, packed: true);
        var number = InheritedPackedStorageTests.Stored(nested ? part : ancestor, level, property: false);
        var target = nested
            ? InheritedPackedStorageTests.Access(Implicit(InheritedPackedStorageTests.Stored(ancestor, part, property: false), owner), number)
            : Implicit(number, owner);
        Expression write = compound
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, refinements.Literal(9L), refinements.Int, null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), target, refinements.Literal(9L), level);

        var errors = refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(new ExpressionStatement(write)), owner: owner);

        Assert.Equal(compound ? "MIST0272" : "MIST0271", Assert.Single(errors).Number.ToString());
    }

    [Fact]
    public void TheStorageBehindAPropertyIsAComponentInsideItsAccessor()
    {
        var owner = InheritedPackedStorageTests.Derived(HandBuiltModel.Struct("Base"), packed: true);
        var property = new Property("Part", HandBuiltModel.Struct("Part"), default) { DeclaringType = owner, UsesBackingField = true };
        var storage = new BackingFieldReferenceExpression(HandBuiltModel.Node(), property);

        Assert.Same(storage, PackedComponents.Root(storage));
        Assert.Equal("a packed field", StorageLocations.NotALocation(storage));
    }

    internal static Expression Implicit(object stored, IMistType owner)
    {
        return stored is Property property ? new PropertyReferenceExpression(HandBuiltModel.Node(), property) { ImplicitReceiver = owner }
            : new FieldReferenceExpression(HandBuiltModel.Node(), (Field)stored) { ImplicitReceiver = owner };
    }

    internal static StructType Primitive()
    {
        return new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }

    private static void Install(StructType owner, string site, Block body, IMistType result)
    {
        if(site == "getter")
        {
            owner.PropertiesList.Add(new Property("Read", result, default) { DeclaringType = owner, Getter = new PropertyAccessor { Body = body } });
        }
        else if(site == "constructor")
        {
            owner.ConstructorsList.Add(new Constructor(owner.Name, owner, [], default) { DeclaringType = owner, Body = body });
        }
        else
        {
            var installed = site == "local-function" ? HandBuiltModel.Block(new LocalFunctionStatement(new Method("Local", result, [], default) { Body = body }, [])) : body;
            owner.MethodsList.Add(new Method("Run", result, [], default) { DeclaringType = owner, Body = installed });
        }
    }
}