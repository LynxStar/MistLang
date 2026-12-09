using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A qualified member is emitted twice over: its body as a public member under a generated `__` name,
/// and the C# explicit implementation of its closing as a forwarder to it. A call on the type that only
/// that member answers (explicit-closing-implementations Requirement 7.3) names the public member rather
/// than casting to the closing, which would box a struct and lose what the member writes to it.
/// </summary>
internal static class QualifiedCall
{
    public static string? Name(IMistType? receiver, object? selected)
    {
        return receiver is not null && QualifiedAnswers.Call(receiver, selected) is [{ Qualified: true } only] ? HiddenName(only.Member) : null;
    }

    public static string HiddenName(object member)
    {
        var (name, owner, index) = member switch
        {
            Method method => (method.Name, method.DeclaringType, method.DeclaringType?.MethodsList.FindAll(each => each.ImplementedClosing is not null).IndexOf(method) ?? 0),
            Property property => (property.Name, property.DeclaringType, property.DeclaringType?.PropertiesList.FindAll(each => each.ImplementedClosing is not null).IndexOf(property) ?? 0),
            _ => throw new ArgumentException("A qualified member is a method or a property.", nameof(member)),
        };

        return $"__{name}_{MistType.StripArity(owner?.Name ?? "")}{index}";
    }
}