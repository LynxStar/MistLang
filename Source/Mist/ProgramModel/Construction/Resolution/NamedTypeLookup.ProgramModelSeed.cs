using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface ITypeAmbiguitySite
{
    void Fail();

    void Ambiguous(string name, AmbiguousResult result);

    bool Probing { get; }

    string? Written(TypeArgumentListNode syntax);

    IReadOnlyList<IMistType> Bind(IMistType candidate, TypeArgumentListNode syntax);

    string Display(IReadOnlyList<IMistType> arguments);

    void Begin(int count);

    void Snapshot(TypeResult candidate, IReadOnlyList<IMistType>? arguments, string? written);

    void Inherited(string name, string separator);
}

internal interface INamedTypeSite : ITypeAmbiguitySite
{
    IMistType Unknown { get; }

    IMistType Error { get; }

    LookupResult Lookup(string name);

    void Record(IMistType subject);

    void Dependent(string name);

    bool HasMissingSlot { get; }

    void MissingSlot();

    string? RootNamespace(string name);

    string? ChildNamespace(string parent, string name);

    void Unresolved(string name, QualifiedIdentifierNode? written, int index);
}

internal static class NamedTypeLookup
{
    public static IMistType Resolve(string name, string stem, TypeArgumentListNode? arguments,
        QualifiedIdentifierNode? written, INamedTypeSite site, ITypeReading reading)
    {
        if(name == "object")
        {
            return site.Unknown;
        }

        var found = site.Lookup(name);
        if(found is TypeResult subject)
        {
            if(AttributeLookup.IsDependentValue(subject, reading))
            {
                site.Dependent(name);
                return site.Error;
            }

            if(subject.IsFailed)
            {
                site.Fail();
            }

            site.Record(subject.Type);
            return subject.Type;
        }

        if(found is AmbiguousResult ambiguous)
        {
            Ambiguity(ambiguous, name, stem, arguments, site);
        }
        else if(found is NotFoundResult && site.HasMissingSlot)
        {
            site.MissingSlot();
        }
        else
        {
            var index = 0;
            if(written is QualifiedIdentifierNode path)
            {
                index = FirstMissing(path, site);
            }

            site.Unresolved(name, written, index);
        }

        return site.Error;
    }

    private static int FirstMissing(QualifiedIdentifierNode written, INamedTypeSite site)
    {
        var tail = written.IDENTIFIERs;
        if(tail.Length == 0)
        {
            return 0;
        }

        var current = site.RootNamespace(written.IDENTIFIER.Lexeme);
        var index = 0;
        while(current is string parent)
        {
            index++;
            if(index == tail.Length)
            {
                break;
            }

            current = site.ChildNamespace(parent, tail[index - 1].Lexeme);
        }

        return index;
    }

    public static void Ambiguity(AmbiguousResult result, string key, string stem, TypeArgumentListNode? syntax, ITypeAmbiguitySite site)
    {
        var count = 0;
        if(result.Depth > 0)
        {
            foreach(var item in result.Candidates)
            {
                if(item is TypeResult)
                {
                    count++;
                }
            }
        }

        if(count < 2)
        {
            site.Ambiguous(key, result);
            return;
        }

        if(site.Probing)
        {
            site.Fail();
            return;
        }

        site.Begin(count);
        string? written = null;
        if(syntax is TypeArgumentListNode source)
        {
            written = site.Written(source);
        }

        var name = stem + (written ?? "");
        var first = true;
        foreach(var item in result.Candidates)
        {
            if(item is TypeResult candidate)
            {
                IReadOnlyList<IMistType>? bound = null;
                if(syntax is TypeArgumentListNode list)
                {
                    var arguments = site.Bind(candidate.Type, list);
                    if(written is null && first)
                    {
                        name += "<" + site.Display(arguments) + ">";
                    }

                    bound = arguments;
                }

                site.Snapshot(candidate, bound, written);
                first = false;
            }
        }

        var separator = ", ";
        if(count == 2)
        {
            separator = " and ";
        }

        site.Inherited(name, separator);
    }
}