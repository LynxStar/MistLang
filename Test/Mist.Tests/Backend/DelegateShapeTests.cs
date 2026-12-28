// Mist's structural func and a CLR delegate of the same signature are ONE type to Mist, so nothing in the
// model or in a program's output distinguishes them -- a sample passing a func where a Predicate is declared
// fails at the C# compiler, a whole pipeline away from the predicate deciding it.

using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

public sealed class DelegateShapeTests
{
    private static readonly ClassType Arg = Declare("Arg", "Probe");

    private static readonly ClassType Result = Declare("Result", "Probe");

    private static readonly FunctionType Function = new([Arg], Result);

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void ADelegateAnIntrinsicTakesIsHeldByItsShapeAndRemembered(bool nominal)
    {
        var declared = nominal ? Delegate(Arg, Result) : (IMistType)Function;

        var projected = Assert.IsType<FunctionType>(DelegateShape.Projected(declared, new TypeInterner()));

        Assert.Equal([Arg], projected.ParameterTypes);
        Assert.Same(Result, projected.ReturnType);
        Assert.Same(nominal ? declared : null, projected.ClrDelegateType);
    }

    private static ClassType Delegate(IMistType parameter, IMistType result)
    {
        var declared = Declare("Named", "Probe");
        declared.BaseType = Declare("MulticastDelegate", "System");

        declared.MethodsList.Add(new Method(
            "Invoke", result, [new Parameter("value", parameter)], new MemberModifiers()));

        return declared;
    }

    private static ClassType Declare(string name, string namespaceName)
    {
        return new ClassType(name, namespaceName, parentScope: null, declaringType: null, declarationNode: null);
    }
}