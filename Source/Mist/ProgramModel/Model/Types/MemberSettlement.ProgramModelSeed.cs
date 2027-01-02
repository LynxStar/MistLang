using Mist.ProgramModel.Contracts;

namespace Mist.ProgramModel.Model.Types;

internal static class MemberSettlement
{
    public static int Add(int pending, int parts)
    {
        return pending | parts;
    }

    public static bool Owes(int pending, int parts)
    {
        return (pending & parts) != 0;
    }

    public static int Next(int pending, int parts)
    {
        var due = pending & parts;
        return due & (~due + 1);
    }

    public static void Settle(IPendingMembers members, int parts)
    {
        var next = Next(members.Pending, parts);
        while(next != 0)
        {
            members.Pending &= ~next;
            members.Supply(next);
            next = Next(members.Pending, parts);
        }
    }
}