using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ConditionalAccessBindingTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType box = HandBuiltModel.Class("Box<>");
    private readonly TypeParameter item;

    private ClassType Integer => f.Built.Type("Int32");

    public ConditionalAccessBindingTests()
    {
        box.Assembly = f.Built.Model.AddSelfAssembly("Probe");
        item = DeclarationFragments.Parameter(box, box.Scope, "T");
        box.FieldsList.Add(new Field("Held", item, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box, Scope = box.Scope });
        f.Register(box);
        _ = f.Local("maybe", Optional(Close(Integer)));
        _ = f.Local("sure", Close(Integer));
    }

    [Fact]
    public void AReceiverThatIsNeverAbsentKeepsAnUnreportedErrorType()
    {
        var access = Assert.IsType<MemberAccessExpression>(f.BindPostfix("sure?.Held", f.Binding));

        Assert.Same(ErrorType.Instance, access.Type);
        Assert.True(access.IsConditional);
        Assert.False(access.IsFailed);
        Assert.Null(access.Member);
        Assert.Null(access.BoundReceiverType);
        Assert.Null(access.PresentType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Empty(f.Built.Model.ConstructorConstraintClosures.MemberClosings);
    }

    [Fact]
    public void AGenericFieldIsClosedRecordedAndLifted()
    {
        var access = Assert.IsType<MemberAccessExpression>(f.BindPostfix("maybe?.Held", f.Binding));

        Assert.Same(Integer, access.PresentType);
        Assert.Same(Optional(Integer), access.Type);
        Assert.Same(Close(Integer), access.BoundReceiverType);
        Assert.Same(Assert.Single(box.FieldsList), Assert.IsType<FieldResult>(access.Member).Field);
        Assert.Contains(f.Built.Model.ConstructorConstraintClosures.MemberClosings, closing => ReferenceEquals(closing.Node, access.Node));
    }

    [Fact]
    public void AGetterHiddenBehindAnUnknownClosingIsReportedOnceAndKeepsItsMember()
    {
        var self = new ThisExpression(HandBuiltModel.Node(), Close(item));
        var field = Assert.Single(box.FieldsList);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), self, "Held", item, member: new FieldResult(field, self.Type, []));
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", item));
        var property = new Property("Next", Integer, DeclarationFragments.Public)
        {
            DeclaringType = box,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, item))),
            },
        };
        box.PropertiesList.Add(property);
        f.Builder.StorageWrites.MarkComplete(property);
        _ = f.Local("widened", Optional(Close(UnknownType.Instance)));

        var access = Assert.IsType<MemberAccessExpression>(f.BindPostfix("widened?.Next", f.Binding));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0395", diagnostic.Number.Value);
        Assert.Same(ErrorType.Instance, access.Type);
        Assert.True(access.IsFailed);
        Assert.Same(property, Assert.IsType<PropertyResult>(access.Member).Property);
        Assert.Null(access.BoundReceiverType);
        Assert.Null(access.PresentType);
    }

    [Theory]
    [InlineData("((Box<Int32>?)(sure?.Held))?.Nope", true)]
    [InlineData("((Box<Int32>?)sure)?.Nope", false)]
    [InlineData("((Box<Int32>?)(sure?.Held))?.Held", null)]
    public void AMissingMemberIsDeferredOnlyOnAReceiverAwaitingAnalysis(string text, bool? isDeferred)
    {
        var bound = f.BindPostfix(text, f.Binding);

        Assert.Equal(isDeferred is false ? 1 : 0, f.Diagnostics.ToImmutableArray().Length);
        if(isDeferred is true)
        {
            var error = Assert.IsType<ErrorExpression>(bound);
            Assert.NotNull(error.DeferredDiagnostic);
            Assert.Same(Assert.Single(error.Children), Assert.Single(error.FallbackInputs));
            Assert.NotSame(error.Node, error.Children[0].Node);
        }
        else
        {
            Assert.Equal(isDeferred is false, Assert.IsType<MemberAccessExpression>(bound).IsFailed);
        }
    }

    [Fact]
    public void ADropOfAValueWithoutOneIsAnErrorWithoutChildrenAtTheAskingNode()
    {
        var node = HandBuiltModel.Node(50);

        var error = Assert.IsType<ErrorExpression>(
            PostfixBinder.BindDrop(node, f.Local("number", Integer), isImplicit: false, f.Binding, f.Builder));

        Assert.Same(node, error.Node);
        Assert.Empty(error.Children);
    }

    private ConstructedType Close(IMistType argument)
    {
        return f.Built.Interner.GetOrCreateConstructedType(box, [argument]);
    }

    private IMistType Optional(IMistType type)
    {
        return f.Built.Interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
    }
}