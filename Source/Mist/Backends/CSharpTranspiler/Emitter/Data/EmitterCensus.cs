using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed class EmitterCensus
{
    private readonly List<CensusRow> rows = [];

    public IReadOnlyList<CensusRow> Rows => rows;

    public LoweredBody? Lower(ClosedSignature signature, Func<ClosedSignature, LoweredBody> lower, Action<ClosedSignature, BodyRefusals>? inspect)
    {
        var key = signature.Key;
        var owner = key.Owner.FullyQualifiedName;
        var member = MemberName(key, signature.Parameters);
        var origin = Origin(key.Declaration.DeclaringType ?? key.Owner);
        var statements = 0;
        try
        {
            statements = key.Declaration.Body is { } bound
                ? ProgramFacts.StatementCount(bound)
                : 0;
            var body = lower(signature);
            rows.Add(new CensusRow("body", owner, member, origin, statements, "lowered", []));
            return body;
        }
        catch(UnsupportedConstructException exception)
        {
            var refusals = new BodyRefusals();
            refusals.Add(exception.Message);
            if(inspect is not null)
            {
                try
                {
                    inspect(signature, refusals);
                }
                catch(Exception crash) when(IsRecoverable(crash))
                {
                    Crash(owner, member, origin, crash, "inspection");
                }
            }

            rows.Add(new CensusRow("body", owner, member, origin, statements, "refused", [.. refusals.Reasons.Order(StringComparer.Ordinal)]));
        }
        catch(BodyCheckException rejection)
        {
            rows.Add(new CensusRow("body", owner, member, origin, statements, "rejected", [.. rejection.Findings.Select(finding => finding.ToString())]));
        }
        catch(Exception crash) when(IsRecoverable(crash))
        {
            Crash(owner, member, origin, crash, "body");
            rows.Add(new CensusRow("body", owner, member, origin, statements, "crashed", []));
        }

        return null;
    }

    public void Refuse(string owner, string member, string origin, string reason)
    {
        rows.Add(new CensusRow("declaration", owner, member, origin, null, "refused", [reason]));
    }

    public void Attempt(string owner, string member, string origin, Action work)
    {
        Attempt(owner, member, origin, ref work, static (ref Action action) => action());
    }

    public delegate void Discovery<TResult>(ref TResult result);

    public void Attempt<TResult>(string owner, string member, string origin, ref TResult result, Discovery<TResult> work)
    {
        try
        {
            work(ref result);
        }
        catch(UnsupportedConstructException exception)
        {
            Refuse(owner, member, origin, exception.Message);
        }
        catch(Exception exception) when(IsRecoverable(exception))
        {
            Crash(owner, member, origin, exception, "declaration");
        }
    }

    public void Reach(IMistType type)
    {
        if(TypeClasses.Declaration(type) is DeclaredType definition)
        {
            rows.Add(new CensusRow("type", type.FullyQualifiedName, definition.FullyQualifiedName, Origin(type), null, "reached", []));
        }
    }

    public void Reach(MethodKey key)
    {
        rows.Add(new CensusRow("member", key.Owner.FullyQualifiedName, MemberName(key), Origin(key.Owner), null, "reached", []));
    }

    public void Reach(IMistType owner, Field field)
    {
        rows.Add(new CensusRow("field", owner.FullyQualifiedName, field.Name, Origin(owner), null, "reached", []));
    }

    public static string Origin(IMistType type)
    {
        return (TypeClasses.Declaration(type) as MistType)?.Assembly.Kind switch
        {
            MistAssemblyKind.Standard => "Standard",
            MistAssemblyKind.Ambient => "Ambient",
            _ => "User",
        };
    }

    public static string MemberName(MethodKey key, IEnumerable<IMistType>? parameters = null)
    {
        var arguments = key.Arguments.IsEmpty ? "" : $"<{Names(key.Arguments)}>";
        var closing = key.Declaration.ImplementedClosing is { } contract ? $"{contract.FullyQualifiedName}." : "";
        return $"{closing}{key.Declaration.Name}{arguments}({Names(parameters ?? key.Declaration.ParametersList.Select(parameter => parameter.Type))})";
    }

    private static string Names(IEnumerable<IMistType> types)
    {
        return string.Join(", ", types.Select(type => type.FullyQualifiedName));
    }

    private static bool IsRecoverable(Exception exception)
    {
        return exception is not (OperationCanceledException or OutOfMemoryException or StackOverflowException or AccessViolationException);
    }

    private void Crash(string owner, string member, string origin, Exception exception, string stage)
    {
        rows.Add(new CensusRow("crash", owner, member, origin, null, stage, [$"{exception.GetType().Name}: {exception.Message}", exception.StackTrace ?? ""]));
    }
}

internal sealed record CensusRow(string Kind, string Type, string Member, string Origin, int? Statements, string Outcome, string[] Details);

internal sealed class BodyRefusals
{
    private readonly HashSet<string> reasons = new(StringComparer.Ordinal);

    public IEnumerable<string> Reasons => reasons;

    public void Add(string reason)
    {
        _ = reasons.Add(reason);
    }

    public void Attempt(Action inspect)
    {
        try
        {
            inspect();
        }
        catch(UnsupportedConstructException exception)
        {
            Add(exception.Message);
        }
    }
}