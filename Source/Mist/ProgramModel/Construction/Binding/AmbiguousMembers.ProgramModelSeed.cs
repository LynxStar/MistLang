using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum CandidateForm
{
    Other,
    Methods,
    ExtensionProperty,
    EnumMember,
    Receiver,
    Variable,
}

internal readonly struct CandidateSymbol
{
    public string Identity { get; }
    public string Spelling { get; }

    public CandidateSymbol(string identity, string spelling)
    {
        Identity = identity;
        Spelling = spelling;
    }
}

internal interface ICandidateReading
{
    CandidateForm FormOf(LookupResult candidate);
    string NameOf(LookupResult candidate);
    IMistType OwnerOf(LookupResult candidate);
    string CarrierOf(LookupResult candidate);
    string NamespaceOf(LookupResult candidate);
    IReadOnlyList<IMethod> MethodsOf(LookupResult candidate);
    string TypeIdentity(IMistType subject);
    string MethodIdentity(IMethod method);
    CandidateSymbol Unnamed(LookupResult candidate);
}

internal static class AmbiguousMembers
{
    public static IReadOnlyList<CandidateSymbol> Describe(AmbiguousResult ambiguous, ICandidateReading candidates, ITypeReading reading)
    {
        var symbols = new List<CandidateSymbol>(ambiguous.Candidates.Count);
        foreach(var candidate in ambiguous.Candidates)
        {
            if(candidates.FormOf(candidate) == CandidateForm.Methods)
            {
                foreach(var method in candidates.MethodsOf(candidate))
                {
                    var spelling = Spelled("method", reading.DeclaringTypeOf(method), method.Name, reading);
                    symbols.Add(new CandidateSymbol(candidates.MethodIdentity(method), spelling));
                }
            }
            else
            {
                symbols.Add(Single(candidate, candidates, reading));
            }
        }

        return symbols;
    }

    private static CandidateSymbol Single(LookupResult candidate, ICandidateReading candidates, ITypeReading reading)
    {
        if(candidate is FieldResult held)
        {
            return Member("field", held.DeclaringType, held.Declared.Name, candidates, reading);
        }

        if(candidate is PropertyResult read)
        {
            return Member("property", read.DeclaringType, read.Declared.Name, candidates, reading);
        }

        if(candidate is TypeResult named)
        {
            return new CandidateSymbol(candidates.TypeIdentity(named.Type), $"type '{Qualified(named.Type, reading)}'");
        }

        var form = candidates.FormOf(candidate);
        if(form == CandidateForm.ExtensionProperty)
        {
            var name = candidates.NameOf(candidate);
            return new CandidateSymbol(
                $"{candidates.CarrierOf(candidate)}.{name}", $"property '{candidates.NamespaceOf(candidate)}.{name}'");
        }

        if(form == CandidateForm.EnumMember)
        {
            return Member("variant", candidates.OwnerOf(candidate), candidates.NameOf(candidate), candidates, reading);
        }

        if(form == CandidateForm.Receiver)
        {
            var name = candidates.NameOf(candidate);
            return new CandidateSymbol($"<receiver>.{name}", $"receiver parameter '{name}'");
        }

        if(form == CandidateForm.Variable)
        {
            var name = candidates.NameOf(candidate);
            return new CandidateSymbol($"<local>.{name}", $"variable '{name}'");
        }

        return candidates.Unnamed(candidate);
    }

    private static CandidateSymbol Member(
        string kind, IMistType owner, string name, ICandidateReading candidates, ITypeReading reading)
    {
        return new CandidateSymbol($"{candidates.TypeIdentity(owner)}.{name}", Spelled(kind, owner, name, reading));
    }

    private static string Spelled(string kind, IMistType? owner, string name, ITypeReading reading)
    {
        if(owner is IMistType declaring)
        {
            return $"{kind} '{Qualified(declaring, reading)}.{name}'";
        }

        return $"{kind} '{name}'";
    }

    private static string Qualified(IMistType subject, ITypeReading reading)
    {
        return TypeSpelling.Spell(subject, reading, SpellingMode.Qualified, null, null);
    }
}