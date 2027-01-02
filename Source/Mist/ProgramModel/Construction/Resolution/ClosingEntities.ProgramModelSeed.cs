using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal enum ClosingSite
{
    Written,
    ImplementsList,
    Conformance,
    ConstraintBound,
}

internal readonly struct SiteMark(ClosingSite site, IMistType? subject)
{
    public ClosingSite Site { get; } = site;

    public IMistType? Subject { get; } = subject;
}

internal readonly struct TypeApplication(IMistType definition, IReadOnlyList<IMistType> arguments)
{
    public IMistType Definition { get; } = definition;

    public IReadOnlyList<IMistType> Arguments { get; } = arguments;
}

internal interface IClosingScope
{
}

internal interface IClosingSubstitution
{
}

internal interface IBlockStorage
{
    IProperty StoredProperty { get; }

    IClosingSubstitution? StorageClosing { get; }
}

internal interface IRecordedType
{
    IMistType Definition { get; }

    IReadOnlyList<IMistType> Arguments { get; }

    IConstructedType? Enclosing { get; }

    SyntaxNode Node { get; }
}

internal interface IRecordedMember
{
}

internal interface IRecordedArgument
{
}

internal interface IRecordedApplication
{
}

internal interface ISlotFilling
{
    IMistType Closing { get; }

    IMistType Conformer { get; }
}

internal interface IApplicationReading
{
    bool IsError(IMistType subject);

    IReadOnlyList<ITypeParameter>? ParametersOf(IMistType definition);

    IClosingSubstitution ForReceiver(IConstructedType? receiver);

    IClosingSubstitution ForParameters(IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> arguments);

    IClosingSubstitution Forwarding(IReadOnlyList<ITypeParameter> parameters);

    IClosingSubstitution Extend(IClosingSubstitution closing, IClosingSubstitution inner);

    IEnumerable<IMistType> ArgumentsOf(IClosingSubstitution closing);

    IMistType Apply(IClosingSubstitution closing, IMistType written);

    IMistType Applied(IMistType written, IMistType closing, IMistType conformer);

    IMistType Construct(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);

    ISlotEntities Slots { get; }
}

internal interface IClosingReading : IApplicationReading
{
    TypeApplication Projected(IMistType definition, IReadOnlyList<IMistType> arguments);

    IClosingScope? OuterOf(IClosingScope scope);

    IReadOnlyList<ITypeParameter> DeclaredBy(IClosingScope scope);

    IMistType? OwnerOf(IClosingScope scope);

    IClosingScope? ScopeOf(IMethod method);

    IClosingScope? StorageScopeOf(IField stored);

    IClosingScope? StorageScopeOf(IProperty property);

    IClosingSubstitution BlockClosingOf(IMethod method);

    bool HasBody(IMethod method);

    IMistType? DeclaringTypeOf(IMethod method);

    IMistType? ConformerOf(IMistType? source);
}

internal interface IClosingRecords
{
    IRecordedType Application(
        IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing, SyntaxNode node, IClosingScope? boundIn, SiteMark mark);

    IRecordedArgument Argument(
        ITypeParameter parameter, IMistType argument, SyntaxNode node, IClosingSubstitution closing, IClosingScope? boundIn, SiteMark mark,
        ISlotFilling? filling);

    IRecordedMember Member(
        IClosingScope owner, IClosingSubstitution closing, SyntaxNode node, IClosingScope? boundIn, bool hasAdaptedStorage);

    IRecordedApplication Captured(IMistType applied, bool isTarget);

    ISlotFilling Filling(IMistType closing, IMistType conformer);
}