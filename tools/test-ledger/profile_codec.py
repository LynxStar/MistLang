#!/usr/bin/env python3
"""Schema 4 relational, lossless packing of the schema 1 TRX projection."""
import base64
import copy
import datetime
import json
import re
import uuid

STAMP = re.compile(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)\.(\d+)(Z|[+-]\d\d:\d\d)$")
DURATION = re.compile(r"^(\d\d):(\d\d):(\d\d)\.(\d{7})$")
EPOCH = datetime.datetime(1970, 1, 1, tzinfo=datetime.timezone.utc)


def ticks(text):
    match = STAMP.match(text)
    if not match or len(match[2]) != 7:
        return None
    dt = datetime.datetime.fromisoformat(match[1] + match[3].replace("Z", "+00:00"))
    delta = dt - EPOCH
    return (delta.days * 86400 + delta.seconds) * 10_000_000 + int(match[2]), match[3]


def stamp(value, zone):
    seconds, fraction = divmod(value, 10_000_000)
    tz = datetime.timezone.utc if zone == "Z" else datetime.datetime.fromisoformat("1970-01-01T00:00:00" + zone).tzinfo
    dt = (EPOCH + datetime.timedelta(seconds=seconds)).astimezone(tz)
    return dt.strftime("%Y-%m-%dT%H:%M:%S") + f".{fraction:07d}" + zone


def duration_ticks(text):
    match = DURATION.match(text)
    return ((int(match[1]) * 60 + int(match[2])) * 60 + int(match[3])) * 10_000_000 + int(match[4]) if match else None


def duration_text(value):
    seconds, fraction = divmod(value, 10_000_000)
    hours, rest = divmod(seconds, 3600)
    minutes, seconds = divmod(rest, 60)
    return f"{hours:02d}:{minutes:02d}:{seconds:02d}.{fraction:07d}"


def numbers(values):
    output = bytearray()
    previous = 0
    for value in values:
        if value is None:
            number = 0
        else:
            difference = value - previous
            previous = value
            number = (difference * 2 if difference >= 0 else -difference * 2 - 1) + 1
        while number >= 128:
            output.append((number & 127) | 128)
            number >>= 7
        output.append(number)
    return base64.b64encode(output).decode()


def un_numbers(text):
    output = []
    previous = 0
    value = shift = 0
    for byte in base64.b64decode(text):
        value |= (byte & 127) << shift
        if byte & 128:
            shift += 7
            continue
        if value == 0:
            output.append(None)
        else:
            encoded = value - 1
            previous += encoded // 2 if encoded % 2 == 0 else -(encoded // 2) - 1
            output.append(previous)
        value = shift = 0
    assert shift == 0
    return output


def column_pack(assembly):
    rows = assembly.pop("execution_rows")
    declared = {execution: index for index, executions in assembly["definition_refs"] for execution in executions}
    executed = {row[0]: row[1] for row in rows}
    for row in rows:
        if row[0] in declared:
            if row[1] == declared[row[0]]:
                row[1] = None
            elif row[1] is None:
                row[5]["__no_definition__"] = True
        if row[4] is not None and row[3] is not None:
            row[4] -= row[3] + (row[2] or 0)
    assembly["execution_columns"] = [numbers([row[i] for row in rows]) for i in range(5)]
    assembly["execution_remaining"] = [row[5:] for row in rows]
    refs = assembly["definition_refs"]
    if all(len(execs) == 1 for _, execs in refs):
        del assembly["definition_refs"]
        assembly["definition_columns"] = [numbers([row[0] for row in refs]), numbers([row[1][0] for row in refs])]
    entries = assembly["entries"]
    if entries and all(set(entry) == {"testId", "executionId", "testListId"} and isinstance(entry["testId"], dict) for entry in entries):
        lists = {entry["testListId"] for entry in entries}
        if len(lists) == 1:
            del assembly["entries"]
            if all(executed.get(entry["executionId"]) == entry["testId"]["definition"] for entry in entries):
                assembly["entry_execution_indices"] = [numbers([entry["executionId"] for entry in entries]), next(iter(lists))]
            else:
                assembly["entry_columns"] = [numbers([entry["testId"]["definition"] for entry in entries]),
                                             numbers([entry["executionId"] for entry in entries]), next(iter(lists))]


def column_unpack(assembly):
    if "definition_columns" in assembly:
        indices, executions = [un_numbers(value) for value in assembly.pop("definition_columns")]
        assembly["definition_refs"] = [[index, [execution]] for index, execution in zip(indices, executions)]
    declared = {execution: index for index, executions in assembly["definition_refs"] for execution in executions}
    columns = [un_numbers(value) for value in assembly.pop("execution_columns")]
    remaining = assembly.pop("execution_remaining")
    assert all(len(column) == len(remaining) for column in columns)
    rows = []
    for i, extra in enumerate(remaining):
        row = [column[i] for column in columns] + extra
        if row[1] is None and not row[5].pop("__no_definition__", False):
            row[1] = declared.get(row[0])
        if row[4] is not None and row[3] is not None:
            row[4] += row[3] + (row[2] or 0)
        rows.append(row)
    assembly["execution_rows"] = rows
    if "execution_original_order" in assembly:
        positions = un_numbers(assembly.pop("execution_original_order"))
        assembly["execution_rows"] = [row for _, row in sorted(zip(positions, rows))]
    if "entry_execution_indices" in assembly:
        executions, test_list = assembly.pop("entry_execution_indices")
        executed = {row[0]: row[1] for row in rows}
        assembly["entries"] = [{"testId": {"definition": executed[execution]}, "executionId": execution, "testListId": test_list}
                               for execution in un_numbers(executions)]
    if "entry_columns" in assembly:
        indices, executions, test_list = assembly.pop("entry_columns")
        assembly["entries"] = [{"testId": {"definition": index}, "executionId": execution, "testListId": test_list}
                               for index, execution in zip(un_numbers(indices), un_numbers(executions))]


def definition_pack(definitions):
    groups = {}

    def leaves(value, path=()):
        if isinstance(value, dict):
            return [leaf for key in sorted(value) for leaf in leaves(value[key], path + (key,))]
        if isinstance(value, list):
            return [leaf for i, item in enumerate(value) for leaf in leaves(item, path + (i,))]
        return [(path, value)]

    def shape(value):
        if isinstance(value, dict):
            return {key: shape(value[key]) for key in sorted(value)}
        if isinstance(value, list):
            return [shape(item) for item in value]
        return type(value).__name__

    for index, definition in enumerate(definitions):
        key = json.dumps(shape(definition), separators=(",", ":"))
        groups.setdefault(key, []).append((index, definition))
    result = []
    for group in groups.values():
        columns = list(zip(*(leaves(definition) for _, definition in group)))
        fields = []
        for column in columns:
            path = column[0][0]
            values = [value for _, value in column]
            if all(value == values[0] for value in values):
                continue
            if all(isinstance(value, str) and re.fullmatch(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", value) for value in values):
                fields.append({"path": path, "uuids": base64.b64encode(b"".join(uuid.UUID(value).bytes for value in values)).decode()})
            elif all(isinstance(value, str) for value in values):
                dictionary = sorted(set(values))
                indices = {value: i for i, value in enumerate(dictionary)}
                fields.append({"path": path, "dictionary": dictionary, "indices": numbers([indices[value] for value in values])})
            else:
                fields.append({"path": path, "values": values})
        result.append({"template": group[0][1], "indices": numbers([index for index, _ in group]), "fields": fields})
    return result


def definition_unpack(groups):
    definitions = {}
    for group in groups:
        indices = un_numbers(group["indices"])
        members = [copy.deepcopy(group["template"]) for _ in indices]
        for field in group["fields"]:
            if "uuids" in field:
                raw = base64.b64decode(field["uuids"])
                values = [str(uuid.UUID(bytes=raw[i:i+16])) for i in range(0, len(raw), 16)]
            elif "dictionary" in field:
                values = [field["dictionary"][i] for i in un_numbers(field["indices"])]
            else:
                values = field["values"]
            for member, value in zip(members, values):
                target = member
                for key in field["path"][:-1]:
                    target = target[key]
                target[field["path"][-1]] = value
        definitions.update(zip(indices, members))
    return [definitions[i] for i in range(len(definitions))]


def pack(attempts):
    attempts = copy.deepcopy(attempts)
    definitions = []
    lookup = {}
    for attempt in attempts:
        for assembly in attempt.get("assemblies", []):
            ids = []
            id_lookup = {}

            def execution(value):
                if value not in id_lookup:
                    id_lookup[value] = len(ids)
                    ids.append(value)
                return id_lookup[value]

            local_definitions = []
            test_ids = {}
            for definition in assembly.pop("definitions"):
                value = copy.deepcopy(definition)
                execs = []
                for child in value[3]:
                    if child[0] == "Execution":
                        execs.append(execution(child[1].pop("id")) if "id" in child[1] else None)
                key = json.dumps(value, sort_keys=True, separators=(",", ":"))
                if key not in lookup:
                    lookup[key] = len(definitions)
                    definitions.append(value)
                index = lookup[key]
                local_definitions.append([index, execs])
                test_ids[value[1]["id"]] = index
            assembly["definition_refs"] = local_definitions
            original = assembly.pop("results")
            base = ticks(original[0][0].get("startTime", "")) if original else None
            assembly["clock"] = base
            constants = {}
            if original:
                for key, value in original[0][0].items():
                    if key not in ("executionId", "relativeResultsDirectory", "testId", "testName", "duration", "startTime", "endTime") and all(attrs.get(key) == value for attrs, _ in original):
                        constants[key] = value
            assembly["result_constants"] = constants
            packed = []
            for attrs, details in original:
                attrs = attrs.copy()
                exec_index = execution(attrs.pop("executionId")) if "executionId" in attrs else None
                test_id = attrs.pop("testId", None)
                definition = test_ids.get(test_id)
                if definition is None and test_id is not None:
                    attrs["testId"] = test_id
                if "testName" not in attrs:
                    attrs["__name_absent__"] = True
                if definition is not None and attrs.get("testName") == definitions[definition][1].get("name"):
                    del attrs["testName"]
                if exec_index is not None and attrs.get("relativeResultsDirectory") == ids[exec_index]:
                    attrs["relativeResultsDirectory"] = {"execution": True}
                for key in constants:
                    del attrs[key]
                clocks = []
                for key in ("duration", "startTime", "endTime"):
                    value = duration_ticks(attrs.get(key, "")) if key == "duration" else ticks(attrs.get(key, ""))
                    if key != "duration":
                        value = value[0] - base[0] if base and value and value[1] == base[1] else None
                    clocks.append(value)
                    if value is not None:
                        del attrs[key]
                packed.append([exec_index, definition, *clocks, attrs, details])
            assembly["execution_rows"] = packed
            for entry in assembly["entries"]:
                if "executionId" in entry:
                    entry["executionId"] = execution(entry["executionId"])
                if entry.get("testId") in test_ids:
                    entry["testId"] = {"definition": test_ids[entry["testId"]]}
            assembly["execution_uuid_bytes"] = base64.b64encode(b"".join(uuid.UUID(value).bytes for value in ids)).decode()
            column_pack(assembly)
    return {"schema": 4, "definition_groups": definition_pack(definitions), "attempts": attempts}


def unpack(package):
    attempts = copy.deepcopy(package["attempts"])
    definitions = definition_unpack(package["definition_groups"]) if package["schema"] >= 4 else package["definitions"]
    for attempt in attempts:
        for assembly in attempt.get("assemblies", []):
            if package["schema"] >= 3:
                column_unpack(assembly)
            raw_ids = base64.b64decode(assembly.pop("execution_uuid_bytes"))
            ids = [str(uuid.UUID(bytes=raw_ids[i:i+16])) for i in range(0, len(raw_ids), 16)]
            originals = []
            for index, execs in assembly.pop("definition_refs"):
                definition = copy.deepcopy(definitions[index])
                iterator = iter(execs)
                for child in definition[3]:
                    if child[0] == "Execution":
                        reference = next(iterator)
                        if reference is not None:
                            child[1]["id"] = ids[reference]
                originals.append(definition)
            assembly["definitions"] = originals
            base = assembly.pop("clock")
            constants = assembly.pop("result_constants")
            results = []
            for exec_index, index, duration, start, end, attrs, details in assembly.pop("execution_rows"):
                attrs.update(constants)
                if exec_index is not None:
                    attrs["executionId"] = ids[exec_index]
                if index is not None:
                    attrs["testId"] = definitions[index][1]["id"]
                    if not attrs.pop("__name_absent__", False):
                        attrs.setdefault("testName", definitions[index][1]["name"])
                else:
                    attrs.pop("__name_absent__", None)
                if attrs.get("relativeResultsDirectory") == {"execution": True}:
                    attrs["relativeResultsDirectory"] = ids[exec_index]
                if duration is not None:
                    attrs["duration"] = duration_text(duration)
                for key, value in (("startTime", start), ("endTime", end)):
                    if value is not None:
                        attrs[key] = stamp(base[0] + value, base[1])
                results.append([attrs, details])
            assembly["results"] = results
            for entry in assembly["entries"]:
                if "executionId" in entry:
                    entry["executionId"] = ids[entry["executionId"]]
                if isinstance(entry.get("testId"), dict):
                    entry["testId"] = definitions[entry["testId"]["definition"]][1]["id"]
    return attempts


def pack_probes(probes):
    probes = copy.deepcopy(probes)
    for probe in probes:
        original = probe.pop("rows")
        spans = [row for row in original if isinstance(row[0], int)]
        sites = sorted({row[2] for row in spans})
        lookup = {site: i for i, site in enumerate(sites)}
        numeric = [[row[0], row[1], lookup[row[2]], row[3], row[4] - probe["epoch"], row[5] - row[4], row[6]] for row in spans]
        probe["scope_sites"] = sites
        probe["scope_columns"] = [numbers([row[i] for row in numeric]) for i in range(7)]
        probe["other_rows"] = [row for row in original if not isinstance(row[0], int)]
        probe["row_order"] = numbers([0 if isinstance(row[0], int) else 1 for row in original])
    return {"schema": 1, "columnar": 1, "processes": probes}


def unpack_probes(package):
    if isinstance(package, list):
        return package
    probes = copy.deepcopy(package["processes"])
    for probe in probes:
        columns = [un_numbers(value) for value in probe.pop("scope_columns")]
        sites = probe.pop("scope_sites")
        spans = []
        for values in zip(*columns):
            row = list(values)
            row[2] = sites[row[2]]
            row[4] += probe["epoch"]
            row[5] += row[4]
            spans.append(row)
        numeric = iter(spans)
        other = iter(probe.pop("other_rows"))
        probe["rows"] = [next(numeric) if code == 0 else next(other) for code in un_numbers(probe.pop("row_order"))]
    return probes
