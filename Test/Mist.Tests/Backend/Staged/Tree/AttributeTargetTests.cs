using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Safety;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.Backends.CSharpTranspiler.Staged.Tree;
using Mist.Backends.CSharpTranspiler.Staged.Waits;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Tree;

public sealed class AttributeTargetTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void AFieldUsesTheAttributeOfItsOwnClosing()
    {
        var owner = HandBuiltModel.Struct("Entry");
        var definition = HandBuiltModel.Class("Mark<>");
        var closing = new ConstructedType(definition, [owner]);
        var field = new Field("Next", owner, default, default) { DeclaringType = owner };
        field.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), closing, [], []));
        var table = new MemberTable(owner, null, [new ClosedField(field, owner, null)], [], [], []);
        var program = new ClosedProgram(null, [new ClosedType(owner, owner, table, [], [])], [owner, closing], []);
        var layout = new TypeLayout(CsKind.Struct, [], [], [])
        {
            Fields = ImmutableDictionary<Field, FieldLayout>.Empty.Add(field, new FieldLayout(Accessibility.Public, false)),
        };
        var mark = new CsNamed("Probe", "ClosedMark");
        var representation = new Representation(new AnalyzedProgram(program, [], []),
            ImmutableDictionary<IMistType, CsType>.Empty.Add(owner, new CsNamed("Probe", "Entry")).Add(closing, mark),
            ImmutableDictionary<IMistType, OptionalStorage>.Empty, ImmutableDictionary<MethodKey, CsSignature>.Empty,
            ImmutableDictionary<IMistType, FunctionStorage>.Empty, ImmutableDictionary<IMistType, TypeLayout>.Empty.Add(owner, layout));
        var safe = new WaitSafeProgram(representation, ImmutableDictionary<Suspend, ImmutableArray<Survivor>>.Empty);

        var result = Assert.Single(TreeBuilder.Build(safe, new Dictionary<DeclaredType, string>()).Files).Declaration;

        Assert.Empty(result.Attributes);
        Assert.Same(mark, Assert.Single(Assert.Single(result.Fields).Attributes).Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyTheOperatorCarriesTheWrittenMetadata()
    {
        var type = HandBuiltModel.Struct("Quantity");
        var key = MethodKey.Plain(new Method("Add", type, [], default) { DeclaringType = type });
        var layout = new TypeLayout(CsKind.Struct, [], [], [])
        {
            Operators = ImmutableDictionary<MethodKey, OperatorLayout>.Empty.Add(key, new OperatorLayout("+", false)),
        };
        var owner = new CsNamed("Probe", "Quantity");
        var mark = new CsAttribute(new CsNamed("Probe", "Mark"), []);
        var signature = new CsSignature(owner, "Add", owner, true, [owner]) { Attributes = [mark] };
        var method = new CsMethod(Accessibility.Public, signature, [new CsLocal("input", owner, false)], null, new CsBlock([]))
        {
            ParameterAttributes = [[mark]],
        };

        var surface = TreeBuilder.Surface(layout, key, method).ToArray();

        var op = Assert.Single(surface, item => item.Operator is not null);
        Assert.Same(mark, Assert.Single(op.Signature.Attributes));
        Assert.Same(mark, Assert.Single(Assert.Single(op.ParameterAttributes)));
        var helper = Assert.Single(surface, item => item.Operator is null);
        Assert.Empty(helper.Signature.Attributes);
        Assert.Empty(helper.ParameterAttributes);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AGeneratedReceiverPrecedesTheWrittenParameterTargets()
    {
        var type = HandBuiltModel.Class("Value");
        var parameter = new Parameter("input", type);
        parameter.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), type, [], []));
        var method = new Method("Read", type, [new Parameter("first", type), parameter], default);
        var mark = new CsNamed("Probe", "Marker");

        var targets = TreeBuilder.ParameterAttributes(method, _ => mark, true);

        Assert.Empty(targets[0]);
        Assert.Empty(targets[1]);
        Assert.Same(mark, Assert.Single(targets[2]).Type);
    }
}