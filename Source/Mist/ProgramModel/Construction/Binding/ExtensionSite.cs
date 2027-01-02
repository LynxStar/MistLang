using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct ExtensionSlot(ExtensionBlock? block, TypeSubstitution? closing = null, Method? method = null)
{
    public ExtensionBlock? Block { get; } = block;

    public TypeSubstitution Closing { get; } = closing ?? TypeSubstitution.Empty;

    public Method? Method { get; } = method;

    public static ExtensionSlot Of(Method? method)
    {
        return new ExtensionSlot(method?.ReceiverBlock, method?.BlockClosing, method);
    }
}

internal sealed class ExtensionSite(
    int count, Func<int, ExtensionSlot> at, TypeInterner interner,
    HashSet<string>? enclosing = null, List<Method>? methods = null, List<Method>? fallback = null) : IExtensionSite
{
    public int Count { get; } = count;

    public IExtensionBlock? Block(int index)
    {
        return at(index).Block;
    }

    public IMistType? Pattern(int index)
    {
        return at(index).Block?.ResolvedReceiverType;
    }

    public IMistType Close(int index, IMistType pattern)
    {
        return at(index).Closing.Apply(pattern, interner);
    }

    public IMistType? Instantiate(int index, IMistType pattern)
    {
        var block = at(index).Block!;
        var receiver = block.ResolvedReceiverType!;
        var parameters = block.TypeParametersList;

        if(parameters.Count == 0)
        {
            return receiver;
        }

        return TypeArgumentInference.Unify(receiver, pattern, parameters, interner.Emitted) is { } arguments
            ? TypeSubstitution.ForParameters(parameters, arguments).Apply(receiver, interner)
            : null;
    }

    public bool Admits(int index)
    {
        var slot = at(index);
        return ExtensionRanking.Admits(slot.Block!, slot.Closing, interner, CloneDerivation.Empty);
    }

    public bool IsUnknown(IMistType type)
    {
        return type is UnknownType;
    }

    public IMistType? Unsized(IMistType type)
    {
        return UnsizedArray.Of(type, interner);
    }

    public bool IsWithin(IMistType source, IMistType target)
    {
        return ConversionRelation.IsWithin(source, target);
    }

    public bool IsNarrower(IMistType source, IMistType target)
    {
        return ConversionRelation.IsNarrower(source, target);
    }

    public bool IsIdentity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    public bool SameParameters(int left, int right)
    {
        return ExtensionRanking.SameParameters(at(left).Method!, at(right).Method!, interner);
    }

    public bool SameConditions(int left, int right)
    {
        return OverloadSignature.Conditions(at(left).Method!).SequenceEqual(OverloadSignature.Conditions(at(right).Method!));
    }

    public bool IsUnconditional(int index)
    {
        return at(index).Method is { ConstraintOverloadName: null, EnclosingConditions.Count: 0 };
    }

    public bool Encloses(int index)
    {
        return enclosing!.Contains(at(index).Block!.NamespaceName);
    }

    public int FirstPosition(int index)
    {
        return methods!.IndexOf(at(index).Method!);
    }

    public bool IsFallback(int index)
    {
        return fallback!.Contains(at(index).Method!);
    }
}