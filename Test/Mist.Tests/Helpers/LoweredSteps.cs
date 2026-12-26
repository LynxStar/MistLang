using System.Globalization;
using System.Text;
using Mist.Lowering;
using Mist.ProgramModel.Model.Members;

namespace Mist.Tests.Helpers;

/// <summary>
/// Writes a lowered body one step a line, so a test states the steps it expects as text.
/// </summary>
internal static class LoweredSteps
{
    public static string Of(LoweringResult result)
    {
        Assert.Empty(result.Refusals);
        var text = new StringBuilder();
        Write(result.Body!.Block, text, 0);
        return text.ToString().TrimEnd('\n');
    }

    private static void Write(LoweredBlock block, StringBuilder text, int depth)
    {
        foreach(var statement in block.Statements)
        {
            var indent = new string(' ', depth * 2);
            switch(statement)
            {
                case LoweredBlock nested:
                    Write(nested, text, depth);
                    break;

                case Branch branch:
                    _ = text.Append(indent).Append("branch ").Append(Operand(branch.Condition)).Append('\n');
                    Write(branch.Then, text, depth + 1);
                    if(branch.Otherwise is { } otherwise)
                    {
                        _ = text.Append(indent).Append("otherwise\n");
                        Write(otherwise, text, depth + 1);
                    }

                    break;

                default:
                    _ = text.Append(indent).Append(Step(statement)).Append('\n');
                    break;
            }
        }
    }

    private static string Step(LoweredStatement statement)
    {
        return statement switch
        {
            Declare { Initial: null } declare => $"declare {declare.Local.Name}: {declare.Local.Type.Name}",
            Declare declare => $"declare {declare.Local.Name}: {declare.Local.Type.Name} = {Operation(declare.Initial!)}",
            Store store => $"store {Operand(store.Target)} = {Operand(store.Value)}",
            Evaluate evaluate => $"evaluate {Operation(evaluate.Operation)}",
            Return { Value: null } => "return",
            Return result => $"return {Operand(result.Value!)}",
            _ => statement.GetType().Name,
        };
    }

    private static string Operation(Operation operation)
    {
        return operation switch
        {
            Copy copy => Operand(copy.Value),
            Read read => $"read {Operand(read.Place)}",
            Mist.Lowering.Convert convert => $"{convert.Kind}({Operand(convert.Value)}) as {convert.Type.Name}",
            Test { Tested: null } test => $"{test.Kind}({Operand(test.Value)})",
            Test test => $"{test.Kind}({Operand(test.Value)}, {test.Tested!.Name})",
            Call call => $"call {Receiver(call.Receiver)}{call.Method.Name}({string.Join(", ", call.Arguments.Select(argument => Operand(argument.Value)))})",
            GetProperty get => $"get {Receiver(get.Receiver)}{get.Property.Name}",
            BinaryOperation binary => $"{Operand(binary.Left)} {binary.Kind} {Operand(binary.Right)}",
            UnaryOperation unary => $"{unary.Kind} {Operand(unary.Operand)}",
            _ => operation.GetType().Name,
        };
    }

    private static string Receiver(Operand? receiver)
    {
        return receiver is null ? string.Empty : Operand(receiver) + ".";
    }

    private static string Operand(Operand operand)
    {
        return operand switch
        {
            Constant { Kind: ConstantKind.Absent } => "absent",
            Constant { Kind: ConstantKind.Unit } => "unit",
            Constant { Value: string text } => $"\"{text}\"",
            Constant constant => System.Convert.ToString(constant.Value, CultureInfo.InvariantCulture)!,
            LocalValue value => value.Local.Name,
            LocalPlace place => place.Local.Name,
            PayloadPlace payload => $"payload({Operand(payload.Optional)})",
            MemberPlace member => $"{Operand(member.Holder)}.{(member.Member as Field)?.Name ?? ((Property)member.Member).Name}",
            _ => operand.GetType().Name,
        };
    }
}