using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Contracts.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class StorageAccessDecisionTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void AReceiverUsesItsNamedOrInstanceTypeAndNarrowsOnlyConditionalAccesses(bool isMember, bool isStatic, bool isConditional)
    {
        var instanceType = HandBuiltModel.Class("Instance");
        var namedType = HandBuiltModel.Class("Named");
        var presentType = HandBuiltModel.Class("Present");
        var callee = new Value(HandBuiltModel.Class("Result"));
        var receiver = new Value(instanceType);
        var selected = isStatic ? namedType : instanceType;
        var narrowingCalls = 0;
        var nodes = Stub<IStorageNodes>((method, arguments) =>
        {
            switch(method)
            {
                case nameof(IStorageNodes.Kind):
                    return ReferenceEquals(arguments[0], callee)
                        ? isMember ? StorageNodeKind.MemberAccess : StorageNodeKind.Other
                        : isStatic ? StorageNodeKind.TypeReference : StorageNodeKind.Other;
                case nameof(IStorageNodes.Receiver):
                    Assert.Same(callee, arguments[0]);
                    return receiver;
                case nameof(IStorageNodes.ReferencedType):
                    Assert.Same(receiver, arguments[0]);
                    return namedType;
                case nameof(IStorageNodes.IsConditional):
                    Assert.Same(callee, arguments[0]);
                    return isConditional;
                default:
                    throw new InvalidOperationException(method);
            }
        });
        var closings = Stub<IStorageClosings>((method, arguments) =>
        {
            Assert.Equal(nameof(IStorageClosings.NonVoidPortion), method);
            Assert.Same(selected, Assert.Single(arguments));
            narrowingCalls++;
            return presentType;
        });

        var found = new StorageAccesses(closings, nodes).ReceiverType(callee);

        Assert.Same(!isMember ? null : isConditional ? presentType : selected, found);
        Assert.Equal(isMember && isConditional ? 1 : 0, narrowingCalls);
    }

    private static T Stub<T>(Func<string, object?[], object?> answer) where T : class
    {
        var stub = DispatchProxy.Create<T, Facts>();
        ((Facts)(object)stub).Answer = answer;
        return stub;
    }

    private sealed record Value(IMistType Type) : IFailureValue;

    internal class Facts : DispatchProxy
    {
        public Func<string, object?[], object?> Answer { get; set; } = (_, _) => throw new InvalidOperationException();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return Answer(targetMethod!.Name, args!);
        }
    }
}