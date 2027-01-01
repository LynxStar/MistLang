using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StampableConstraintTests
{
    private readonly DeclarationFragments f = new();
    private readonly StructType integer = new("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    private readonly KeywordConstraint stampable = new(TypeParameterConstraintKind.Stampable);

    private ClassType Text => f.Built.Type("String");
    private ConstraintClosureRegistry Registry => f.Built.Model.ConstructorConstraintClosures;

    [Theory]
    [InlineData("int", true)]
    [InlineData("Good", true)]
    [InlineData("Box<int>", true)]
    [InlineData("string", false)]
    [InlineData("Bad", false)]
    [InlineData("Box<string>", false)]
    public void ConcreteArgumentsMustHaveStampableStorage(string name, bool accepted)
    {
        var argument = name switch
        {
            "int" => (IMistType)integer,
            "string" => Text,
            "Good" => Item("Good", integer),
            "Bad" => Item("Bad", Text),
            _ => Box(name == "Box<int>" ? integer : Text),
        };

        Registry.RecordType(Gate(), [argument], HandBuiltModel.Node(21));

        Check(Assert.Single(Registry.Closings), accepted);
    }

    [Theory]
    [InlineData("type", null, false)]
    [InlineData("type", TypeParameterConstraintKind.Struct, false)]
    [InlineData("type", TypeParameterConstraintKind.Default, false)]
    [InlineData("type", TypeParameterConstraintKind.Stampable, true)]
    [InlineData("method", null, false)]
    [InlineData("method", TypeParameterConstraintKind.Struct, false)]
    [InlineData("method", TypeParameterConstraintKind.Stampable, true)]
    [InlineData("alias", null, false)]
    [InlineData("alias", TypeParameterConstraintKind.Stampable, true)]
    public void ForwardingRequiresAStampableGuarantee(string site, TypeParameterConstraintKind? guarantee, bool accepted)
    {
        var use = f.Class("Use");
        var method = DeclarationFragments.Method(use, "Forward", f.Built.Type("Void"));
        var alias = f.Alias("Alias<>", HandBuiltModel.Struct("Box"));
        var type = f.Class("Forward<>");
        var argument = site switch
        {
            "alias" => DeclarationFragments.Parameter(alias, alias.Scope, "T"),
            "method" => DeclarationFragments.Parameter(method, method.Scope, "T"),
            _ => DeclarationFragments.Parameter(type, type.Scope, "T"),
        };
        if(guarantee is { } kind)
        {
            argument.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        if(site == "method")
        {
            argument.DeclaringMethod = method;
            RecordNeed(use, argument);
        }
        else
        {
            var gate = Gate();
            if(site == "alias")
            {
                alias.AliasedType = new ConstructedType(gate, [argument]);
            }

            Registry.RecordType(gate, [argument], HandBuiltModel.Node(21), boundIn: argument.Scope);
        }

        Check(Assert.Single(Registry.OpenClosings), accepted);
    }

    [Theory]
    [InlineData("method", "int", true)]
    [InlineData("method", "string", false)]
    [InlineData("alias", "int", true)]
    [InlineData("alias", "string", false)]
    public void MethodAndAliasArgumentsMustBeStampable(string site, string name, bool accepted)
    {
        IMistType argument = name == "int" ? integer : Text;
        if(site == "method")
        {
            RecordNeed(f.Class("Use"), argument);
        }
        else
        {
            var alias = f.Alias("Alias<>", HandBuiltModel.Struct("Box"));
            var parameter = DeclarationFragments.Parameter(alias, alias.Scope, "T");
            parameter.ConstraintsList.Add(stampable);
            alias.AliasedType = Box(parameter);
            Registry.RecordType(alias, [argument], HandBuiltModel.Node(21));
        }

        Check(Assert.Single(Registry.Closings), accepted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AssociatedSlotsRequireStampableFillers(bool structure)
    {
        var storage = f.Abstract("Storage");
        var slot = new TypeSlot("Item", 0, storage.Scope, storage);
        slot.ConstraintsList.Add(stampable);
        storage.TypeSlotsList.Add(slot);
        var concrete = f.Struct("Concrete");
        concrete.BaseAbstractTypes.Add(storage);
        if(structure)
        {
            var declaration = ParsedSyntax.Parse("public struct Item { public int Value; }", MistParser.WithPositions.ParseTypeDeclaration);
            var item = new StructType("Item", "Probe", concrete.Scope, concrete, declaration)
            {
                Modifiers = DeclarationFragments.Public,
            };
            item.FieldsList.Add(new Field("Value", integer, default, DeclarationFragments.Public) { DeclaringType = item });
            concrete.NestedTypes.Add(item);
            f.Types.Add(item);
        }
        else
        {
            _ = f.Class("Item", concrete);
        }

        var findings = f.Run(new ConformanceAnalyzer());

        Assert.Equal(structure ? [] : ["MIST0192"], findings.Select(error => error.Number.Value));
        Assert.All(findings, error =>
        {
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Contains("stampable", error.Message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("int,int", true)]
    [InlineData("int,string", false)]
    [InlineData("empty", true)]
    [InlineData("open", false)]
    [InlineData("struct", false)]
    [InlineData("stampable", true)]
    public void EachPackElementMustBeStampable(string shape, bool accepted)
    {
        var gate = Gate();
        gate.TypeParametersList[0].PackKind = TypePackKind.Unbracketed;
        var forward = f.Class("Forward<>");
        var argument = DeclarationFragments.Parameter(forward, forward.Scope, "TArgs");
        argument.PackKind = TypePackKind.Unbracketed;
        if(shape is "struct" or "stampable")
        {
            argument.ConstraintsList.Add(shape == "stampable" ? stampable : new KeywordConstraint(TypeParameterConstraintKind.Struct));
        }

        IMistType[] elements = shape switch
        {
            "int,int" => [integer, integer],
            "int,string" => [integer, Text],
            "empty" => [],
            _ => [new SpreadType(argument)],
        };
        Registry.RecordType(gate, [Lift(elements)], HandBuiltModel.Node(21));

        var closing = Assert.Single(Registry.Closings);
        Assert.Equal(accepted, ConstraintAnalyzer.Admits(closing, f.Built.Interner, f.Built.Model.Clones));
        Findings(accepted ? 0 : 1, "stampable");
    }

    [Theory]
    [InlineData("int", false, 0)]
    [InlineData("string", false, 1)]
    [InlineData("int", true, 0)]
    [InlineData("string", true, 2)]
    public void SiblingBoundsUseTheSameClosingForEachElement(string key, bool pack, int errors)
    {
        var keyed = f.Abstract("IKeyed<>");
        _ = DeclarationFragments.Parameter(keyed, keyed.Scope, "K");
        var value = f.Struct("Value");
        value.BaseAbstractTypes.Add(f.Built.Interner.GetOrCreateConstructedType(keyed, [integer]));
        var gate = f.Class("Gate<,>");
        var k = DeclarationFragments.Parameter(gate, gate.Scope, "K");
        var v = DeclarationFragments.Parameter(gate, gate.Scope, "V");
        if(pack)
        {
            v.PackKind = TypePackKind.Unbracketed;
        }

        var bound = new TypeConstraint(f.Built.Interner.GetOrCreateConstructedType(keyed, [k]));
        v.ConstraintsList.AddRange([stampable, bound]);
        Registry.RecordType(gate, [key == "int" ? integer : Text, pack ? Lift(value, value) : value], HandBuiltModel.Node(21));

        var closing = Assert.Single(Registry.Closings, c => c.Parameter == v);
        var element = closing with { Argument = value, Closing = closing.Closing.With(v, value) };
        Assert.Null(ConstraintAnalyzer.DecideArgument(element, stampable, f.Built.Interner, f.Built.Model.Clones));
        Assert.Equal(errors == 0 ? null : "MIST0178",
            ConstraintAnalyzer.DecideArgument(element, bound, f.Built.Interner, f.Built.Model.Clones)?.Number.Value);
        Assert.Equal(errors == 0, ConstraintAnalyzer.Admits(closing, f.Built.Interner, f.Built.Model.Clones));
        Findings(errors, "IKeyed<string>");
    }

    private void RecordNeed(ClassType use, IMistType argument)
    {
        var method = DeclarationFragments.Method(use, "Need", f.Built.Type("Void"));
        var required = DeclarationFragments.Parameter(method, method.Scope, "T");
        required.DeclaringMethod = method;
        required.ConstraintsList.Add(stampable);
        Registry.RecordMethod(method, [argument], TypeSubstitution.Empty.With(required, argument), HandBuiltModel.Node(21));
    }

    private void Check(TypeArgumentClosing closing, bool accepted)
    {
        var decision = ConstraintAnalyzer.DecideArgument(closing, stampable, f.Built.Interner, f.Built.Model.Clones);
        Assert.Equal(accepted ? null : "MIST0178", decision?.Number.Value);
        Findings(accepted ? 0 : 1, "stampable");
    }

    private void Findings(int count, string message)
    {
        var findings = f.Run(new ConstraintAnalyzer());
        Assert.Equal(count, findings.Count);
        Assert.All(findings, error =>
        {
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal("MIST0178", error.Number.Value);
            Assert.Equal(22, error.Position().Start.Column);
            Assert.Contains(message, error.Message, StringComparison.Ordinal);
        });
    }

    private ClassType Gate()
    {
        var gate = f.Class("Gate<>");
        DeclarationFragments.Parameter(gate, gate.Scope, "T").ConstraintsList.Add(stampable);
        return gate;
    }

    private LiftedType Lift(params IMistType[] elements)
    {
        return new LiftedType(f.Built.Type("Type"), new TypePackValue(elements));
    }

    private StructType Item(string name, IMistType item)
    {
        var type = f.Struct(name);
        type.FieldsList.Add(new Field("Item", item, default, DeclarationFragments.Public) { DeclaringType = type });
        return type;
    }

    private ConstructedType Box(IMistType argument)
    {
        var box = f.Struct("Box<>");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.FieldsList.Add(new Field("Item", item, default, DeclarationFragments.Public) { DeclaringType = box });
        return new ConstructedType(box, [argument]);
    }
}