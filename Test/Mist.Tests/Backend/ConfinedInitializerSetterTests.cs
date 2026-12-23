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
/// An init entry written after its construction goes through a top-level class, which can name only what the whole
/// assembly can (full-accessibility-model Requirement 8.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class ConfinedInitializerSetterTests
{
    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public, true)]
    [InlineData(Accessibility.Internal, Accessibility.Internal, true)]
    [InlineData(Accessibility.Private, Accessibility.Public, false)]
    [InlineData(Accessibility.Protected, Accessibility.Public, false)]
    [InlineData(Accessibility.Public, Accessibility.Private, false)]
    public void AnInitEntryIsWrittenWhereItsTypesCanBeNamed(Accessibility owner, Accessibility value, bool topLevel)
    {
        var built = new HandBuiltModel();
        var self = built.Model.AddSelfAssembly("probe");
        var node = HandBuiltModel.Node();
        var outer = Register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        var created = Register(new ClassType("Inner", "Probe", new Scope(outer.Scope), outer, null), owner);
        var held = Register(new ClassType("Held", "Probe", new Scope(outer.Scope), outer, null), value);
        outer.NestedTypes.AddRange([created, held]);
        var property = new Property("N", held, Modifiers(value)) { DeclaringType = created, Setter = new PropertyAccessor { IsInit = true } };
        created.PropertiesList.Add(property);
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.Add(outer);
        self.CompilationUnits.Add(unit);
        var entry = new ObjectInitializerAssignment(node, "N", new NewExpression(node, held, [], null, [], []), held, member: new PropertyResult(property, created, []));
        var creation = new NewExpression(node, created, [], null, [entry], []);
        var diagnostics = new DiagnosticBag();

        using var setters = ReadonlySetters.Enter([outer, created, held], built.Model.TypeInterner);
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        using var accessors = new InitializerAccessors(diagnostics);

        Assert.Equal(
            topLevel ? "global::__MistInitializerAccess.__Initialize_Probe_Outer_Inner_set_N(made, held);"
                : "MistInitializerWrites.Set<Probe.Outer.Inner, Probe.Outer.Held>(made, \"N\", held);",
            InitializerAccessors.Entry(creation, entry, property, "made", "held"));
        Assert.Empty(diagnostics.ToImmutableArray());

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