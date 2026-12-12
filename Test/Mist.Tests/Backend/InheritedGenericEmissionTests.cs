using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class InheritedGenericEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private readonly HandBuiltModel built = new();
    private readonly Storm.Runtime.SyntaxNode node = HandBuiltModel.Node();

    [Theory]
    [InlineData(false, "int")]
    [InlineData(true, "U")]
    public void AnInheritedMemberSpellsTheArgumentOfItsConstructedBase(bool open, string spelling)
    {
        var container = Container(autoProperty: false);
        var box = HandBuiltModel.Struct(open ? "Renamed<>" : "IntBox");
        IMistType argument = open ? DeclarationFragments.Parameter(box, box.Scope, "U") : built.Type("Int32");
        box.BaseType = new ConstructedType(container, [argument]);
        var text = EmitStruct(box);

        Assert.Contains($"{spelling} Get()", text);
        Assert.Contains($"Container<{spelling}> With({spelling} replacement)", text);
        Assert.Contains($"__Container_ctor({spelling} value)", text);
        Assert.Contains($"new global::Probe.Container<{spelling}>(replacement)", text);
        Assert.DoesNotMatch(BaseParameter(), text);
    }

    [Fact]
    public void ATwoLevelChainComposesBothClauses()
    {
        var container = Container(autoProperty: false);
        var renamed = HandBuiltModel.Struct("Renamed<>");
        var parameter = DeclarationFragments.Parameter(renamed, renamed.Scope, "U");
        renamed.BaseType = new ConstructedType(container, [parameter]);
        renamed.ConstructorsList.Add(new Constructor("Renamed", renamed,
            [new Parameter("value", parameter), new Parameter("tag", built.Type("Int32"))], Public)
        {
            DeclaringType = renamed,
            Body = HandBuiltModel.Block(),
        });
        var deep = HandBuiltModel.Struct("Deep");
        deep.BaseType = new ConstructedType(renamed, [built.Type("String")]);
        var text = EmitStruct(deep);

        Assert.Contains("string Get()", text);
        Assert.Contains("__Container_ctor(string value)", text);
        Assert.Contains("__Renamed_ctor(string value, int tag)", text);
        Assert.DoesNotMatch(BaseParameter(), text);
        Assert.DoesNotMatch(new Regex(@"\bU\b"), text);
    }

    [Theory]
    [InlineData(false, "private IntHeld(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)")]
    [InlineData(true, "private RenamedHeld(U p0, global::Mist.Emission.CSharp.__StructInit marker)")]
    public void AnInheritedAutoPropertyIsCarriedByTheAncestorFactoryAsTheBaseClauseClosesIt(bool open, string factory)
    {
        var held = Container(autoProperty: true);
        var derived = HandBuiltModel.Struct(open ? "RenamedHeld<>" : "IntHeld");
        var integer = built.Type("Int32");
        IMistType argument = open ? DeclarationFragments.Parameter(derived, derived.Scope, "U") : integer;
        derived.BaseType = new ConstructedType(held, [argument]);
        if(!open)
        {
            derived.FieldsList.Add(new Field("Extra", integer, OwnershipKind.Unrestricted, Public) { DeclaringType = derived });
        }

        var text = EmitStruct(derived);

        Assert.Contains(factory, text.Split('\n').Select(line => line.Trim()));
        Assert.DoesNotMatch(BaseParameter(), text);
    }

    private StructType Container(bool autoProperty)
    {
        var type = HandBuiltModel.Struct(autoProperty ? "Held<>" : "Container<>");
        type.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var parameter = DeclarationFragments.Parameter(type, type.Scope, "T");
        var self = new ConstructedType(type, [parameter]);
        var constructor = new Constructor(MistType.StripArity(type.Name), self, [new Parameter("value", parameter)], Public)
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(),
        };
        type.ConstructorsList.Add(constructor);

        if(autoProperty)
        {
            type.PropertiesList.Add(new Property("Value", parameter, Public)
            {
                DeclaringType = type,
                Getter = new PropertyAccessor { IsAuto = true },
            });
            return type;
        }

        var field = new Field("Value", parameter, OwnershipKind.Unrestricted, Public) { DeclaringType = type };
        type.FieldsList.Add(field);
        type.MethodsList.Add(new Method("Get", parameter, [], Public)
        {
            DeclaringType = type,
            Body = DeclarationFragments.Returning(new FieldReferenceExpression(node, field)),
        });
        var replacement = new Parameter("replacement", parameter);
        type.MethodsList.Add(new Method("With", self, [replacement], Public)
        {
            DeclaringType = type,
            Body = DeclarationFragments.Returning(new NewExpression(node, self,
                [new LocalReferenceExpression(node, new LocalVariable(replacement.Name, parameter) { Parameter = replacement })],
                constructor, [], [parameter])),
        });
        return type;
    }

    private string EmitStruct(StructType type)
    {
        var model = built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    [GeneratedRegex(@"\bT\b")]
    private static partial Regex BaseParameter();
}