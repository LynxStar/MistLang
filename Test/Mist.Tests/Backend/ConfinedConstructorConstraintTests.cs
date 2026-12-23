using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A <c>new(Key)</c> constraint is met by a public top-level interface, so where <c>Key</c> is not public the
/// parameter is built through a factory (generic-constraints Requirement 8.4).
/// </summary>
public sealed class ConfinedConstructorConstraintTests
{
    private readonly DeclarationFragments source = new();
    private readonly MistAssembly self;
    private readonly ClassType host;

    public ConfinedConstructorConstraintTests()
    {
        self = source.Built.Model.AddSelfAssembly("probe");
        host = Register(source.Class("Host"));
        var unit = new CompilationUnit { SourcePath = "host.mist" };
        unit.Types.Add(host);
        ConstructorConstraintInterfaces.Reset();
        self.CompilationUnits.Add(unit);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Internal, true)]
    [InlineData(Accessibility.Protected, true)]
    [InlineData(Accessibility.Private, true)]
    public void AConstraintIsConfinedByAClosedPositionThatIsNotPublic(Accessibility access, bool confined)
    {
        var key = Register(source.Class("Key", host, access));
        var parameter = Constrain(Register(source.Class("Maker<>", host)), key);
        var open = new ConstructedType(source.Class("Pair<,>", host), [key, parameter]);

        Assert.Equal(confined, ConstructorConstraintInterfaces.IsConfined(parameter));
        Assert.False(ConstructorConstraintInterfaces.IsConfined([source.Built.Type("Int32"), open]));
        Assert.Equal(confined, ClosingWitnesses.Factored([], [], new HashSet<TypeParameter>(), confined ? [parameter] : []).Contains(parameter));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Private, true)]
    public void AConstraintIsConfinedByATypeNestedInAGenericThatIsNotPublic(Accessibility access, bool confined)
    {
        var outer = Register(source.Class("Outer<>", host));
        outer.TypeParametersList.Add(new TypeParameter("K", 0, outer.Scope, outer));

        Assert.Equal(confined, ConstructorConstraintInterfaces.IsConfined([source.Class("Node", outer, access)]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Public, "public class Lock : Mist.Emission.CSharp.__IConstruct_Refusal_dHost_dKey<Lock>")]
    [InlineData(Accessibility.Internal, "public class Lock")]
    [InlineData(Accessibility.Private, "public class Lock")]
    public void ATypeClosingAConfinedConstraintImplementsNoInterface(Accessibility access, string declared)
    {
        var key = Register(source.Class("Key", host, access));
        var maker = Register(source.Class("Maker<>", host));
        _ = Constrain(maker, key);
        var made = Register(source.Class("Lock", host));
        made.ConstructorsList.Add(new Constructor("Lock", made, [new Parameter("k", key)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = made,
            Body = HandBuiltModel.Block(),
        });
        source.Built.Model.ConstructorConstraintClosures.RecordType(maker, [made], HandBuiltModel.Node());

        var lines = Emit(made);
        var makerLines = Emit(maker);

        Assert.Contains(declared, lines);
        Assert.Contains("private readonly System.Func<Refusal.Host.Key, T> __construct_T_0;", makerLines);
        Assert.Equal(access == Accessibility.Public, makerLines.Exists(line => line.StartsWith("where T : Mist.Emission.CSharp.__IConstruct_", StringComparison.Ordinal)));
        Assert.Equal(access == Accessibility.Public, ConstructorConstraintInterfaces.Used());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Private, true)]
    public void AnAbstractReadsAConfinedFactoryFromItsConformer(Accessibility access, bool answered)
    {
        var key = Register(source.Class("Key", host, access));
        var given = new AbstractType("IGive<>", "Refusal", new Scope(host.Scope), host, null) { Modifiers = host.Modifiers };
        host.NestedTypes.Add(given);
        _ = Constrain(Register(given), key);
        var made = Register(source.Class("Lock", host));
        var conformer = Register(source.Class("Gives", host));
        conformer.BaseAbstractTypes.Add(new ConstructedType(given, [made]));

        Assert.Equal(answered, Emit(given).Contains("System.Func<Refusal.Host.Key, T> __construct_T_0 { get; }"));
        Assert.Equal(answered, Emit(conformer).Exists(line => line.StartsWith(
            "System.Func<Refusal.Host.Key, Refusal.Host.Lock> Refusal.Host.IGive<Refusal.Host.Lock>.__construct_T_0 => ", StringComparison.Ordinal)));
    }

    private List<string> Emit(MemberType type)
    {
        var model = source.Built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var witnesses = ClosingWitnesses.Enter(model, diagnostics);
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private T Register<T>(T type) where T : MemberType
    {
        type.Assembly = self;
        _ = source.Built.Model.RegisterType(type);
        return type;
    }

    private static TypeParameter Constrain(MemberType owner, IMistType input)
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        parameter.ConstraintsList.Add(new ConstructorConstraint([input]));
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}