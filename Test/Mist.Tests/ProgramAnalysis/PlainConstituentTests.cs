using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PlainConstituentTests
{
    [Theory]
    [InlineData("Int32", "Pos, Int32", true, false)]
    [InlineData("Int32", "Pos, Int32, Int64", true, true)]
    [InlineData("Pos", "Adult, Int32", true, false)]
    [InlineData("Int32", "BigPos, Int32", true, true)]
    [InlineData("Byte", "Pos, Int32", true, false)]
    [InlineData("Int64", "Pos, Int64", true, true)]
    [InlineData("Int32", "Pos, Int64", false, false)]
    [InlineData("Int32", "Pos, Adult, Int64", true, true)]
    [InlineData("Int32", "Pos, BigPos, Int64", true, false)]
    [InlineData("Byte", "Pos, Int64", false, false)]
    [InlineData("Int32", "Ratio, Int64", true, true)]
    [InlineData("Int32", "Ratio, Decimal", false, false)]
    [InlineData("Byte", "Ratio, Int32", true, true)]
    [InlineData("Int32", "Pos, String", false, false)]
    [InlineData("String", "Seat, String", true, false)]
    [InlineData("String", "Seat, Int32", false, false)]
    [InlineData("Int32", "Pos, Adult", false, false)]
    [InlineData("Int32", "SmallByte, Byte", false, false)]
    [InlineData("50", "SmallByte, Byte", false, false)]
    [InlineData("50", "SmallByte, Int64", false, false)]
    [InlineData("50", "SmallByte, Int32", true, true)]
    [InlineData("300", "SmallByte, Int64", true, true)]
    [InlineData("Int32", "Pos", false, false)]
    [InlineData("Level", "Pos, Int32", true, false)]
    [InlineData("Level", "Ratio, Int64", true, false)]
    [InlineData("Level", "Pos, Level", true, true)]
    [InlineData("Student", "Grown, Student", true, true)]
    [InlineData("Graduate", "Grown, Student", true, true)]
    [InlineData("Graduate", "Grown, Person", true, false)]
    [InlineData("Person", "Grown, Student", false, false)]
    [InlineData("Person", "Grown, Named", true, true)]
    [InlineData("Person", "Grown, Elder, Named", true, false)]
    [InlineData("Student", "Grown, Named, Walker", true, true)]
    [InlineData("Code", "Coded, IClonable", false, false)]
    [InlineData("Money to Int32", "Pos, Int32", true, true)]
    [InlineData("Money to Int32", "Ratio, Int64", true, true)]
    [InlineData("Money to Int32", "Pos, Adult", false, false)]
    [InlineData("Money to Int32", "Pos, Int64", false, false)]
    public void AValueIsTakenByAPlainConstituentOnlyWhereNoRefinedOneWouldHoldIt(string value, string target, bool byFactory, bool byConversion)
    {
        var h = new HandBuiltRefinements();
        var named = new AbstractType("Named", "Probe", new Scope(null), null, null);
        var walker = new AbstractType("Walker", "Probe", new Scope(null), null, null);
        var clonable = new AbstractType("IClonable<>", "Standard", new Scope(null), null, null);
        var person = HandBuiltModel.Class("Person");
        var student = HandBuiltModel.Class("Student", person);
        var graduate = HandBuiltModel.Class("Graduate", student);
        var level = HandBuiltModel.Enum("Level", h.Int);
        var code = new ClassType("Code", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        person.BaseAbstractTypes.Add(named);
        student.BaseAbstractTypes.Add(walker);
        code.BaseAbstractTypes.Add(clonable);

        var parts = target.Split(", ").Select(typed).ToList();
        var union = parts is [var only] ? only : h.Built.Interner.GetOrCreateUnionType(parts);
        Expression written = value switch
        {
            "50" or "300" => h.Literal(long.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
            "Money to Int32" => converted(),
            _ => HandBuiltRefinements.Local(typed(value)),
        };

        Assert.Equal(
            (byFactory, byConversion, false),
            (PlainConstituent.Takes(union, written, PlainEntry.Factory), PlainConstituent.Takes(union, written, PlainEntry.Conversion), PlainConstituent.Takes(union, written, PlainEntry.None)));

        ImplicitConversionExpression converted()
        {
            var money = HandBuiltModel.Class("Money");
            var called = HandBuiltModel.Conversion(money, money, h.Int);
            return new ImplicitConversionExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(money), union, [new ConversionFunction(called, money, h.Int)]);
        }

        IMistType typed(string name)
        {
            return name switch
            {
                "Pos" => h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, name),
                "Adult" => h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, name),
                "BigPos" => h.Refine(h.Built.Type("Int64"), ComparisonKind.GreaterThan, h.Literal(0L, h.Built.Type("Int64")), name),
                "SmallByte" => h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThan, 3L, name),
                "Ratio" => h.Refine(h.Double, ComparisonKind.LessThanOrEqual, 1.0, name),
                "Seat" => h.Regex("^[A-Z][1-9]$", name),
                "Grown" or "Elder" => HandBuiltModel.Refined(person, name),
                "Coded" => HandBuiltModel.Refined(code, name),
                "Named" => named,
                "Walker" => walker,
                "IClonable" => clonable,
                "Person" => person,
                "Student" => student,
                "Graduate" => graduate,
                "Level" => level,
                "Code" => code,
                _ => h.Built.Type(name),
            };
        }
    }
}