#!/usr/bin/env python3
"""Turns coverlet cobertura reports into the tables of RESULTS.md.

usage: tables.py REPORT_DIR OUT_DIR
REPORT_DIR holds full-off.xml and full-on.xml (samples/AllFeaturesV2), and optionally norouted-{off,on}.xml
(the same program without the two samples that close a generic with a run-time value), hello-{off,on}.xml
(samples/HelloMist) and generic-{off,on}.xml (samples/GenericTypes).
"""
import collections
import os
import sys
import xml.etree.ElementTree as ET

# The mechanism names of spikes/backend/map-digest.md, sections d_gen_slots .. d_struct.
GROUPS = {
    "d_gen_slots": ["SlotRoutes", "SlotBases", "SlotReach", "SlotSensitivity", "SlotAnchors", "SlotPredicates",
                    "PassedClosings", "DividedSlots", "LengthClosings", "SlotLift", "AppliedSlotLifts", "SlotOptionals",
                    "HiddenSlot", "SlotWriters", "DefaultClosings", "HiddenSlotRelays"],
    "d_gen_witness": ["ClosingWitnesses", "ConstructorWitnesses", "DefaultWitnesses", "ContextKeyWitnesses",
                      "EnclosingWitnesses", "ConstructorConstraintInterfaces", "ZeroedFactories", "HeldFactories",
                      "DefaultSynthesis", "DefaultConstraintWitness", "StaticDefaults", "StaticDefaultOrder",
                      "StoredDefaults", "ReceiverDefaults"],
    "d_gen_copies": ["UnionSpecialization", "CopyReach", "SpecializationGrowth", "SpecializationCycles",
                     "NestedUnionPlacement", "NestedUnionDependencies", "CarrierVisibility", "UnionEntry",
                     "UnionCarrierNames", "HeldUnions", "DependentCarrierNames", "StaticHolders", "ClosingStatics"],
    "d_gen_other": ["MonomorphSet", "PackWidthGrowth", "StampInstantiations", "ConstraintClosureMap", "RespelledAnswers",
                    "StorageStamping", "StampRepresentation", "DelegateCeiling", "StorageLimits", "UnknownUnions",
                    "RespelledGroups", "OverloadPinning", "QualifiedCall", "StampVisibility", "Monomorph", "StructStamp",
                    "UnknownClosings", "ClosingFills"],
    "d_struct": ["StructFlattener", "FlattenedStruct", "DefaultMemberDuplication", "KeptDefaults", "HiddenBaseCall",
                 "AbsorbedOverloads", "StructAncestorFactory", "BaseMembers", "AbsorbedAbstracts"],
}
MECHANISM = {name: group for group, names in GROUPS.items() for name in names}

# What each mechanism is for, read from the same sections of the digest (the reader's labels, not a measurement).
PURPOSES = {
    "A value known only at run time": ["SlotRoutes", "SlotReach", "SlotSensitivity", "SlotAnchors", "SlotPredicates",
                                       "PassedClosings", "DividedSlots", "LengthClosings", "StaticHolders", "ClosingStatics"],
    "A fact about T passed into a shared body": ["ClosingWitnesses", "ConstructorWitnesses", "DefaultWitnesses",
                                                 "ContextKeyWitnesses", "EnclosingWitnesses", "ConstructorConstraintInterfaces",
                                                 "ZeroedFactories", "HeldFactories", "DefaultConstraintWitness"],
    "A view closed with unknown": ["SlotBases", "UnknownUnions", "UnknownClosings", "BaseMembers"],
    "Struct inheritance and default methods": ["StructFlattener", "FlattenedStruct", "DefaultMemberDuplication", "KeptDefaults",
                                               "HiddenBaseCall", "AbsorbedOverloads", "StructAncestorFactory", "AbsorbedAbstracts"],
    "Making and placing the copies": ["UnionSpecialization", "CopyReach", "SpecializationGrowth", "SpecializationCycles",
                                      "NestedUnionPlacement", "NestedUnionDependencies", "CarrierVisibility",
                                      "DependentCarrierNames"],
    "One declaration per pack width": ["MonomorphSet", "PackWidthGrowth", "Monomorph"],
    "Associated types": ["SlotLift", "AppliedSlotLifts", "SlotOptionals"],
    "An abstract's member on a struct": ["HiddenSlot", "SlotWriters", "HiddenSlotRelays"],
    "Union carriers": ["UnionEntry", "UnionCarrierNames", "HeldUnions"],
    "Defaults and storage that starts from them": ["DefaultClosings", "DefaultSynthesis", "StaticDefaults", "StaticDefaultOrder",
                                                   "StoredDefaults", "ReceiverDefaults", "StampInstantiations",
                                                   "ConstraintClosureMap", "StorageStamping", "StampRepresentation",
                                                   "StorageLimits", "StampVisibility", "StructStamp", "ClosingFills"],
    "Naming the member C# must call": ["RespelledAnswers", "RespelledGroups", "OverloadPinning", "QualifiedCall", "DelegateCeiling"],
}
assert sorted(name for names in PURPOSES.values() for name in names) == sorted(MECHANISM)


def load(path):
    """file -> {line: hits}, (file, class) -> {line: hits}, (file, class, method) -> {line: hits}"""
    files = collections.defaultdict(dict)
    classes = collections.defaultdict(dict)
    methods = collections.defaultdict(dict)
    for _, element in ET.iterparse(path):
        if element.tag != "class":
            continue
        name = element.get("filename")
        if name.startswith("Backends/"):
            # A lambda or state machine is its own cobertura class; it is counted with the class that wrote it.
            owner = element.get("name").split("/")[0].split("<")[0]
            for line in element.findall("lines/line"):
                number, hits = int(line.get("number")), int(line.get("hits"))
                for table, key in ((files, name), (classes, (name, owner))):
                    table[key][number] = table[key].get(number, 0) + hits
            for method in element.findall("methods/method"):
                key = (name, owner, method.get("name"))
                for line in method.findall("lines/line"):
                    number, hits = int(line.get("number")), int(line.get("hits"))
                    methods[key][number] = methods[key].get(number, 0) + hits
        element.clear()
    return files, classes, methods


def counts(lines):
    return len(lines), sum(1 for hits in lines.values() if hits > 0)


def mechanism(path):
    stem = os.path.basename(path).split(".")[0]
    return stem if stem in MECHANISM else None


def run(lines):
    return {line for line, hits in lines.items() if hits > 0}


def main():
    reports, out = sys.argv[1:3]
    off_files, off_classes, off_methods = load(os.path.join(reports, "full-off.xml"))
    on_files, on_classes, on_methods = load(os.path.join(reports, "full-on.xml"))
    os.makedirs(out, exist_ok=True)

    rows = []
    for name in sorted(off_files):
        total, off = counts(off_files[name])
        _, on = counts(on_files.get(name, {}))
        both = len(run(off_files[name]) & run(on_files.get(name, {})))
        rows.append((name, total, off, on, off - both, on - both, mechanism(name) or "", MECHANISM.get(mechanism(name), ""),
                     sum(off_files[name].values()), sum(on_files.get(name, {}).values())))

    with open(os.path.join(out, "FILES.tsv"), "w") as table:
        table.write("file\texecutable\trun_off\trun_on\tonly_off\tonly_on\tmechanism\tgroup\texecutions_off\texecutions_on\n")
        for row in rows:
            table.write("\t".join(str(cell) for cell in row) + "\n")

    with open(os.path.join(out, "CLASSES.tsv"), "w") as table:
        table.write("file\tclass\texecutable\trun_off\trun_on\n")
        for key in sorted(off_classes):
            total, off = counts(off_classes[key])
            _, on = counts(on_classes.get(key, {}))
            table.write(f"{key[0]}\t{key[1]}\t{total}\t{off}\t{on}\n")

    extra = {}
    for label in ("norouted-off", "norouted-on", "hello-off", "hello-on", "generic-off", "generic-on"):
        path = os.path.join(reports, label + ".xml")
        if os.path.exists(path):
            extra[label] = load(path)

    with open(os.path.join(out, "METHODS.tsv"), "w") as table:
        table.write("file\tclass\tmethod\texecutable\trun_off\trun_on\texecutions_off\texecutions_on"
                    + "".join(f"\trun_{label.replace('-', '_')}" for label in extra) + "\n")
        for key in sorted(off_methods):
            total, off = counts(off_methods[key])
            _, on = counts(on_methods.get(key, {}))
            more = "".join(f"\t{counts(report[2].get(key, {}))[1]}" for report in extra.values())
            table.write(f"{key[0]}\t{key[1]}\t{key[2]}\t{total}\t{off}\t{on}\t{sum(off_methods[key].values())}\t{sum(on_methods.get(key, {}).values())}{more}\n")

    def total(selected):
        return [sum(row[i] for row in selected) for i in (1, 2, 3, 4, 5, 8, 9)]

    def line(label, selected, files=True):
        executable, off, on, only_off, only_on, executions_off, executions_on = total(selected)
        count = f" {len(selected)} |" if files else ""
        return (f"| {label} |{count} {executable} | {off} | {on} | {only_off} | {only_on} | {executable - off - only_on} |"
                f" {executions_off} | {executions_on} |")

    header = "Executable | Run off | Run on | Only off | Only on | Neither | Executions off | Executions on |"
    with open(os.path.join(out, "SUMMARY.md"), "w") as summary:
        def emit(text=""):
            summary.write(text + "\n")

        emit("## Totals")
        emit()
        emit("| Scope | Files | " + header)
        emit("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |")
        scopes = [("Source/Mist/Backends", rows)]
        scopes += [(folder, [row for row in rows if f"/{folder}/" in row[0]]) for folder in ("Lowering", "Emitter")]
        scopes += [(group, [row for row in rows if row[7] == group]) for group in GROUPS]
        scopes.append(("The five groups", [row for row in rows if row[7]]))
        for label, selected in scopes:
            emit(line(label, selected))

        for group, names in GROUPS.items():
            emit()
            emit(f"## {group}")
            emit()
            emit("| Mechanism | Files | " + header)
            emit("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |")
            for name in names:
                emit(line(name, [row for row in rows if row[6] == name]))

        emit()
        emit("## Files that run with the switch off and never with it on")
        emit()
        stopped = [row for row in rows if row[2] > 0 and row[3] == 0]
        emit("None." if not stopped else "| File | Executable | Run off |\n| --- | ---: | ---: |")
        for row in stopped:
            emit(f"| {row[0]} | {row[1]} | {row[2]} |")

        emit()
        emit("## Classes that run with the switch off and never with it on")
        emit()
        stopped = [key for key in sorted(off_classes) if counts(off_classes[key])[1] > 0 and counts(on_classes.get(key, {}))[1] == 0]
        emit("None." if not stopped else "| File | Class | Executable | Run off |\n| --- | --- | ---: | ---: |")
        for key in stopped:
            executable, off = counts(off_classes[key])
            emit(f"| {key[0]} | {key[1]} | {executable} | {off} |")

        emit()
        emit("## Methods that run with the switch off and never with it on")
        emit()
        emit("| File | Class | Method | Executable | Run off |")
        emit("| --- | --- | --- | ---: | ---: |")
        for key in sorted(off_methods, key=lambda key: -counts(off_methods[key])[1]):
            executable, off = counts(off_methods[key])
            if off > 0 and counts(on_methods.get(key, {}))[1] == 0:
                emit(f"| {key[0]} | {key[1].split('.')[-1]} | {key[2]} | {executable} | {off} |")

        emit()
        emit("## Files that run in neither mode")
        emit()
        emit("| File | Executable |")
        emit("| --- | ---: |")
        for row in rows:
            if row[2] == 0 and row[3] == 0:
                emit(f"| {row[0]} | {row[1]} |")

        others = {label: report[0] for label, report in extra.items()}
        if len(others) < 6:
            return

        def lines(report, selected):
            return {(row[0], number) for row in selected for number in run(report.get(row[0], {}))}

        emit()
        emit("## What the lines that run with the switch on are reached by")
        emit()
        emit("| Scope | Run on | Also in the program without run-time closings | Only with run-time closings | Also in GenericTypes alone | Also in HelloMist alone |")
        emit("| --- | ---: | ---: | ---: | ---: | ---: |")
        detail = scopes + [(name, [row for row in rows if row[6] == name]) for name in MECHANISM]
        for label, selected in detail:
            full = lines(on_files, selected)
            plain = lines(others["norouted-on"], selected)
            emit(f"| {label} | {len(full)} | {len(full & plain)} | {len(full - plain)} |"
                 f" {len(full & lines(others['generic-on'], selected))} | {len(full & lines(others['hello-on'], selected))} |")

        emit()
        emit("## The five groups by what each mechanism is for")
        emit()
        emit("| Purpose | Mechanisms | Executable | Run off | Run on | Only off | Run on without run-time closings | Only off there | Run on in HelloMist alone |")
        emit("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |")
        for purpose, names in PURPOSES.items():
            selected = [row for row in rows if row[6] in names]
            plain_off, plain_on = lines(others["norouted-off"], selected), lines(others["norouted-on"], selected)
            emit(f"| {purpose} | {len(names)} | {sum(row[1] for row in selected)} | {sum(row[2] for row in selected)} |"
                 f" {sum(row[3] for row in selected)} | {sum(row[4] for row in selected)} | {len(plain_on)} | {len(plain_off - plain_on)} |"
                 f" {len(lines(others['hello-on'], selected))} |")

        emit()
        emit("## The same comparison in the program without run-time closings")
        emit()
        emit("| Scope | Executable | Run off | Run on | Only off | Only on |")
        emit("| --- | ---: | ---: | ---: | ---: | ---: |")
        for label, selected in detail:
            off, on = lines(others["norouted-off"], selected), lines(others["norouted-on"], selected)
            emit(f"| {label} | {sum(row[1] for row in selected)} | {len(off)} | {len(on)} | {len(off - on)} | {len(on - off)} |")

        emit()
        emit("## Smaller programs")
        emit()
        emit("| Scope | HelloMist off | HelloMist on | GenericTypes off | GenericTypes on |")
        emit("| --- | ---: | ---: | ---: | ---: |")
        for label, selected in scopes:
            emit(f"| {label} | " + " | ".join(str(len(lines(others[name], selected)))
                                              for name in ("hello-off", "hello-on", "generic-off", "generic-on")) + " |")


main()
