using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IIdentifierClosing
{
    IMistType ApplyPath(IMistType declared, IReadOnlyList<IConstructedType>? path);
    IReadOnlyList<ITypeParameter> Conditions();
    bool IsCopied(ITypeParameter condition);
    ITypeParameter? EnclosingParameter(ITypeParameter condition);
    IMistType ApplyCopy(IMistType subject, ITypeParameter slot, ITypeParameter copy);
}

internal interface IIdentifierSteps : IIdentifierClosing
{
    LookupResult Lookup();
    IMistType? ReceiverOwner();
    IMistType Self(IMistType owner);
    bool HasProjection(IMistType self, IMistType owner);
    IFailureValue Project(IMistType self);
    bool InConversion();
    IEnumerable<IReadOnlyList<IConstructedType>> MethodPaths(LookupResult found);
    IFailureValue Access(IMistType owner);
    LookupResult? AccessMember(IFailureValue access);
    bool AccessFailed(IFailureValue access);
    IFailureValue ThroughField(FieldResult held, IFailureValue access);
    IFailureValue ThroughProperty(PropertyResult prop, IFailureValue access);
    bool IsVariable(LookupResult found);
    IFailureValue Local(LookupResult found);
    bool RefuseSlot(TypeResult named);
    void RecordName(IMistType named);
    bool FailedAlias(IMistType named);
    IMistType Read(ITypeParameter slot, IMistType declared);
    IMistType Close(TypeResult named);
    IFailureValue TypeReference(IMistType named);
    IClosingSubstitution StorageClosing(LookupResult found);
    bool RefuseProjection(LookupResult found, IClosingSubstitution closing);
    void RecordStorage(LookupResult found, IClosingSubstitution closing);
    IFailureValue FieldRead(FieldResult held, IMistType? reached);
    IFailureValue PropertyRead(PropertyResult prop, IMistType? reached);
    int MethodCount(LookupResult found);
    IFailureValue Methods(LookupResult found);
    string? NamespaceName(LookupResult found);
    IFailureValue NamespaceReference(string name);
    void ReportAmbiguous(AmbiguousResult ambiguous);
    void ReportUnresolved();
    IFailureValue Error();
    IFailureValue Unresolved();
}

internal static class IdentifierExpressions
{
    public static IFailureValue Bind(string name, IIdentifierSteps site)
    {
        var found = site.Lookup();
        if(MayProject(found, name) && site.ReceiverOwner() is IMistType owner)
        {
            var self = site.Self(owner);
            if(site.HasProjection(self, owner))
            {
                return site.Project(self);
            }
        }

        if(WrittenThrough(found, site) is IMistType enclosing)
        {
            return Enclosing(found, enclosing, site);
        }

        if(found is TypeResult named)
        {
            if(site.RefuseSlot(named))
            {
                return site.Error();
            }

            site.RecordName(named.Type);
            if(named.IsFailed || site.FailedAlias(named.Type))
            {
                return site.Error();
            }

            if(named.ClosedParameter is ITypeParameter slot)
            {
                return site.TypeReference(site.Read(slot, named.Type));
            }

            return site.TypeReference(site.Close(named));
        }

        if(found is FieldResult or PropertyResult)
        {
            var closing = site.StorageClosing(found);
            if(site.RefuseProjection(found, closing))
            {
                return site.Error();
            }

            site.RecordStorage(found, closing);
        }

        if(found is FieldResult held)
        {
            return site.FieldRead(held, Reached(held.Declared.Type, held.Path, site));
        }

        if(found is PropertyResult prop)
        {
            return site.PropertyRead(prop, Reached(prop.Declared.Type, prop.Path, site));
        }

        if(site.IsVariable(found))
        {
            return site.Local(found);
        }

        if(site.MethodCount(found) > 0)
        {
            return site.Methods(found);
        }

        if(site.NamespaceName(found) is string prefix)
        {
            return site.NamespaceReference(prefix);
        }

        if(found is AmbiguousResult ambiguous)
        {
            site.ReportAmbiguous(ambiguous);
            return site.Error();
        }

        if(found is NotFoundResult)
        {
            site.ReportUnresolved();
            return site.Error();
        }

        return site.Unresolved();
    }

    public static bool MayProject(LookupResult found, string name)
    {
        if(found is NotFoundResult && name.Length > 0)
        {
            var last = name[^1];
            return last is >= '0' and <= '9';
        }

        return false;
    }

    public static IFailureValue? Group(IIdentifierSteps site)
    {
        var found = site.Lookup();
        if(site.MethodCount(found) == 0)
        {
            return null;
        }

        if(WrittenThrough(found, site) is IMistType enclosing)
        {
            return Enclosing(found, enclosing, site);
        }

        return site.Methods(found);
    }

    private static IMistType? WrittenThrough(LookupResult found, IIdentifierSteps site)
    {
        if(found.Encloser is IMistType owner && (!found.IsWithinEncloser || site.InConversion()))
        {
            return owner;
        }

        return null;
    }

    private static IFailureValue Enclosing(LookupResult found, IMistType owner, IIdentifierSteps site)
    {
        var access = site.Access(site.ApplyPath(owner, Path(found, site)));
        if(!site.AccessFailed(access))
        {
            var member = site.AccessMember(access);
            if(member is FieldResult held)
            {
                return site.ThroughField(held, access);
            }

            if(member is PropertyResult prop)
            {
                return site.ThroughProperty(prop, access);
            }
        }

        return access;
    }

    private static IReadOnlyList<IConstructedType>? Path(LookupResult found, IIdentifierSteps site)
    {
        if(found is FieldResult held)
        {
            return held.Path;
        }

        if(found is PropertyResult prop)
        {
            return prop.Path;
        }

        foreach(var path in site.MethodPaths(found))
        {
            return path;
        }

        return null;
    }

    public static IMistType? Reached(IMistType declared, IReadOnlyList<IConstructedType> path, IIdentifierClosing site)
    {
        IMistType? reached = null;
        if(path.Count > 0)
        {
            reached = site.ApplyPath(declared, path);
        }

        foreach(var condition in site.Conditions())
        {
            if(site.IsCopied(condition))
            {
                if(site.EnclosingParameter(condition) is ITypeParameter slot)
                {
                    var seen = site.ApplyCopy(reached ?? declared, slot, condition);
                    if(!ReferenceEquals(seen, declared))
                    {
                        return seen;
                    }
                }

                break;
            }
        }

        return reached;
    }
}