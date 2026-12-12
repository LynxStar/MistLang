using global::Standard;
using global::System.Collections.Generic;

using global::Snippet;

{
    var __e1 = "Mist Meetup";
    global::MistContext.Push<string>(__e1);
    try
    {
        global::Snippet.TicketDesk<Const_1, Const_2> desk = new global::Snippet.TicketDesk<Const_1, Const_2>();
        try
        {
            global::Snippet.UserId ada = ((global::Snippet.UserId)(42));
            global::Snippet.UserId grace = ((global::Snippet.UserId)(7));
            global::Snippet.UserId linus = ((global::Snippet.UserId)(11));
            global::System.Collections.Generic.Dictionary<global::Snippet.UserId, string> requests = new global::System.Collections.Generic.Dictionary<global::Snippet.UserId, string>();
            requests.Add(ada, "A1");
            requests.Add(grace, "A2");
            requests.Add(linus, "A1");
            foreach (global::System.Collections.Generic.KeyValuePair<global::Snippet.UserId, string> request in requests)
            {
                {
                    if ((request.Value is string and var __e2 and var seat && global::System.Text.RegularExpressions.Regex.IsMatch(__e2, "\\A(?:" + "[A-Z][1-9]" + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
                    {
                        global::System.Console.WriteLine(desk.Reserve(request.Key, seat));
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
        global::MistContext.Pop<string>();
    }
}

namespace Snippet
{
    #pragma warning disable CS0660, CS0661
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    internal readonly struct UserId : global::Standard.IClonable<global::Snippet.UserId>
    {
        public readonly int Value;

        public UserId(int value)
        {
            Value = value;
        }

        public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

        private UserId(int p0, global::Mist.Emission.CSharp.__StructInit marker)
        {
            this.Value = p0;
        }

        internal static UserId __FromParts(int p0, global::Mist.Emission.CSharp.__StructInit marker)
        {
            return new UserId(p0, default(global::Mist.Emission.CSharp.__StructInit));
        }

        public global::Snippet.UserId Clone()
            => new global::Snippet.UserId(Value);

        public bool IsEven()
        {
            return this % 2 == 0;
        }

        public static implicit operator long(global::Snippet.UserId value)
            => (long)(value.Value);

        public static implicit operator float(global::Snippet.UserId value)
            => (float)(value.Value);

        public static implicit operator double(global::Snippet.UserId value)
            => (double)(value.Value);

        public static implicit operator decimal(global::Snippet.UserId value)
            => (decimal)(value.Value);

        public static implicit operator int(global::Snippet.UserId value)
            => value.Value;

        public static explicit operator global::Snippet.UserId(int value)
            => new global::Snippet.UserId(value);

        public static global::Snippet.UserId operator +(global::Snippet.UserId a, global::Snippet.UserId b)
            => new global::Snippet.UserId((a.Value + b.Value));

        public static global::Snippet.UserId operator -(global::Snippet.UserId a, global::Snippet.UserId b)
            => new global::Snippet.UserId((a.Value - b.Value));

        public static global::Snippet.UserId operator *(global::Snippet.UserId a, global::Snippet.UserId b)
            => new global::Snippet.UserId((a.Value * b.Value));

        public static global::Standard.Result__Snippet_UserId__Standard_DivisionError operator /(global::Snippet.UserId a, global::Snippet.UserId b)
        {
            var inspected = global::Standard.ResultArithmetic.DivideChecked(a.Value, b.Value).Inspect();
            if (inspected.IsTuple_2_Boolean_DivisionError)
            {
                return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
            }
            return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Success(new global::Snippet.UserId(inspected.AsTuple_2_Boolean_Int32.Item2));
        }

        public static global::Standard.Result__Snippet_UserId__Standard_DivisionError operator %(global::Snippet.UserId a, global::Snippet.UserId b)
        {
            var inspected = global::Standard.ResultArithmetic.RemainderChecked(a.Value, b.Value).Inspect();
            if (inspected.IsTuple_2_Boolean_DivisionError)
            {
                return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
            }
            return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Success(new global::Snippet.UserId(inspected.AsTuple_2_Boolean_Int32.Item2));
        }

        public static bool operator <(global::Snippet.UserId a, global::Snippet.UserId b)
            => (a.Value < b.Value);

        public static bool operator >(global::Snippet.UserId a, global::Snippet.UserId b)
            => (a.Value > b.Value);

        public static bool operator <=(global::Snippet.UserId a, global::Snippet.UserId b)
            => (a.Value <= b.Value);

        public static bool operator >=(global::Snippet.UserId a, global::Snippet.UserId b)
            => (a.Value >= b.Value);

        public static bool operator ==(global::Snippet.UserId a, global::Snippet.UserId b)
            => (a.Value == b.Value);

        public static bool operator !=(global::Snippet.UserId a, global::Snippet.UserId b)
            => (a.Value != b.Value);

        public static global::Snippet.UserId operator -(global::Snippet.UserId a)
            => new global::Snippet.UserId((-a.Value));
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

        public string Reserve(global::Snippet.UserId guest, string seat)
        {
            var eventName = (string)global::MistContext.Peek<string>();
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
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Desk closed with {this.count} reservations"));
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
