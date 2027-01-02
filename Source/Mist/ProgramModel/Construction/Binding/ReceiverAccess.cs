using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// C# leaves a protected overload its receiver cannot reach out of the choice, so an accessible sibling
/// answers. Where every overload is out of reach the caller keeps them, and Stage 5 refuses the one chosen.
/// </summary>
internal static class ReceiverAccess
{
    public static IReadOnlyList<T> Reachable<T>(
        IReadOnlyList<T> candidates, Func<T, MemberModifiers> modifiers, IMistType receiver, Scope scope) where T : IOverload
    {
        var input = new Candidates<T>(candidates, modifiers, scope);
        return (IReadOnlyList<T>)ReceiverCandidates.Filter(input, MemberAccess.Admission, receiver, creation: false);
    }

    public static IReadOnlyList<Constructor> Creatable(IReadOnlyList<Constructor> candidates, Scope scope)
    {
        var input = new Candidates<Constructor>(candidates, candidate => candidate.Modifiers, scope);
        return (IReadOnlyList<Constructor>)ReceiverCandidates.Filter(input, MemberAccess.Admission, null, creation: true);
    }

    private sealed class Candidates<T>(IReadOnlyList<T> candidates, Func<T, MemberModifiers> modifiers, Scope scope) : IReceiverCandidates where T : IOverload
    {
        private IReadOnlyList<T> selected = [];

        public IMistType? Owner { get; private set; }
        public IAssembly? Assembly { get; private set; }
        public int Count => selected.Count;

        public object Original()
        {
            return candidates;
        }

        public object Selected()
        {
            return selected;
        }

        public bool Any(Func<object, bool> matches)
        {
            return candidates.Cast<object>().Any(matches);
        }

        public MemberModifiers Modifiers(object candidate)
        {
            return modifiers((T)candidate);
        }

        public IMistType? Declaring(object candidate)
        {
            return ((T)candidate).DeclaringType;
        }

        public void Begin()
        {
            (Owner, Assembly) = AccessSite.Of(scope);
        }

        public void Collect(Func<object, bool> matches)
        {
            var result = new List<T>();
            foreach(var candidate in candidates)
            {
                if(matches(candidate))
                {
                    result.Add(candidate);
                }
            }

            selected = result;
        }
    }
}