using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Outer.Item</c> names a <c>Box</c> closed over itself. The box holds a union over its parameter, so it is emitted
/// as an internal copy at the top level (full-accessibility-model Requirement 8.6).
/// </summary>
public sealed class MemberAccessibilityTests
{
    private readonly HandBuiltModel built = new();
    private readonly MistAssembly self;
    private readonly CompilationUnit unit = new() { SourcePath = "outer.mist" };
    private readonly ClassType box;
    private readonly ClassType outer;

    public MemberAccessibilityTests()
    {
        self = built.Model.AddSelfAssembly("probe");
        self.CompilationUnits.Add(unit);
        box = Register(new ClassType("Box<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        box.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]), OwnershipKind.Unrestricted, With(Accessibility.Public))
        {
            DeclaringType = box,
        });
        outer = Register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        unit.Types.AddRange([box, outer]);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Protected, Accessibility.Public, Accessibility.Internal)]
    [InlineData(Accessibility.Protected, Accessibility.Protected, Accessibility.Internal)]
    [InlineData(Accessibility.Protected, Accessibility.Private, Accessibility.Private)]
    [InlineData(Accessibility.Private, Accessibility.Public, Accessibility.Public)]
    [InlineData(Accessibility.Internal, Accessibility.Public, Accessibility.Public)]
    [InlineData(Accessibility.Public, Accessibility.Public, Accessibility.Public)]
    public void AMemberIsNoWiderThanTheCopyItNames(Accessibility access, Accessibility declared, Accessibility written)
    {
        var item = Item(access);
        var closed = built.Interner.GetOrCreateConstructedType(box, [item]);
        var integer = built.Type("Int32");
        object[] naming =
        [
            new Field("held", closed, OwnershipKind.Unrestricted, With(declared)) { DeclaringType = item },
            new Property("Held", closed, With(declared)) { DeclaringType = item },
            new Indexer(integer, [new Parameter("box", closed)], With(declared)) { DeclaringType = item },
            new Method("Make", closed, [], With(declared)) { DeclaringType = item },
            new Method("Take", integer, [new Parameter("box", closed)], With(declared)) { DeclaringType = item },
            new Constructor("Item", item, [new Parameter("box", closed)], With(declared)) { DeclaringType = item },
        ];
        var plain = new Method("Count", integer, [new Parameter("item", item)], With(declared)) { DeclaringType = item };

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.All(naming, member => Assert.Equal(written, MemberAccessibility.Of(declared, item, member)));
        Assert.Equal(declared, MemberAccessibility.Of(declared, item, plain));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Protected, true)]
    [InlineData(Accessibility.Public, false)]
    public void AConfinedAnswerImplementsItsSlotExplicitly(Accessibility access, bool confined)
    {
        var item = Item(access);
        var closed = built.Interner.GetOrCreateConstructedType(box, [item]);
        var contract = Register(new AbstractType("Source<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var element = new TypeParameter("E", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        contract.MethodsList.Add(new Method("Make", element, [], With(Accessibility.Public)) { DeclaringType = contract });
        contract.PropertiesList.Add(new Property("Held", element, With(Accessibility.Public)) { DeclaringType = contract, Getter = new PropertyAccessor { IsAuto = true } });
        unit.Types.Add(contract);
        item.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(contract, [closed]));
        item.MethodsList.Add(new Method("Make", closed, [], With(Accessibility.Public))
        {
            DeclaringType = item,
            Body = DeclarationFragments.Returning(new DefaultExpression(HandBuiltModel.Node(), closed)),
        });
        item.PropertiesList.Add(new Property("Held", closed, With(Accessibility.Public)) { DeclaringType = item, Getter = new PropertyAccessor { IsAuto = true } });
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(outer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var code = writer.ToString();
        var written = confined ? "internal" : "public";
        Assert.Contains($"{written} Probe.Box__Probe_Outer_Item Make()", code, StringComparison.Ordinal);
        Assert.Contains($"{written} Probe.Box__Probe_Outer_Item Held", code, StringComparison.Ordinal);
        Assert.Equal(confined, code.Contains(".Make() => this.Make();", StringComparison.Ordinal));
        Assert.Equal(confined, code.Contains(".Held { get => this.Held; }", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Protected, "internal ")]
    [InlineData(Accessibility.Public, "")]
    public void ASlotOfAnAbstractIsNoWiderThanTheCopyItNames(Accessibility access, string written)
    {
        var shape = Register(new AbstractType("Shape", "Probe", new Scope(outer.Scope), outer, null), access);
        outer.NestedTypes.Add(shape);
        var make = new Method("Make", built.Interner.GetOrCreateConstructedType(box, [shape]), [], With(Accessibility.Public)) { DeclaringType = shape };
        shape.MethodsList.Add(make);
        var writer = new CSharpWriter();

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        TypeEmitter.EmitInterfaceMethod(make, writer, new DiagnosticBag());

        Assert.StartsWith($"{written}Probe.Box__Probe_Outer_Shape Make();", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("String", true, false, Accessibility.Internal)]
    [InlineData(null, true, false, Accessibility.Private)]
    [InlineData("String", false, false, Accessibility.Private)]
    [InlineData("String", false, true, Accessibility.Internal)]
    public void AMemberAnotherCopyReaches_IsInternal(string? argument, bool isClosedTwice, bool isEmittedPerWidth, Accessibility written)
    {
        var integer = built.Type("Int32");
        var secret = new Field("secret", integer, OwnershipKind.Unrestricted, With(Accessibility.Private)) { DeclaringType = box };
        var idle = new Field("idle", integer, OwnershipKind.Unrestricted, With(Accessibility.Private)) { DeclaringType = box };
        box.FieldsList.AddRange([secret, idle]);
        var other = built.Interner.GetOrCreateConstructedType(box, [argument is null ? box.TypeParametersList[0] : built.Type(argument)]);
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", other)), "secret", integer,
            member: new FieldResult(secret, box, []));
        box.MethodsList.Add(new Method("Peek", integer, [new Parameter("other", other)], With(Accessibility.Public)) { DeclaringType = box, Body = DeclarationFragments.Returning(reached) });
        foreach(var closing in isClosedTwice ? new[] { "String", "Int32" } : ["String"])
        {
            outer.FieldsList.Add(new Field($"of{closing}", built.Interner.GetOrCreateConstructedType(box, [built.Type(closing)]), OwnershipKind.Unrestricted, With(Accessibility.Public)) { DeclaringType = outer });
        }

        using var copies = CopyReach.Enter(built.Model, isEmittedPerWidth ? [box, box] : [box]);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(written, MemberAccessibility.Of(Accessibility.Private, box, secret));
        Assert.Equal(Accessibility.Private, MemberAccessibility.Of(Accessibility.Private, box, idle));
    }

    /// <summary>
    /// A qualified member has no accessibility of its own (explicit-closing-implementations Requirement 4.1), so the one it is
    /// written with follows from the types it names.
    /// </summary>
    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Public, "public", false)]
    [InlineData(Accessibility.Internal, "internal", false)]
    [InlineData(Accessibility.Private, "internal", true)]
    [InlineData(Accessibility.Protected, "internal", true)]
    public void AQualifiedMemberIsNoWiderThanTheTypesItNames(Accessibility access, string written, bool granted)
    {
        var secret = Item(access);
        var contract = Register(new AbstractType("Source<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var element = new TypeParameter("E", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(element);
        contract.MethodsList.Add(new Method("Make", element, [], With(Accessibility.Public)) { DeclaringType = contract });
        contract.PropertiesList.Add(new Property("Held", element, With(Accessibility.Public)) { DeclaringType = contract, Getter = new PropertyAccessor { IsAuto = true } });
        unit.Types.Add(contract);
        var closing = Assert.IsType<ConstructedType>(built.Interner.GetOrCreateConstructedType(contract, [secret]));
        var one = Register(new ClassType("One", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Public);
        outer.NestedTypes.Add(one);
        one.BaseAbstractTypes.Add(closing);
        var body = DeclarationFragments.Returning(new DefaultExpression(HandBuiltModel.Node(), secret));
        one.MethodsList.Add(new Method("Make", secret, [], With(Accessibility.Private)) { DeclaringType = one, ImplementedClosing = closing, Body = body });
        one.PropertiesList.Add(new Property("Held", secret, With(Accessibility.Private))
        {
            DeclaringType = one,
            ImplementedClosing = closing,
            Getter = new PropertyAccessor { Body = body },
        });
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(outer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var code = writer.ToString();
        Assert.Contains($"{written} Probe.Outer.Item __Make_", code, StringComparison.Ordinal);
        Assert.Contains($"{written} Probe.Outer.Item __Held_", code, StringComparison.Ordinal);
        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(secret));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Protected, "a base class", "internal class Heir")]
    [InlineData(Accessibility.Protected, "a base abstract", "internal interface Heir")]
    [InlineData(Accessibility.Protected, "a constraint", "internal class Heir")]
    [InlineData(Accessibility.Protected, "a base class inside a protected class", "internal class Heir")]
    [InlineData(Accessibility.Public, "a base class", "protected class Heir")]
    public void AProtectedTypeIsNoWiderThanTheCopyItsBaseNames(Accessibility access, string naming, string written)
    {
        var closed = built.Interner.GetOrCreateConstructedType(box, [Item(access)]);
        MemberType generic = naming == "a base abstract" ? new AbstractType("Holder<>", "Probe", new Scope(null), null, null) : new ClassType("Holder<>", "Probe", new Scope(null), null, null);
        unit.Types.Add(Register(generic, Accessibility.Public));
        generic.TypeParametersList.Add(new TypeParameter("E", 0, generic.Scope, generic));
        var basis = built.Interner.GetOrCreateConstructedType(generic, [closed]);
        var isInside = naming.EndsWith("inside a protected class", StringComparison.Ordinal);
        var holder = isInside ? Register(new ClassType("Middle", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Protected) : outer;
        if(isInside)
        {
            outer.NestedTypes.Add(holder);
        }

        var name = naming == "a constraint" ? "Heir<>" : "Heir";
        MemberType heir = generic is AbstractType ? new AbstractType(name, "Probe", new Scope(holder.Scope), holder, null) : new ClassType(name, "Probe", new Scope(holder.Scope), holder, null);
        holder.NestedTypes.Add(Register(heir, isInside ? Accessibility.Public : Accessibility.Protected));
        if(naming == "a constraint")
        {
            var parameter = new TypeParameter("K", 0, heir.Scope, heir);
            parameter.ConstraintsList.Add(new TypeConstraint(basis));
            heir.TypeParametersList.Add(parameter);
        }
        else if(heir is ClassType derived)
        {
            derived.BaseType = basis;
        }
        else
        {
            heir.BaseAbstractTypes.Add(basis);
        }

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(outer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        Assert.Contains(written, writer.ToString(), StringComparison.Ordinal);
    }

    private ClassType Item(Accessibility access)
    {
        var item = Register(new ClassType("Item", "Probe", new Scope(outer.Scope), outer, null), access);
        outer.NestedTypes.Add(item);
        return item;
    }

    private T Register<T>(T type, Accessibility access) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = With(access);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static MemberModifiers With(Accessibility access)
    {
        return new MemberModifiers { Accessibility = access };
    }
}