using Standard;
using System.Collections.Generic;

using Snippet;

{
    var __e1 = "Mist Meetup";
    MistContext.Push<string>(__e1);
    try
    {
        TicketDesk<Const_1, Const_2> desk = new TicketDesk<Const_1, Const_2>();
        try
        {
            UserId ada = ((UserId)(42));
            UserId grace = ((UserId)(7));
            UserId linus = ((UserId)(11));
            Dictionary<UserId, string> requests = new Dictionary<UserId, string>();
            requests.Add(ada, "A1");
            requests.Add(grace, "A2");
            requests.Add(linus, "A1");
            foreach (KeyValuePair<UserId, string> request in requests)
            {
                {
                    if ((request.Value is string and var __e2 and var seat && System.Text.RegularExpressions.Regex.IsMatch(__e2, "\\A(?:" + "[A-Z][1-9]" + "(?#\n(?#))\\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
                    {
                        System.Console.WriteLine(desk.Reserve(request.Key, seat));
                    }
                }
            }
        }
        finally
        {
            desk.Drop();
        }
    }
    finally
    {
        MistContext.Pop<string>();
    }
}

namespace Snippet
{
    #pragma warning disable CS0660, CS0661
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    internal readonly struct UserId : IClonable<UserId>
    {
        public readonly int Value;

        public UserId(int value)
        {
            Value = value;
        }

        public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private UserId(int p0, Mist.Emission.CSharp.__StructInit marker)
        {
            this.Value = p0;
        }

        internal static UserId __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
        {
            return new UserId(p0, default(Mist.Emission.CSharp.__StructInit));
        }

        public UserId Clone()
            => new UserId(Value);

        public bool IsEven()
        {
            return this % 2 == 0;
        }

        public static implicit operator long(UserId value)
            => (long)(value.Value);

        public static implicit operator float(UserId value)
            => (float)(value.Value);

        public static implicit operator double(UserId value)
            => (double)(value.Value);

        public static implicit operator decimal(UserId value)
            => (decimal)(value.Value);

        public static implicit operator int(UserId value)
            => value.Value;

        public static explicit operator UserId(int value)
            => new UserId(value);

        public static UserId operator +(UserId a, UserId b)
            => new UserId((a.Value + b.Value));

        public static UserId operator -(UserId a, UserId b)
            => new UserId((a.Value - b.Value));

        public static UserId operator *(UserId a, UserId b)
            => new UserId((a.Value * b.Value));

        public static ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError operator /(UserId a, UserId b)
        {
            var checkedResult = ResultArithmetic.DivideChecked(a.Value, b.Value);
            if (!checkedResult.IsSuccess)
            {
                return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
            }
            return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Success(new UserId(checkedResult.Value.AsInt32));
        }

        public static ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError operator %(UserId a, UserId b)
        {
            var checkedResult = ResultArithmetic.RemainderChecked(a.Value, b.Value);
            if (!checkedResult.IsSuccess)
            {
                return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
            }
            return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Success(new UserId(checkedResult.Value.AsInt32));
        }

        public static bool operator <(UserId a, UserId b)
            => (a.Value < b.Value);

        public static bool operator >(UserId a, UserId b)
            => (a.Value > b.Value);

        public static bool operator <=(UserId a, UserId b)
            => (a.Value <= b.Value);

        public static bool operator >=(UserId a, UserId b)
            => (a.Value >= b.Value);

        public static bool operator ==(UserId a, UserId b)
            => (a.Value == b.Value);

        public static bool operator !=(UserId a, UserId b)
            => (a.Value != b.Value);

        public static UserId operator -(UserId a)
            => new UserId((-a.Value));
    }
    #pragma warning restore CS0660, CS0661

    internal class TicketDesk<TRows, TDepth>
        where TRows : IConstIntegral
        where TDepth : IConstIntegral
    {
        private string taken = ";";
        private int count = 0;
        public static int Rows => ((int)TRows.Value);
        public static int Depth => ((int)TDepth.Value);

        public string Reserve(UserId guest, string seat)
        {
            var eventName = (string)MistContext.Peek<string>();
            string label = seat;
            if (label[0] - 'A' >= ((int)TRows.Value) || label[1] - '1' >= ((int)TDepth.Value))
            {
                return "Seat outside the venue";
            }
            if (this.count >= ((int)TRows.Value) * ((int)TDepth.Value))
            {
                return "Sold out";
            }
            if (this.taken.Contains($";{label};"))
            {
                return "Seat already reserved";
            }
            this.taken = $"{this.taken}{label};";
            this.count = this.count + 1;
            return $"{eventName}: guest {guest}, seat {seat}";
        }

        public void Drop()
        {
            System.Console.WriteLine(System.FormattableString.Invariant($"Desk closed with {this.count} reservations"));
        }

        public TicketDesk()
        {
        }

        public static TicketDesk<TRows, TDepth> __CreateDefault()
        {
            return new TicketDesk<TRows, TDepth>();
        }
    }
}
