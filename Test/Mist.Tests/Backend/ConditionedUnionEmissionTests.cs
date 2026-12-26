using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConditionedUnionEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionClosesWhereAnEmittedMemberWritesIt(bool alsoUnguarded)
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<,>");
        var tag = HandBuiltModel.Class("Tag<>");
        _ = built.Model.RegisterType(box);
        _ = built.Model.RegisterType(tag);
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        var guard = DeclarationFragments.Parameter(box, box.Scope, "U");
        _ = DeclarationFragments.Parameter(tag, tag.Scope, "K");
        var number = HandBuiltModel.Struct("Int32");
        var text = built.Type("String");
        var written = built.Interner.GetOrCreateUnionType([tagOf(item), number]);
        var check = DeclarationFragments.Method(box, "Check", written);
        check.EnclosingConditions.Add(new TypeParameter("U", guard.Ordinal, box.Scope, box)
        {
            EnclosingParameter = guard,
            ConstraintsList = { new KeywordConstraint(TypeParameterConstraintKind.Struct) },
        });
        if(alsoUnguarded)
        {
            _ = DeclarationFragments.Method(box, "Always", written);
        }

        _ = built.Interner.GetOrCreateUnionType([item, text]);
        _ = built.Interner.GetOrCreateConstructedType(box, [number, number]);
        _ = built.Interner.GetOrCreateConstructedType(box, [text, text]);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Contains(built.Interner.UnionTypes, union => union.Constituents.Contains(tagOf(number)));
        Assert.Equal(alsoUnguarded, built.Interner.UnionTypes.Any(union => union.Constituents.Contains(tagOf(text))));

        ConstructedType tagOf(IMistType argument)
        {
            return built.Interner.GetOrCreateConstructedType(tag, [argument]);
        }
    }
}