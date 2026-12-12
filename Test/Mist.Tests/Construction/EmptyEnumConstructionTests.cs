using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class EmptyEnumConstructionTests
{
    private readonly StructType byteType = new("Byte", "Standard", null, null, null);
    private readonly StructType longType = new("Int64", "Standard", null, null, null);
    private readonly EnumTypeBuilder builder;

    public EmptyEnumConstructionTests()
    {
        var model = new ProgramModelClass();
        _ = model.RegisterType(byteType);
        _ = model.RegisterType(longType);
        var context = new BuilderContext(model, new DiagnosticBag(), NullAmbientTypeProvider.Instance);
        builder = new EnumTypeBuilder(context, context.Resolver);
    }

    [Fact]
    public void AbsentMemberListWithoutAnnotationLeavesNoMembersAndUsesByte()
    {
        var enumeration = Build(annotation: null);

        Assert.Empty(enumeration.MembersList);
        Assert.Same(byteType, enumeration.UnderlyingType);
    }

    [Fact]
    public void AbsentMemberListWithAnnotationLeavesNoMembersAndKeepsTheAnnotatedType()
    {
        var annotation = new TypeReferenceNode
        {
            First = new PrimitiveSingleTypeRefSingleTypeRefNode { PrimitiveType = new LongTypePrimitiveTypeNode() },
        };

        var enumeration = Build(annotation);

        Assert.Empty(enumeration.MembersList);
        Assert.Same(longType, enumeration.UnderlyingType);
    }

    private EnumType Build(TypeReferenceNode? annotation)
    {
        var declaration = new EnumDeclarationNode
        {
            Name = MistTypeGenerator.MakeToken("Empty"),
            Members = null,
            Attributes = [],
            Modifiers = [],
        };
        if(annotation is not null)
        {
            declaration.Type = annotation;
            declaration.TypeAnnotation = annotation;
        }

        var enumeration = new EnumType("Empty", "Probe", null, null, declaration);
        builder.Build(enumeration);
        return enumeration;
    }
}