using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// A body run with a value of another type as its receiver (newtypes spec Requirement 10.1) answers each
// instance member from that receiver: through the receiver's construction when it is one, so a member typed
// by the definition's parameter reads as the receiver's argument, and as declared when it is not. A static
// member, and any request that admits no instance member, answers from the declaration around the body.
[Trait("Tier", "1")]
public sealed class ReceiverScopeConstructedMemberTests
{
    private static readonly ClassType Int32 = HandBuiltModel.Class("Int32");

    [Fact]
    public void AConstructedReceiversInstanceMembersAreReachedThroughItsConstruction()
    {
        var (box, value, size, get) = Box();
        var construction = new ConstructedType(box, [Int32]);
        var scope = new ReceiverScope(new Answering(new NotFoundResult()), construction);

        var field = Assert.IsType<FieldResult>(scope.Lookup(Request("value", MemberVisibility.InstanceAndStatic)));
        var property = Assert.IsType<PropertyResult>(scope.Lookup(Request("Size", MemberVisibility.InstanceAndStatic)));
        var group = Assert.IsType<MethodGroupResult>(scope.Lookup(Request("Get", MemberVisibility.InstanceAndStatic)));

        Assert.Same(value, field.Field);
        Assert.Same(box, field.DeclaringType);
        Assert.Same(construction, Assert.Single(field.BaseConstructions));
        Assert.Same(size, property.Property);
        Assert.Same(construction, Assert.Single(property.BaseConstructions));
        Assert.Same(get, Assert.Single(group.Methods));
        Assert.NotNull(group.Paths);
        Assert.Same(construction, Assert.Single(group.Paths[get]));
    }

    [Fact]
    public void APlainReceiversInstanceMemberIsReturnedAsDeclared()
    {
        var tiger = HandBuiltModel.Class("Tiger");
        var stripes = new Field("stripes", Int32, OwnershipKind.Unrestricted, new MemberModifiers());
        tiger.FieldsList.Add(stripes);
        var scope = new ReceiverScope(new Answering(new NotFoundResult()), tiger);

        var field = Assert.IsType<FieldResult>(scope.Lookup(Request("stripes", MemberVisibility.InstanceAndStatic)));

        Assert.Same(stripes, field.Field);
        Assert.Same(tiger, field.DeclaringType);
        Assert.Empty(field.BaseConstructions);
    }

    [Fact]
    public void AStaticMemberOfTheReceiverIsAskedOfTheDeclarationAroundTheBodyWithoutAReceiver()
    {
        var (box, _, _, _) = Box();
        var around = new Answering(new FieldResult(new Field("count", Int32, OwnershipKind.Unrestricted, new MemberModifiers()), HandBuiltModel.Class("Around"), []));
        var scope = new ReceiverScope(around, new ConstructedType(box, [Int32]));

        var found = scope.Lookup(Request("count", MemberVisibility.InstanceAndStatic));

        Assert.Same(around.Answer, found);
        Assert.Equal(Request("count", MemberVisibility.StaticOnly), Assert.Single(around.Asked));
    }

    [Theory]
    [InlineData(nameof(MemberVisibility.StaticOnly))]
    [InlineData(nameof(MemberVisibility.None))]
    public void ARequestAdmittingNoInstanceMemberPassesTheReceiverUnanswered(string admitted)
    {
        var visibility = Enum.Parse<MemberVisibility>(admitted);
        var (box, _, _, _) = Box();
        var around = new Answering(new TypeResult(Int32));
        var scope = new ReceiverScope(around, new ConstructedType(box, [Int32]));

        var found = scope.Lookup(Request("value", visibility));

        Assert.Same(around.Answer, found);
        Assert.Equal(Request("value", visibility), Assert.Single(around.Asked));
    }

    /// <summary>
    /// <c>class Box&lt;T&gt; { T value; T Size { get; } T Get(); static int count; }</c>, every member typed by
    /// the definition's own parameter except the static one.
    /// </summary>
    private static (ClassType Box, Field Value, Property Size, Method Get) Box()
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        var value = new Field("value", parameter, OwnershipKind.Unrestricted, new MemberModifiers());
        var count = new Field("count", Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true });
        box.FieldsList.AddRange([value, count]);
        var size = new Property("Size", parameter, new MemberModifiers());
        box.PropertiesList.Add(size);
        var get = DeclarationFragments.Method(box, "Get", parameter);

        return (box, value, size, get);
    }

    private static LookupRequest Request(string name, MemberVisibility visibility)
    {
        return new LookupRequest(name, visibility, null);
    }

    /// <summary>The declaration around the body: records each request that reaches it and answers them all alike.</summary>
    private sealed class Answering(LookupResult answer) : Scope(null)
    {
        public LookupResult Answer { get; } = answer;

        public List<LookupRequest> Asked { get; } = [];

        protected override LookupResult LookupSelf(LookupRequest request)
        {
            Asked.Add(request);
            return Answer;
        }
    }
}