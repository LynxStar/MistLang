using Mist.Backends.CSharpTranspiler.Emitter.Declarations;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Declarations;

[Trait("Tier", "2")]
public sealed class ClosedMetadataTests
{
    [Fact]
    public void OnlyTheReachedCopySubstitutesBothConstrainedOwnersAndInnerArguments()
    {
        var assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var outer = HandBuiltModel.Class("Host<>");
        var inner = new ClassType("Item<>", "Probe", null, outer, null);
        outer.NestedTypes.Add(inner);
        var first = new TypeParameter("T", 0, outer.Scope, outer);
        first.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        var second = new TypeParameter("U", 0, inner.Scope, inner);
        second.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        outer.TypeParametersList.Add(first);
        inner.TypeParametersList.Add(second);
        inner.FieldsList.Add(new Field("A", first, default, default) { DeclaringType = inner });
        inner.FieldsList.Add(new Field("B", second, default, default) { DeclaringType = inner });
        var text = HandBuiltModel.Class("Text");
        var number = HandBuiltModel.Struct("Number");
        var use = HandBuiltModel.Class("Use");
        outer.Assembly = inner.Assembly = use.Assembly = text.Assembly = number.Assembly = assembly;
        var parent = new ConstructedType(outer, [text]);
        var child = new ConstructedType(inner, [number], parent);
        use.FieldsList.Add(new Field("Value", child, default, default) { DeclaringType = use });
        var queue = new CloseDeclarations(_ => throw new InvalidOperationException());

        var program = queue.From(null, [outer, use]);

        Assert.Same(parent, Assert.Single(program.Declarations, type => type.Declaration == outer).Type);
        var copy = Assert.Single(program.Declarations, type => type.Declaration == inner);
        Assert.Same(child, copy.Type);
        Assert.Same(text, copy.Fields[0].Type);
        Assert.Same(number, copy.Fields[1].Type);
    }
}