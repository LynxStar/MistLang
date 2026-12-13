using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class SlotBaseEmitter
{
    private static void EmitConstrainedAnswers(StructType structure, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var written = SlotBases.Aggregates(structure).Select(aggregate => SlotBases.Spelled(aggregate.Closings[0])).ToHashSet(StringComparer.Ordinal);

        foreach(var (reached, definition, _) in AbstractInheritance.Reached(SlotLift.Reached(structure), interner: null))
        {
            if(reached is not ConstructedType closing || !SlotBases.Forwards(definition).Any(forward => forward.ThroughConstraint))
            {
                continue;
            }

            var implemented = SlotBases.Spelled(closing);
            if(!written.Add(implemented))
            {
                continue;
            }

            foreach(var forward in SlotBases.Forwards(definition).Where(forward => forward.ThroughConstraint))
            {
                EmitConstrainedAnswer(definition, forward, closing, implemented, writer, diagnostics);
                anyEmitted = true;
            }
        }
    }

    // A constrained CLR call to an interface default boxes a struct. Its own answer reaches the carrier member through a second constrained call on the original location.
    private static void EmitConstrainedAnswer(
        MemberType type, Forwarded forward, ConstructedType closing, string implemented, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing));
        var carrier = TypeNameEmitter.Emit(BaseMembers.Carried(type, forward.Member, forward.Path));
        var name = $"{implemented}.{ForwardedName(type, forward.Member, implemented)}";
        var marker = MarkerParameter(type, forward.Member, implemented);

        switch(forward.Member)
        {
            case Method method:
                EmitConstrainedMethod(type, forward, method, name, carrier, marker, writer, diagnostics);
                break;

            case Property property:
                var read = Read(type, forward, property.Type);
                var access = $"ǀreceiver.{IdentifierSpelling.Of(property.Name)}";
                writer.WriteLine($"{read} {name}");

                using(writer.Block())
                {
                    EmitConstrainedAccessors(property.Getter is not null, forward.WritesProperty,
                        read, access, Cast(type, forward, property.Type), carrier, writer);
                }

                break;

            case Indexer indexer:
                string parameters;
                using(Reading(type, forward.Path))
                {
                    parameters = ParameterEmitter.Emit(indexer.ParametersList, diagnostics);
                }

                var result = Read(type, forward, indexer.Type);
                var index = $"ǀreceiver[{IndexArguments(type, forward, indexer)}]";
                var arguments = string.Join(", ", indexer.ParametersList.Select(parameter => IdentifierSpelling.Of(parameter.Name)));
                writer.WriteLine($"{result} {implemented}.this[{Prefix(marker)}{parameters}]");

                using(writer.Block())
                {
                    EmitConstrainedAccessors(indexer.Getter is not null, indexer.Setter is not null,
                        result, index, Cast(type, forward, indexer.Type), carrier, writer, parameters, arguments);
                }

                break;
        }
    }

    private static void EmitConstrainedMethod(
        MemberType type, Forwarded forward, Method method, string name, string carrier, string? marker, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        string signature;
        string local;

        using(Reading(type, forward.Path))
        {
            signature = MethodEmitter.EmitSignature(method, diagnostics, name, leadingParameter: marker);
            local = MethodEmitter.EmitSignature(method, diagnostics, "ǀforward", forwardingReceiver: true);
        }

        writer.WriteLine(signature);

        using(writer.Block())
        {
            var arguments = AbstractDispatch.DefaultArguments(method);
            var receiver = method.Modifiers.IsRef ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in this)" : "this";
            writer.WriteLine($"{AbstractDispatch.Returning(signature)}ǀforward(ref {receiver}{Tail(arguments)});");
            writer.WriteLine($"static {local} where ǀSelf : {carrier} => {(method.Modifiers.IsRef ? "ref " : "")}{MethodCall(type, forward, method, "ǀreceiver")};");
        }
    }

    private static void EmitConstrainedAccessors(
        bool get, bool set, string type, string access, string cast, string carrier, CSharpWriter writer, string parameters = "", string arguments = "")
    {
        if(get)
        {
            writer.WriteLine("get");
            using(writer.Block())
            {
                writer.WriteLine($"return ǀread(ref this{Tail(arguments)});");
                writer.WriteLine($"static {type} ǀread<ǀSelf>(ref ǀSelf ǀreceiver{Tail(parameters)}) where ǀSelf : {carrier} => {access};");
            }
        }

        if(set)
        {
            writer.WriteLine("set");
            using(writer.Block())
            {
                writer.WriteLine($"ǀwrite(ref this, value{Tail(arguments)});");
                writer.WriteLine($"static void ǀwrite<ǀSelf>(ref ǀSelf ǀreceiver, {type} value{Tail(parameters)}) where ǀSelf : {carrier} => {access} = {cast}value;");
            }
        }
    }

    private static string Tail(string text)
    {
        return text.Length == 0 ? "" : $", {text}";
    }
}