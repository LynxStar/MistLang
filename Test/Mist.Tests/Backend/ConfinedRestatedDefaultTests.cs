using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
        var sink = Register(new AbstractType("ISink<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var parameter = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(parameter);
        sink.MethodsList.Add(new Method("Observe", integer, [new Parameter("item", parameter)], Modifiers(Accessibility.Public))
        {
            DeclaringType = sink,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)),
        });
        var outer = Register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        var hidden = Register(new ClassType("Secret", "Probe", new Scope(outer.Scope), outer, null), secret);
        var conformer = Register(new ClassType("One", "Probe", new Scope(outer.Scope), outer, null), one);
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

        T Register<T>(T type, Accessibility access) where T : MemberType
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