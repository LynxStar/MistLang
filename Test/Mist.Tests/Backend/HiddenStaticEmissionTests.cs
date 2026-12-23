using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class HiddenStaticEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType integer = new("Int32", "Standard", null, null, null) { Modifiers = Public };

    [Theory]
    [InlineData("nothing", "return Size()")]
    [InlineData("a method", "return Outer.Size()")]
    [InlineData("a property", "return Outer.Size()")]
    [InlineData("a method of a base", "return Outer.Size()")]
    public void ABareStaticCallNamesItsOwnerWhereANearerTypeHoldsAnInstanceMemberOfItsName(string nearer, string expected)
    {
        var (outer, far) = (Declare("Outer"), Declare("Far"));
        var middle = Declare("Middle", outer);
        var own = Declare("Own", middle);
        middle.BaseType = far;
        var size = AddMethod(outer, "Size", Public with { IsStatic = true });
        if(nearer == "a property")
        {
            middle.PropertiesList.Add(new Property("Size", integer, Public) { DeclaringType = middle });
        }
        else if(nearer != "nothing")
        {
            _ = AddMethod(nearer == "a method" ? middle : far, "Size", Public);
        }

        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), size), [], integer, size, []);
        _ = AddMethod(own, "Get", Public, new ReturnStatement(call, integer));

        Assert.Contains(expected, Emit(outer), StringComparison.Ordinal);
    }

    private Method AddMethod(ClassType owner, string name, MemberModifiers modifiers, params Statement[] body)
    {
        var method = new Method(name, integer, [], modifiers) { DeclarationNode = HandBuiltModel.Node(), DeclaringType = owner, Body = HandBuiltModel.Block(body) };
        owner.MethodsList.Add(method);
        return method;
    }

    private ClassType Declare(string name, ClassType? declaring = null)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null) { Modifiers = Public };
        declaring?.NestedTypes.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private string Emit(ClassType type)
    {
        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TypeEmitter.Emit(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);
        return writer.ToString();
    }
}