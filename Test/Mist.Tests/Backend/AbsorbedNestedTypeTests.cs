using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Outer.Root</c> names a type nested in <c>Outer</c>, and <c>Leaf</c> is declared outside and absorbs its members
/// (specs/struct-inheritance 3.4).
/// </summary>
public sealed class AbsorbedNestedTypeTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType outer;
    private readonly StructType root;
    private readonly AbstractType named;
    private readonly CompilationUnit unit = new() { SourcePath = "outer.mist" };
    private readonly MistAssembly self;

    public AbsorbedNestedTypeTests()
    {
        self = built.Model.AddSelfAssembly("probe");
        self.CompilationUnits.Add(unit);
        outer = Register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        root = Register(new StructType("Root", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Public);
        named = Register(new AbstractType("IPriv", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Private);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Private, "body", true)]
    [InlineData(Accessibility.Private, "field", true)]
    [InlineData(Accessibility.Private, "signature", true)]
    [InlineData(Accessibility.Protected, "body", true)]
    [InlineData(Accessibility.Private, "nothing", false)]
    [InlineData(Accessibility.Private, "redeclared", false)]
    public void ANestedTypeTheAbsorbedMemberNames_IsGrantedToTheDerivedStruct(Accessibility access, string member, bool granted)
    {
        named.Modifiers = new MemberModifiers { Accessibility = access };
        var leaf = Leaf(outer: null);
        Name(root, member);
        if(member == "redeclared")
        {
            Name(leaf, "nothing");
        }

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(named));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ANestedTypeIsNotGranted_WhereNoStructAbsorbsTheMemberOrTheDerivedStructIsNestedBesideIt(bool derived)
    {
        if(derived)
        {
            _ = Leaf(outer);
        }

        Name(root, "body");

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.False(UnionSpecialization.GrantsAssemblyAccess(named));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Private, "conversion", "return ((Probe.Outer.Root)this);")]
    [InlineData(Accessibility.Public, "conversion", "return this;")]
    [InlineData(Accessibility.Private, "coalescing", "return other ?? ((Probe.Outer.Root)this);")]
    [InlineData(Accessibility.Public, "coalescing", "return other ?? this;")]
    [InlineData(Accessibility.Private, "pattern", "return ((Probe.Outer.Root)this) is ")]
    [InlineData(Accessibility.Public, "pattern", "return this is ")]
    public void ThisEntersAnAbstractThroughTheBaseOnlyWhereTheDerivedStructCannotListIt(Accessibility access, string use, string expected)
    {
        named.Modifiers = new MemberModifiers { Accessibility = access };
        root.BaseAbstractTypes.Add(named);
        Name(root, use);
        var leaf = Leaf(outer: null);
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.Emit(leaf, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(expected, writer.ToString(), StringComparison.Ordinal);
    }

    private void Name(StructType owner, string member)
    {
        var node = HandBuiltModel.Node();
        var integer = built.Type("Int32");
        var (result, value) = member switch
        {
            "pattern" => (built.Type("Boolean"), new IsPatternExpression(node, new ThisExpression(node, owner), PatternFragments.Test(named), built.Type("Boolean"))),
            "conversion" => (named, new ThisExpression(node, owner)),
            "coalescing" => (named, new CoalesceExpression(node, new LocalReferenceExpression(node, new LocalVariable("other", named)), new ThisExpression(node, owner), named)),
            "signature" => (named, new DefaultExpression(node, named)),
            "body" or "redeclared" => (integer, new TypeLiteralExpression(node, named, integer)),
            _ => ((IMistType)integer, (Expression)HandBuiltModel.Literal(integer, 4L)),
        };
        owner.MethodsList.Add(new Method("Read", result, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(value, result)),
        });
        if(member == "field")
        {
            owner.FieldsList.Add(new Field("held", named, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = owner });
        }
    }

    private StructType Leaf(ClassType? outer)
    {
        var leaf = Register(new StructType("Leaf", "Probe", new Scope(outer?.Scope), outer, null), Accessibility.Public);
        leaf.BaseType = root;
        return leaf;
    }

    private T Register<T>(T type, Accessibility access) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = new MemberModifiers { Accessibility = access };
        if(type.DeclaringType is { } declaring)
        {
            declaring.NestedTypes.Add(type);
        }
        else
        {
            unit.Types.Add(type);
        }

        _ = built.Model.RegisterType(type);
        return type;
    }
}