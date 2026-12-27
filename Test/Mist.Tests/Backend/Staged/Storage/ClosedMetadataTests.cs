using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.Backends.CSharpTranspiler.Staged.Waits;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Storage;

[Trait("Tier", "2")]
public sealed class ClosedMetadataTests
{
    [Fact]
    public void AnEmptyConstrainedTypeCannotExposeAnUnconstrainedClrDefinition()
    {
        var argument = HandBuiltModel.Class("Text");
        var definition = HandBuiltModel.Class("Host<>");
        var parameter = new TypeParameter("T", 0, definition.Scope, definition);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        definition.TypeParametersList.Add(parameter);
        var closing = new ConstructedType(definition, [argument]);

        var result = Choose(Type(definition, closing), Type(argument, argument));

        Assert.IsType<CsNamed>(result.Types[closing]);
    }

    [Fact]
    public void EachInnerCopyBelongsToItsConstructedOuter()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var inner = new ClassType("Inner<>", "Probe", null, outer, null);
        outer.NestedTypes.Add(inner);
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        inner.TypeParametersList.Add(new TypeParameter("U", 0, inner.Scope, inner));
        var parent = new ConstructedType(outer, [HandBuiltModel.Class("Text")]);
        var first = new ConstructedType(inner, [HandBuiltModel.Struct("Number")], parent);
        var second = new ConstructedType(inner, [HandBuiltModel.Struct("Point")], parent);

        var result = Choose(Type(inner, first), Type(inner, second), Type(outer, parent));

        Assert.Equal(result.Types[parent], Assert.IsType<CsNamed>(result.Types[first]).Parent);
        Assert.NotEqual(result.Types[first], result.Types[second]);
    }

    [Fact]
    public void TwoAttributeArgumentsSelectDistinctClosedDeclarations()
    {
        var baseType = new ClassType("Attribute", "System", null, null, null) { Assembly = MistAssembly.Ambient };
        var mark = HandBuiltModel.Class("MarkAttribute<>", baseType);
        mark.TypeParametersList.Add(new TypeParameter("T", 0, mark.Scope, mark));
        var target = HandBuiltModel.Class("Target");
        var first = new ConstructedType(mark, [HandBuiltModel.Class("First")]);
        var second = new ConstructedType(mark, [HandBuiltModel.Class("Second")]);
        target.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), first, [], []));
        target.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), second, [], []));

        var result = Choose(Type(mark, first), Type(mark, second), Type(target, target));

        Assert.NotEqual(result.Types[first], result.Types[second]);
        Assert.Equal([result.Types[first], result.Types[second]], result.Layouts[target].Attributes.Select(attribute => attribute.Type));
    }

    private static ClosedType Type(MemberType definition, IMistType closing)
    {
        return new ClosedType(closing, definition, new MemberTable(closing, null, [], [], [], []), [], []);
    }

    private static Representation Choose(params ClosedType[] declarations)
    {
        var program = new ClosedProgram(null, [.. declarations], [.. declarations.Select(type => type.Type)], []);
        return Representation.Choose(new AnalyzedProgram(program, [], []));
    }
}