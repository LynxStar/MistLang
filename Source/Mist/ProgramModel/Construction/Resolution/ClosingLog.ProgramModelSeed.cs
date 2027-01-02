using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class SubstitutionCapture(SyntaxNode? written)
{
    private readonly List<IRecordedApplication> applications = [];

    public SyntaxNode? Written { get; } = written;

    public IReadOnlyList<IRecordedApplication> Applications => applications;

    public void Add(IRecordedApplication application)
    {
        applications.Add(application);
    }
}

internal sealed class ClosingLog(IClosingReading reading, IClosingRecords records)
{
    private readonly WitnessTable witnesses = new();
    private readonly List<IRecordedType> types = [];
    private readonly List<IRecordedMember> members = [];
    private readonly List<IRecordedArgument> arguments = [];
    private readonly List<IRecordedArgument> openArguments = [];
    private readonly Dictionary<ITypeAlias, SyntaxNode> namedAliases = [];
    private readonly Dictionary<SyntaxNode, SiteMark> sites = [];
    private readonly Dictionary<IClosingScope, SubstitutionCapture> captures = [];

    public IReadOnlyList<IRecordedType> Types => types;

    public IReadOnlyList<IRecordedMember> Members => members;

    public IReadOnlyList<IRecordedArgument> Arguments => arguments;

    public IReadOnlyList<IRecordedArgument> OpenArguments => openArguments;

    public void MarkSite(SyntaxNode node, ClosingSite site, IMistType subject)
    {
        sites[node] = new SiteMark(site, subject);
    }

    public void OpenCapture(IClosingScope scope, SyntaxNode? written)
    {
        captures.Add(scope, new SubstitutionCapture(written));
    }

    public IReadOnlyList<IRecordedApplication> Captured(IClosingScope scope)
    {
        return captures[scope].Applications;
    }

    public void CloseCapture(IClosingScope scope)
    {
        _ = captures.Remove(scope);
    }

    public void RecordComposite(IMistType composite, IClosingScope scope)
    {
        if(captures.TryGetValue(scope, out var capture))
        {
            capture.Add(records.Captured(composite, false));
        }
    }

    public void RecordType(
        IMistType definition, IReadOnlyList<IMistType> typeArguments, SyntaxNode node, IConstructedType? enclosing, IClosingScope? boundIn,
        bool isQualifier)
    {
        var applied = reading.Projected(definition, typeArguments);
        var mark = SiteAt(node, isQualifier);
        Capture(applied, node, enclosing, boundIn, isQualifier);

        if(TypeApplications.IsDeclared(applied.Definition) && (enclosing is not null || AnyResolved(applied.Arguments)))
        {
            types.Add(records.Application(applied.Definition, applied.Arguments, enclosing, node, boundIn, mark));
        }

        if(applied.Definition is ITypeAlias alias)
        {
            if(alias.TypeParameters.Count == 0 && !IsInAlias(boundIn))
            {
                _ = namedAliases.TryAdd(alias, node);
            }

            RecordArguments(alias.TypeParameters, applied.Arguments,
                TypeApplications.Closing(alias.TypeParameters, applied.Arguments, enclosing, reading), node, boundIn, mark, null);
        }
        else if(applied.Definition is INewtype renamed)
        {
            Record(renamed.TypeParameters, applied.Arguments,
                reading.ForParameters(renamed.TypeParameters, applied.Arguments), node, boundIn, mark, null);
        }
        else if(applied.Definition is IMemberType declared)
        {
            Record(declared.TypeParameters, applied.Arguments,
                TypeApplications.Closing(declared.TypeParameters, applied.Arguments, enclosing, reading), node, boundIn, mark, null);
        }
    }

    public void RecordMethod(
        IMethod method, IReadOnlyList<IMistType> typeArguments, IClosingSubstitution closing, SyntaxNode node, IClosingScope? boundIn,
        IConstructedType? adaptedStorage, IMistType? source)
    {
        if(adaptedStorage is not null)
        {
            types.Add(records.Application(adaptedStorage.Definition, adaptedStorage.TypeArguments, adaptedStorage.Enclosing, node, boundIn,
                new SiteMark(ClosingSite.Written, null)));
        }

        var substitution = reading.Extend(reading.BlockClosingOf(method), closing);
        RecordMember(reading.ScopeOf(method), substitution, node, boundIn, adaptedStorage is not null);
        Record(method.TypeParameters, typeArguments, substitution, node, boundIn, SiteAt(node, false), FillingOf(method, source, substitution));
    }

    public void RecordStorageMember(LookupResult member, IClosingSubstitution substitution, SyntaxNode node, IClosingScope boundIn)
    {
        if(member is FieldResult stored)
        {
            RecordMember(reading.StorageScopeOf(stored.Declared), substitution, node, boundIn, false);
        }
        else if(member is PropertyResult property)
        {
            RecordMember(reading.StorageScopeOf(property.Declared), substitution, node, boundIn, false);
        }
        else if(member is IBlockStorage added)
        {
            RecordMember(reading.StorageScopeOf(added.StoredProperty), added.StorageClosing ?? substitution, node, boundIn, false);
        }
    }

    public void RecordMember(
        IClosingScope? owner, IClosingSubstitution substitution, SyntaxNode node, IClosingScope? boundIn, bool hasAdaptedStorage)
    {
        if(owner is null)
        {
            return;
        }

        var closing = reading.Extend(LexicalClosing(owner, boundIn), substitution);
        foreach(var argument in reading.ArgumentsOf(closing))
        {
            if(!reading.IsError(argument))
            {
                members.Add(records.Member(owner, closing, node, boundIn, hasAdaptedStorage));
                return;
            }
        }
    }

    public void Absorb(ClosingLog attempted)
    {
        witnesses.Absorb(attempted.witnesses);
        foreach(var (node, mark) in attempted.sites)
        {
            sites[node] = mark;
        }

        foreach(var (alias, node) in attempted.namedAliases)
        {
            _ = namedAliases.TryAdd(alias, node);
        }

        types.AddRange(attempted.types);
        members.AddRange(attempted.members);
        arguments.AddRange(attempted.arguments);
        openArguments.AddRange(attempted.openArguments);
    }

    public IReadOnlyList<ConstructorWitness> Witnesses()
    {
        var joined = new WitnessTable();
        foreach(var witness in witnesses.Witnesses())
        {
            joined.Join(witness);
        }

        foreach(var closing in types)
        {
            if(closing.Definition is ITypeAlias && (closing.Arguments.Count > 0 || closing.Enclosing is not null)
                && TypeApplications.Target(closing, reading) is { } expanded)
            {
                JoinTarget(joined, expanded, closing.Node);
            }
        }

        foreach(var (alias, node) in namedAliases)
        {
            if(alias.AliasedType is { } aliased)
            {
                JoinTarget(joined, aliased, node);
            }
        }

        return joined.Witnesses();
    }

    private void JoinTarget(WitnessTable joined, IMistType expanded, SyntaxNode node)
    {
        var walk = new WitnessWalk(expanded, node, reading);
        while(walk.Next() is { } witness)
        {
            joined.Join(witness);
        }
    }

    private void Capture(TypeApplication applied, SyntaxNode node, IConstructedType? enclosing, IClosingScope? boundIn, bool isQualifier)
    {
        if(boundIn is not null && captures.TryGetValue(boundIn, out var capture))
        {
            capture.Add(records.Captured(reading.Construct(applied.Definition, applied.Arguments, enclosing),
                !isQualifier && ReferenceEquals(node, capture.Written)));
        }
    }

    private bool IsInAlias(IClosingScope? boundIn)
    {
        return boundIn is not null && reading.OwnerOf(boundIn) is ITypeAlias;
    }

    private bool AnyResolved(IReadOnlyList<IMistType> typeArguments)
    {
        for(var i = 0; i < typeArguments.Count; i++)
        {
            if(!reading.IsError(typeArguments[i]))
            {
                return true;
            }
        }

        return false;
    }

    private SiteMark SiteAt(SyntaxNode node, bool isQualifier)
    {
        return !isQualifier && sites.TryGetValue(node, out var mark) ? mark : new SiteMark(ClosingSite.Written, null);
    }

    private ISlotFilling? FillingOf(IMethod method, IMistType? source, IClosingSubstitution substitution)
    {
        if(!reading.HasBody(method) || reading.DeclaringTypeOf(method) is not IAbstractType definition
            || !HasAppliedSlot(method) || reading.ConformerOf(source) is not { } conformer)
        {
            return null;
        }

        if(definition.TypeParameters.Count == 0)
        {
            return records.Filling(definition, conformer);
        }

        var closed = new List<IMistType>();
        foreach(var parameter in definition.TypeParameters)
        {
            closed.Add(reading.Apply(substitution, parameter));
        }

        return records.Filling(reading.Construct(definition, closed, null), conformer);
    }

    private static bool HasAppliedSlot(IMethod method)
    {
        foreach(var parameter in method.TypeParameters)
        {
            foreach(var signature in ApplicationWitnesses.Parameterized(parameter))
            {
                foreach(var part in signature)
                {
                    if(SlotResolution.IsApplied(part))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // An unqualified call or a local function can forward outer parameters without a receiver expression.
    private IClosingSubstitution LexicalClosing(IClosingScope owner, IClosingScope? boundIn)
    {
        var lexical = reading.ForReceiver(null);
        for(var scope = reading.OuterOf(owner); scope is not null; scope = reading.OuterOf(scope))
        {
            var parameters = reading.DeclaredBy(scope);
            if(parameters.Count > 0 && Contains(scope, boundIn))
            {
                lexical = reading.Extend(lexical, reading.Forwarding(parameters));
            }
        }

        return lexical;
    }

    private bool Contains(IClosingScope scope, IClosingScope? inner)
    {
        for(var current = inner; current is not null; current = reading.OuterOf(current))
        {
            if(ReferenceEquals(current, scope))
            {
                return true;
            }
        }

        return false;
    }

    private void Record(
        IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> typeArguments, IClosingSubstitution closing, SyntaxNode node,
        IClosingScope? boundIn, SiteMark mark, ISlotFilling? filling)
    {
        RecordArguments(parameters, typeArguments, closing, node, boundIn, mark, filling);
        var supplied = new ApplicationWitnesses(parameters, typeArguments, closing, node, filling, reading);
        while(supplied.Next() is { } witness)
        {
            witnesses.Record(witness);
        }
    }

    private void RecordArguments(
        IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> typeArguments, IClosingSubstitution closing, SyntaxNode node,
        IClosingScope? boundIn, SiteMark mark, ISlotFilling? filling)
    {
        for(var i = 0; i < parameters.Count && i < typeArguments.Count; i++)
        {
            var argument = typeArguments[i];
            (argument is ITypeParameter ? openArguments : arguments).Add(
                records.Argument(parameters[i], argument, node, closing, boundIn, mark, filling));
        }
    }
}