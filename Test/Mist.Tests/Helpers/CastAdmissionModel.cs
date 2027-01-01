using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class CastAdmissionModel
{
    private readonly Dictionary<string, IMistType> types = new(StringComparer.Ordinal);

    public HandBuiltModel Built { get; }

    public CastAdmissionModel(HandBuiltModel? built = null)
    {
        Built = built ?? new HandBuiltModel();
        var integer = Built.Type("Int32");
        var wide = Built.Type("Int64");
        var small = Built.Type("Byte");
        var text = Built.Type("String");
        types.Add("Priority", HandBuiltModel.Enum("Priority", integer));
        var rival = HandBuiltModel.Enum("Rival", integer);
        rival.MembersList.Add(new EnumMember("One", false, HandBuiltModel.Literal(integer, 1)));
        types.Add("Rival", rival);
        types.Add("Wide", HandBuiltModel.Enum("Wide", wide));
        types.Add("Color", HandBuiltModel.Enum("Color", small));
        types.Add("Mixed", HandBuiltModel.Enum("Mixed", Built.Interner.GetOrCreateUnionType([integer, text])));
        types.Add("Byte?", Built.Interner.GetOrCreateUnionType([small, Built.Type("Void")]));
        types.Add("SmallAdult", new RefinedType(small, HandBuiltModel.Node(), "SmallAdult")
        {
            Predicate = new ComparisonPattern(HandBuiltModel.Node(), small, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 18)),
        });

        var counter = AddClass("Counter");
        _ = HandBuiltModel.Conversion(counter, counter, integer);
        var reading = AddClass("Reading");
        var meters = AddClass("Meters");
        _ = HandBuiltModel.Conversion(reading, reading, meters);
        var feet = AddClass("Feet");
        _ = HandBuiltModel.Conversion(feet, meters, feet, isImplicit: false);
        var yards = AddClass("Yards");
        _ = HandBuiltModel.Conversion(yards, meters, yards);
        var fathoms = AddClass("Fathoms");
        _ = HandBuiltModel.Conversion(fathoms, Built.Type("Double"), fathoms, isImplicit: false);
        var crate = AddClass("Crate");
        _ = HandBuiltModel.Conversion(crate, small, crate, isImplicit: false);
        var bin = AddClass("Bin");
        _ = HandBuiltModel.Conversion(bin, text, bin, isImplicit: false);
        _ = HandBuiltModel.Conversion(bin, small, bin, isImplicit: false);
        var tally = AddClass("Tally");
        _ = HandBuiltModel.Conversion(tally, tally, integer);
        _ = HandBuiltModel.Conversion(tally, tally, wide);
    }

    public IMistType Type(string name)
    {
        return types.TryGetValue(name, out var type) ? type : Built.Type(name);
    }

    private Expression Operand(string source, object? constant)
    {
        if(source == "Rival")
        {
            var type = (EnumType)Type(source);
            var member = type.MembersList.Single();
            var at = HandBuiltModel.Node();
            return new MemberAccessExpression(at, new TypeReferenceExpression(at, type), member.Name, type,
                member: new EnumMemberResult(member, type));
        }

        return constant is null
            ? new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", Type(source)))
            : HandBuiltModel.Literal(Type(source), constant);
    }

    public CastOperator Operator(string source, string target, string parameter)
    {
        var from = Type(source);
        var to = Type(target);
        var declaring = to.FullyQualifiedName == "Standard.Int64" ? (MemberType)from : (MemberType)to;
        return declaring.CastOperatorsList.Single(conversion => conversion.TargetType == to && conversion.SourceParameter.Type == Type(parameter));
    }

    public CastExpression Cast(string source, string target, object? constant, string? parameter = null, bool optionalResult = false)
    {
        var to = Type(target);
        var operand = Operand(source, constant);
        if(parameter is not null)
        {
            var called = Operator(source, target, parameter);
            var parameterType = called.SourceParameter.Type;
            if(source is "Reading" or "Counter")
            {
                var implicitOperator = ((MemberType)Type(source)).CastOperatorsList.Single();
                operand = new ImplicitConversionExpression(HandBuiltModel.Node(), operand, implicitOperator.TargetType,
                    [new ConversionFunction(implicitOperator, Type(source), implicitOperator.TargetType)]);
            }

            return new CastExpression(HandBuiltModel.Node(), operand, to, [new ConversionFunction(called, parameterType, to)], to);
        }

        var result = optionalResult ? Built.Interner.GetOrCreateUnionType([to, Built.Type("Void")]) : to;
        return new CastExpression(HandBuiltModel.Node(), operand, to, [], result);
    }

    private ClassType AddClass(string name)
    {
        var type = HandBuiltModel.Class(name);
        types.Add(name, type);
        return type;
    }
}