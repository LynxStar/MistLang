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
/// <c>Outer.One</c> closes <c>ISink</c> with <c>Outer.Secret</c> and answers nothing itself, so it is written its own
/// copy of the default that takes one (full-accessibility-model Requirement 15.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class ConfinedRestatedDefaultTests
{
    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public, "public", false)]
    [InlineData(Accessibility.Internal, Accessibility.Public, "internal", false)]
    [InlineData(Accessibility.Private, Accessibility.Public, "internal", true)]
    [InlineData(Accessibility.Protected, Accessibility.Public, "internal", true)]
    [InlineData(Accessibility.Private, Accessibility.Private, "public", false)]
    [InlineData(Accessibility.Protected, Accessibility.Protected, "public", false)]
    public void ADefaultIsRestatedNoWiderThanTheTypesItsClosingNames(Accessibility secret, Accessibility one, string written, bool granted)
    {
        var built = new HandBuiltModel();
        var self = built.Model.AddSelfAssembly("probe");
        var integer = built.Type("Int32");
        var sink = register(new AbstractType("ISink<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var parameter = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(parameter);
        sink.MethodsList.Add(new Method("Observe", integer, [new Parameter("item", parameter)], Modifiers(Accessibility.Public))
        {
            DeclaringType = sink,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)),
        });
        var outer = register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        var hidden = register(new ClassType("Secret", "Probe", new Scope(outer.Scope), outer, null), secret);
        var conformer = register(new ClassType("One", "Probe", new Scope(outer.Scope), outer, null), one);
        conformer.BaseAbstractTypes.Add(new ConstructedType(sink, [hidden]));
        outer.NestedTypes.AddRange([hidden, conformer]);
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.AddRange([sink, outer]);
        self.CompilationUnits.Add(unit);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(conformer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var code = writer.ToString();
        Assert.Contains($"{written} int Observe(Probe.Outer.Secret item)", code, StringComparison.Ordinal);
        Assert.Equal(written != "public", code.Contains("int Probe.ISink<Probe.Outer.Secret>.Observe(Probe.Outer.Secret item) => this.Observe(item);", StringComparison.Ordinal));
        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(hidden));
        Assert.DoesNotContain("_confined", code, StringComparison.Ordinal);

        T register<T>(T type, Accessibility access) where T : MemberType
        {
            type.Assembly = self;
            type.Modifiers = Modifiers(access);
            _ = built.Model.RegisterType(type);
            return type;
        }
    }

    /// <summary>
    /// <c>Outer</c> derives from the .NET class that nests the protected <c>Descriptor</c>, which nothing here can widen.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ACallOutsideTheConformerNamesARelayWhereTheMemberIsPrivate(bool isStruct, bool isQualified)
    {
        var built = new HandBuiltModel();
        var self = built.Model.AddSelfAssembly("probe");
        var integer = built.Type("Int32");
        var converter = new ClassType("Converter", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient, Modifiers = Modifiers(Accessibility.Public) };
        var descriptor = new ClassType("Descriptor", "Clr", new Scope(converter.Scope), converter, null)
        {
            Assembly = MistAssembly.Ambient,
            Modifiers = Modifiers(Accessibility.Protected),
        };
        converter.NestedTypes.Add(descriptor);
        var sink = register(new AbstractType("ISink<>", "Probe", new Scope(null), null, null));
        var parameter = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(parameter);
        var observe = declare("Observe", integer, HandBuiltModel.Literal(integer, 1L));
        var pass = declare("Pass", parameter, new DefaultExpression(HandBuiltModel.Node(), parameter));
        var outer = register(new ClassType("Outer", "Probe", new Scope(null), null, null) { BaseType = converter });
        ConcreteType conformer = isStruct ? register(new StructType("One", "Probe", new Scope(outer.Scope), outer, null))
            : register(new ClassType("One", "Probe", new Scope(outer.Scope), outer, null));
        var closing = new ConstructedType(sink, [descriptor]);
        conformer.BaseAbstractTypes.Add(closing);
        outer.NestedTypes.Add(conformer);
        if(isQualified)
        {
            conformer.MethodsList.AddRange([qualify("Observe", integer), qualify("Pass", descriptor)]);
        }

        call(outer, "Outside");
        call(conformer, "Inside");
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.AddRange([sink, outer]);
        self.CompilationUnits.Add(unit);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(outer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var code = writer.ToString();
        var lines = code.Split('\n').Select(line => line.Trim()).ToList();
        var (observing, passing) = isQualified ? ("__Observe_One0", "__Pass_One1") : ("Observe", "Pass");
        var (observed, passed) = isQualified ? ($"{observing}_confined", $"{passing}_confined") : ("__Observe_confined", "__Pass_confined");
        Assert.Contains($"private {(isStruct && isQualified ? "readonly " : "")}int {observing}(Clr.Converter.Descriptor item)", lines);
        _ = Assert.Single(lines, line => line.StartsWith($"internal int {observed}", StringComparison.Ordinal)
            && line.EndsWith($"<\u01C0Input0>(\u01C0Input0 item) => this.{observing}((Clr.Converter.Descriptor)(object)item!);", StringComparison.Ordinal));
        _ = Assert.Single(lines, line => line.StartsWith($"internal \u01C0Result {passed}", StringComparison.Ordinal)
            && line.EndsWith($"<\u01C0Input0, \u01C0Result>(\u01C0Input0 item) => (\u01C0Result)(object)this.{passing}((Clr.Converter.Descriptor)(object)item!)!;", StringComparison.Ordinal));
        _ = Assert.Single(lines, line => line.StartsWith($"return one.{observed}", StringComparison.Ordinal)
            && line.EndsWith("<Clr.Converter.Descriptor>(item);", StringComparison.Ordinal));
        _ = Assert.Single(lines, line => line.StartsWith($"return one.{passed}", StringComparison.Ordinal)
            && line.EndsWith("<Clr.Converter.Descriptor, Clr.Converter.Descriptor>(item);", StringComparison.Ordinal));
        Assert.Single(lines, $"return one.{observing}(item);");
        Assert.Single(lines, $"return one.{passing}(item);");

        T register<T>(T type) where T : MemberType
        {
            type.Assembly = self;
            type.Modifiers = Modifiers(Accessibility.Public);
            _ = built.Model.RegisterType(type);
            return type;
        }

        Method declare(string name, IMistType returns, Expression result)
        {
            var method = new Method(name, returns, [new Parameter("item", parameter)], Modifiers(Accessibility.Public))
            {
                DeclaringType = sink,
                Body = DeclarationFragments.Returning(result),
            };
            sink.MethodsList.Add(method);
            return method;
        }

        Method qualify(string name, IMistType returns)
        {
            return new Method(name, returns, [new Parameter("item", descriptor)], Modifiers(Accessibility.Private))
            {
                DeclaringType = conformer,
                ImplementedClosing = closing,
                Body = DeclarationFragments.Returning(new DefaultExpression(HandBuiltModel.Node(), returns)),
            };
        }

        void call(ConcreteType from, string name)
        {
            foreach(var (called, returns) in new[] { (observe, (IMistType)integer), (pass, descriptor) })
            {
                var (one, item) = (new Parameter("one", conformer), new Parameter("item", descriptor));
                var target = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("one", conformer)), called.Name, returns);
                var call = new InvocationExpression(
                    HandBuiltModel.Node(), target, [new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("item", descriptor))], returns, called, [descriptor]);
                from.MethodsList.Add(new Method($"{name}{called.Name}", returns, [one, item], Modifiers(Accessibility.Private))
                {
                    DeclaringType = from,
                    Body = DeclarationFragments.Returning(call),
                });
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TheRelayOfAMemberThatPassesARefStructReadsItAgainInPlace(bool isResult, bool isQualified)
    {
        var built = new HandBuiltModel();
        var self = built.Model.AddSelfAssembly("probe");
        var integer = built.Type("Int32");
        var converter = new ClassType("Converter", "Clr", new Scope(null), null, null) { Assembly = MistAssembly.Ambient, Modifiers = Modifiers(Accessibility.Public) };
        var descriptor = new ClassType("Descriptor", "Clr", new Scope(converter.Scope), converter, null)
        {
            Assembly = MistAssembly.Ambient,
            Modifiers = Modifiers(Accessibility.Protected),
        };
        converter.NestedTypes.Add(descriptor);
        var window = register(new StructType("Window<>", "Probe", new Scope(null), null, null));
        window.Modifiers = window.Modifiers with { IsRef = true };
        window.TypeParametersList.Add(new TypeParameter("T", 0, window.Scope, window));
        var sink = register(new AbstractType("ISink<>", "Probe", new Scope(null), null, null));
        var parameter = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(parameter);
        sink.MethodsList.Add(pass(sink, parameter, Accessibility.Public));
        var outer = register(new ClassType("Outer", "Probe", new Scope(null), null, null) { BaseType = converter });
        var conformer = register(new ClassType("One", "Probe", new Scope(outer.Scope), outer, null));
        var closing = new ConstructedType(sink, [descriptor]);
        conformer.BaseAbstractTypes.Add(closing);
        outer.NestedTypes.Add(conformer);
        if(isQualified)
        {
            conformer.MethodsList.Add(pass(conformer, descriptor, Accessibility.Private, closing));
        }

        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.AddRange([window, sink, outer]);
        self.CompilationUnits.Add(unit);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(outer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var code = writer.ToString();
        var (returned, taken) = isResult ? ("Probe.Window<Clr.Converter.Descriptor>", "int") : ("int", "Probe.Window<Clr.Converter.Descriptor>");
        var name = isQualified ? "__Pass_One0" : "Pass";
        const string native = "System.Runtime.CompilerServices.Unsafe";
        Assert.Contains($"private {returned} {name}({taken} item)", code, StringComparison.Ordinal);
        Assert.Contains(isResult
            ? $"<\u01C0Result>(int item) where \u01C0Result : allows ref struct {{ var \u01C0returned = this.{name}(item); return {native}.As<{returned}, \u01C0Result>(ref {native}.AsRef(in \u01C0returned)); }}"
            : $"<\u01C0Input0>(\u01C0Input0 item) where \u01C0Input0 : allows ref struct => this.{name}({native}.As<\u01C0Input0, {taken}>(ref {native}.AsRef(in item)));", code, StringComparison.Ordinal);

        T register<T>(T type) where T : MemberType
        {
            type.Assembly = self;
            type.Modifiers = Modifiers(Accessibility.Public);
            _ = built.Model.RegisterType(type);
            return type;
        }

        Method pass(MemberType declaring, IMistType element, Accessibility access, IMistType? answered = null)
        {
            var held = new ConstructedType(window, [element]);
            IMistType returns = isResult ? held : integer;
            return new Method("Pass", returns, [new Parameter("item", isResult ? integer : held)], Modifiers(access))
            {
                DeclaringType = declaring,
                ImplementedClosing = answered,
                Body = DeclarationFragments.Returning(new DefaultExpression(HandBuiltModel.Node(), returns)),
            };
        }
    }

    [Fact]
    public void ADerivedStructsCopyIsAsWideAsItsBases()
    {
        var built = new HandBuiltModel();
        var self = built.Model.AddSelfAssembly("probe");
        var integer = built.Type("Int32");
        var sink = register(new AbstractType("ISink<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var parameter = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(parameter);
        sink.MethodsList.Add(new Method("Observe", integer, [new Parameter("item", parameter)], Modifiers(Accessibility.Public))
        {
            DeclaringType = sink,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)),
        });
        var outer = register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        var secret = register(new ClassType("Secret", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Private);
        var one = register(new StructType("One", "Probe", new Scope(outer.Scope), outer, null), Accessibility.Public);
        one.BaseAbstractTypes.Add(new ConstructedType(sink, [secret]));
        var derived = register(new StructType("Derived", "Probe", new Scope(outer.Scope), outer, null) { BaseType = one }, Accessibility.Public);
        outer.NestedTypes.AddRange([secret, one, derived]);
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.AddRange([sink, outer]);
        self.CompilationUnits.Add(unit);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        TypeEmitter.EmitTypeBody(outer, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);

        var code = writer.ToString();
        Assert.Contains("internal int Observe(Probe.Outer.Secret item)", code, StringComparison.Ordinal);
        Assert.Contains($"internal int {IdentifierSpelling.Generated("__mistDefault", "0")}(Probe.Outer.Secret item)", code, StringComparison.Ordinal);

        T register<T>(T type, Accessibility access) where T : MemberType
        {
            type.Assembly = self;
            type.Modifiers = Modifiers(access);
            _ = built.Model.RegisterType(type);
            return type;
        }
    }

    private static MemberModifiers Modifiers(Accessibility access)
    {
        return new MemberModifiers { Accessibility = access };
    }
}