#!/usr/bin/env python3
"""Lines of code by construct group, for the lowered path and for the existing body emitter.

Every .cs file is cut into members (a declaration at one indent level to the next one). A member is given to the first
group whose keywords occur in its name, or else in its file name. Blank lines and comment lines are not counted. This is
an attribution by name, so it is an estimate: a member named for a pattern that also spells a call counts as pattern code.

usage: linecount.py            (run from the repository root)
"""
import collections
import glob
import os
import re

GROUPS = [
    ("patterns and switch expressions", r"Pattern|Switch|Arm|Scrutinee|Guard|Match|Subject|Tested|Conjoin|Membered|Compared|Narrow|Observ|Conjunct|Disjunct|Bind"),
    ("releases and lifetimes", r"Release|Drop|Lease|Lifetime|Owner|Owned|Owed|Ended|Loan|Lend|Lent|Borrow"),
    ("async and suspension", r"Async|Await|Suspen|Task|Resum"),
    ("generics machinery", r"Witness|Hidden|Closing|Slot|Monomorph|Stamp|Carrier|Pack|Unknown|Capture|Spread"),
    ("optionals, unions, refinements", r"Optional|Union|Refine|Coalesc|Void|Result|Present|Absent"),
    ("calls, arguments, construction", r"Invocation|Call|Argument|New\b|Construct|Initializer|Receiver|Passed|Callee|Getter|Lambda|Delegate"),
    ("operators and conversions", r"Binary|Unary|Operator|ShortCircuit|Conditional|Arithmetic|Convers|Convert|Cast|Bitwise|Flag|Text|Interpol|Literal|Constant|Enum"),
    ("places, assignment, storage", r"Assign|Compound|Increment|MemberAccess|Field|Propert|Place|Location|Storage|Stored|Static|Exchange|Swap|Holder|Read|Ref|Element|Index|Tuple"),
    ("statements and control flow", r"Statement|If\b|While|For|Return|Block|Break|Declar|Loop|Branch|Sequenc|Scope|Splice|Leaving|Complete|Leaves|Local"),
]

MEMBER = re.compile(r"^    (?:(?:public|private|internal|protected|static|readonly|override|sealed|partial|async|unsafe|new)\s+)+[^=;(]*?\b([A-Z][A-Za-z0-9_]*)\s*(?:<[^>]*>)?\(")


def counted(line):
    stripped = line.strip()
    return bool(stripped) and not stripped.startswith("//")


def group_of(member, file):
    for name, keywords in GROUPS:
        if re.search(keywords, member):
            return name
    for name, keywords in GROUPS:
        if re.search(keywords, file):
            return name
    return "shared plumbing and other"


def measure(paths):
    totals = collections.Counter()
    for path in paths:
        file = os.path.basename(path).replace("BodyEmitter.", "").replace("BodyLowering.", "").replace("LoweredBodyPrinter.", "")
        member = ""
        for line in open(path, encoding="utf-8"):
            found = MEMBER.match(line)
            if found:
                member = found.group(1)
            if counted(line):
                totals[group_of(member, file)] += 1
    return totals


def main():
    sets = [
        ("lowering", glob.glob("Source/Mist/Lowering/*.cs")),
        ("printer", glob.glob("Source/Mist/Backends/CSharpTranspiler/LoweredBodies/*.cs")),
        ("BodyEmitter*", glob.glob("Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter*.cs")),
        ("rest of Emitter/", [p for p in glob.glob("Source/Mist/Backends/CSharpTranspiler/Emitter/*.cs") if "BodyEmitter" not in os.path.basename(p)]),
        ("backend Lowering/", glob.glob("Source/Mist/Backends/CSharpTranspiler/Lowering/*.cs")),
    ]
    measured = [(name, measure(paths)) for name, paths in sets]
    names = [name for name, _ in GROUPS] + ["shared plumbing and other"]
    print(f"{'group':34}" + "".join(f"{name:>18}" for name, _ in measured))
    for group in names:
        print(f"{group:34}" + "".join(f"{totals[group]:>18}" for _, totals in measured))
    print(f"{'total':34}" + "".join(f"{sum(totals.values()):>18}" for _, totals in measured))


if __name__ == "__main__":
    main()
