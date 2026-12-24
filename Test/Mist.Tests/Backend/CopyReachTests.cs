using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The copies of <c>Outer</c> are unrelated C# types, so a private member one reaches in another is written internal
/// there, and a bare name that Mist binds past it still means what Mist bound (full-accessibility-model Requirement 7.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class CopyReachTests
{
    private readonly HandBuiltModel built = new();
    private readonly CompilationUnit unit = new() { SourcePath = "outer.mist" };
    private readonly IMistType integer;
    private readonly ClassType outer;

    public CopyReachTests()
    {
        built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        integer = built.Type("Int32");
        outer = Declared(new ClassType("Outer<>", "Probe", new Scope(null), null, null));
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
    }

    [Theory]
    [InlineData(true, Accessibility.Internal)]
    [InlineData(false, Accessibility.Private)]
    public void AStaticThatABodyReachesFromTheStructAbsorbingIt_IsInternalWhereThatStructIsInAnotherCopy(bool isAnother, Accessibility written)
    {
        var made = new Field("made", integer, OwnershipKind.Unrestricted, Static(Accessibility.Private)) { DeclaringType = outer };
        outer.FieldsList.Add(made);
        var basis = Nested("Basis");
        basis.MethodsList.Add(Method(basis, "Up", new FieldReferenceExpression(HandBuiltModel.Node(), made)));
        Nested("Far").BaseType = new ConstructedType(basis, [], Closed(isAnother ? built.Type("String") : outer.TypeParametersList[0]));

        using var copies = CopyReach.Enter(built.Model, [outer, outer]);

        Assert.Equal(written, MemberAccessibility.Of(Accessibility.Private, outer, made));
    }

    [Theory]
    [InlineData("a class outside", Accessibility.Internal)]
    [InlineData("a struct outside", Accessibility.Internal)]
    [InlineData("a class inside", Accessibility.Private)]
    [InlineData("a class outside with its own answer", Accessibility.Private)]
    public void APrivateStaticThatADefaultNames_IsInternalWhereATypeOutsideRestatesTheDefault(string taking, Accessibility written)
    {
        var host = Declared(new ClassType("Host", "Probe", new Scope(null), null, null));
        var secret = new Method("Secret", integer, [], Static(Accessibility.Private)) { DeclaringType = host };
        host.MethodsList.Add(secret);
        var contract = new AbstractType("INest", "Probe", new Scope(host.Scope), host, null) { Assembly = host.Assembly };
        host.NestedTypes.Add(contract);
        contract.MethodsList.Add(new Method("Run", integer, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = contract,
            Body = DeclarationFragments.Returning(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), secret), [], integer, secret, [])),
        });
        var owner = taking == "a class inside" ? host : null;
        ConcreteType type = taking == "a struct outside" ? new StructType("Taking", "Probe", new Scope(null), null, null)
            : new ClassType("Taking", "Probe", new Scope(owner?.Scope), owner, null);
        type.Assembly = host.Assembly;
        type.BaseAbstractTypes.Add(contract);
        if(owner is null)
        {
            unit.Types.Add(type);
        }
        else
        {
            owner.NestedTypes.Add(type);
        }

        if(taking.EndsWith("own answer", StringComparison.Ordinal))
        {
            type.MethodsList.Add(new Method("Run", integer, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = type,
                Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)),
            });
        }

        using var copies = CopyReach.Enter(built.Model, []);

        Assert.Equal(written, MemberAccessibility.Of(Accessibility.Private, host, secret));
    }

    [Fact]
    public void APrivateMethodAnotherCopyReaches_HasANameNoWrittenCallMeans()
    {
        var number = new Parameter("x", integer);
        var hidden = new Method("Pick", integer, [number], Static(Accessibility.Private)) { DeclaringType = outer };
        var chosen = new Method("Pick", integer, [new Parameter("x", built.Type("Int64"))], Static(Accessibility.Public)) { DeclaringType = outer };
        var idle = new Method("Idle", integer, [], Static(Accessibility.Private)) { DeclaringType = outer };
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), Closed(built.Type("String"))), "Pick", integer);
        outer.MethodsList.AddRange([hidden, chosen, idle,
            Method(outer, "Peek", new InvocationExpression(HandBuiltModel.Node(), reached, [HandBuiltModel.Literal(integer, 1L)], integer, hidden, []))]);

        using var copies = CopyReach.Enter(built.Model, [outer, outer]);
        using var names = OverloadNames.Enter(built.Model);

        Assert.Equal("Pickǀint", OverloadNames.Of(hidden));
        Assert.Null(OverloadNames.Of(chosen));
        Assert.Null(OverloadNames.Of(idle));
    }

    [Fact]
    public void ACopyOfAPrivateGenericMethodAnotherCopyReaches_IsDeclaredAndNamedApartFromItsOverloads()
    {
        var hidden = Generic("Pick", Accessibility.Private);
        var chosen = Generic("Pick", Accessibility.Public);
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), Closed(built.Type("String"))), "Pick", integer);
        outer.MethodsList.AddRange([hidden, chosen, Method(outer, "Peek", new InvocationExpression(HandBuiltModel.Node(), reached, [], integer, hidden, []))]);

        using var copies = CopyReach.Enter(built.Model, [outer, outer]);
        using var names = OverloadNames.Enter(built.Model);

        Assert.Equal(UnionSpecialization.Name(hidden, [integer]), DeclaredCopy(hidden));
        Assert.StartsWith("Pickǀ", DeclaredCopy(hidden), StringComparison.Ordinal);
        Assert.Equal(UnionSpecialization.Name("Pick", [integer]), DeclaredCopy(chosen));
        Assert.Equal(DeclaredCopy(chosen), UnionSpecialization.Name(chosen, [integer]));
    }

    [Theory]
    [InlineData("Size", "Host.Size")]
    [InlineData("Other", "Other")]
    public void AStaticAroundABody_IsNamedThroughItsTypeWhereAWidenedPropertyWouldHideIt(string name, string written)
    {
        var size = Property(outer, "Size", Accessibility.Private);
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), Closed(built.Type("String"))), "Size", integer,
            member: new PropertyResult(size, outer, []));
        outer.MethodsList.Add(Method(outer, "Peek", reached));
        var host = Declared(new ClassType("Host", "Probe", new Scope(null), null, null));
        var leaf = new ClassType("Leaf", "Probe", new Scope(host.Scope), host, null) { BaseType = Closed(built.Type("String")) };
        host.NestedTypes.Add(leaf);
        var ask = Method(leaf, "Ask", new PropertyReferenceExpression(HandBuiltModel.Node(), Property(host, name, Accessibility.Public)));
        var writer = new CSharpWriter();

        using var copies = CopyReach.Enter(built.Model, [outer, outer]);
        BodyEmitter.EmitMethodBody(ask, ask.Body!, writer, new DiagnosticBag(), owner: leaf);

        Assert.Contains($"return {written};", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticOfAGenericBaseAroundABody_IsNamedThroughThatBaseAsItsHeirClosesIt()
    {
        var size = Property(outer, "Size", Accessibility.Private);
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), Closed(built.Type("String"))), "Size", integer,
            member: new PropertyResult(size, outer, []));
        outer.MethodsList.Add(Method(outer, "Peek", reached));
        var hostBase = Declared(new ClassType("HostBase<>", "Probe", new Scope(null), null, null));
        _ = DeclarationFragments.Parameter(hostBase, hostBase.Scope, "U");
        var host = Declared(new ClassType("Host<>", "Probe", new Scope(null), null, null));
        host.BaseType = built.Interner.GetOrCreateConstructedType(hostBase, [DeclarationFragments.Parameter(host, host.Scope, "V")]);
        var leaf = new ClassType("Leaf", "Probe", new Scope(host.Scope), host, null) { BaseType = Closed(built.Type("String")) };
        host.NestedTypes.Add(leaf);
        var ask = Method(leaf, "Ask", new PropertyReferenceExpression(HandBuiltModel.Node(), Property(hostBase, "Size", Accessibility.Public)));
        var writer = new CSharpWriter();

        using var copies = CopyReach.Enter(built.Model, [outer, outer]);
        BodyEmitter.EmitMethodBody(ask, ask.Body!, writer, new DiagnosticBag(), owner: leaf);

        Assert.Contains("HostBase<V>.Size;", writer.ToString(), StringComparison.Ordinal);
    }

    private string DeclaredCopy(Method method)
    {
        using var copy = UnionSpecialization.For(method, [integer]);
        _ = MethodEmitter.EmitSignature(method, new DiagnosticBag(), out var name);
        return name;
    }

    private Method Generic(string name, Accessibility access)
    {
        var method = new Method(name, integer, [], Static(access)) { DeclaringType = outer };
        method.TypeParametersList.Add(new TypeParameter("X", 0, new Scope(null), null) { DeclaringMethod = method });
        return method;
    }

    private ConstructedType Closed(IMistType argument)
    {
        return built.Interner.GetOrCreateConstructedType(outer, [argument]);
    }

    private ClassType Declared(ClassType type)
    {
        type.Modifiers = DeclarationFragments.Public;
        unit.Types.Add(type);
        return type;
    }

    private StructType Nested(string name)
    {
        var nested = new StructType(name, "Probe", new Scope(outer.Scope), outer, null);
        outer.NestedTypes.Add(nested);
        return nested;
    }

    private Property Property(ConcreteType owner, string name, Accessibility access)
    {
        var property = new Property(name, integer, Static(access)) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        owner.PropertiesList.Add(property);
        return property;
    }

    private static Method Method(ConcreteType owner, string name, Expression value)
    {
        return new Method(name, value.Type, [], DeclarationFragments.Public) { DeclaringType = owner, Body = DeclarationFragments.Returning(value) };
    }

    private static MemberModifiers Static(Accessibility access)
    {
        return new MemberModifiers { Accessibility = access, IsStatic = true };
    }
}