using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal sealed class VariableResult(LocalVariable variable) : LookupResult(null, false)
{
    public LocalVariable Variable { get; } = variable;
}

/// <summary>Overload resolution is deferred to the invocation site.</summary>
/// <param name="lessSpecific">
/// Methods of less specific extension blocks, for a use that none of <see cref="Methods"/> answers.
/// </param>
internal sealed class MethodGroupResult(
    IReadOnlyList<Method> methods,
    IReadOnlyDictionary<Method, IReadOnlyList<ConstructedType>>? paths = null,
    IReadOnlyList<Method>? lessSpecific = null,
    IMistType? encloser = null,
    bool isWithinEncloser = false) : LookupResult(encloser, isWithinEncloser), IMemberResult
{
    public IReadOnlyList<Method> Methods { get; } = methods;

    public IReadOnlyDictionary<Method, IReadOnlyList<ConstructedType>>? Paths { get; } = paths;

    public IReadOnlyList<Method>? LessSpecific { get; } = lessSpecific;

    public LookupResult Within(IMistType? encloser, bool isWithinEncloser)
    {
        return new MethodGroupResult(Methods, Paths, LessSpecific, encloser, isWithinEncloser);
    }
}

/// <summary>
/// Not a field: there is no instance to read it from, and its type is the enum itself.
/// </summary>
internal sealed class EnumMemberResult(EnumMember member, IMistType declaringType) : LookupResult(null, false)
{
    public EnumMember Member { get; } = member;

    public IMistType DeclaringType { get; } = declaringType;
}

/// <summary>
/// Neither a value nor a type, only meaningful as the receiver of a further qualification.
/// <see cref="NamespaceName"/> carries what has accumulated so far for the next step to probe.
/// </summary>
internal sealed class NamespaceResult(string namespaceName) : LookupResult(null, false)
{
    public string NamespaceName { get; } = namespaceName;
}

/// <summary>
/// The enclosing instance, for <c>this</c>. Carries the innermost enclosing type, since that is the
/// scope that answered.
/// </summary>
internal sealed class ReceiverResult(IMistType type) : LookupResult(null, false)
{
    public IMistType Type { get; } = type;
}

/// <summary>
/// <c>this</c> where there is an enclosing type but no instance of it. Distinct from
/// <see cref="NotFoundResult"/>, which is <c>this</c> with no enclosing type at all, so the two
/// misplacements keep their own diagnostics without the binder inspecting the chain.
/// </summary>
internal sealed class StaticReceiverResult() : LookupResult(null, false);

/// <summary>
/// A property found on an extension block rather than on the receiver's own type. Distinct from
/// <see cref="PropertyResult"/> because C# has no extension property: the ACCESS becomes an
/// invocation of the carrier's generated getter, so the site is reclassified rather than emitted as
/// written, and the block comes along because only it knows the carrier's name.
/// </summary>
internal sealed class ExtensionPropertyResult(Property property, ExtensionBlock block, TypeSubstitution? blockClosing = null) : LookupResult(null, false), IBlockStorage
{
    public Property Property { get; } = property;

    public ExtensionBlock Block { get; } = block;

    public TypeSubstitution? BlockClosing { get; } = blockClosing;

    IProperty IBlockStorage.StoredProperty => Property;

    IClosingSubstitution? IBlockStorage.StorageClosing => BlockClosing;
}