# Bounded checks that the seed recipe refuses what it must. They call seed.py's functions on small folders under a
# temporary directory and start no compiler, so they prove the refusals and not a build.
#
#   tools/seed-compiler/seed.py selftest

import json
import tempfile
from pathlib import Path

import seed

CASES = []


def case(name):
    def register(function):
        CASES.append((name, function))
        return function
    return register


def package(folder):
    files = {name: name for name in seed.REQUIRED}
    files["mist.deps.json"] = json.dumps({"targets": {"net10.0": {"Dep/1.0": {"runtime": {"lib/net10.0/Dep.dll": {}}}}}})
    files["Dep.dll"] = "dependency"
    files["Standard/List.mist"] = "namespace Standard;"
    root = folder / "package"
    for name, text in files.items():
        (root / name).parent.mkdir(parents=True, exist_ok=True)
        (root / name).write_text(text)
    relist(root)
    return root


def relist(root):
    seed.write_json(root / seed.MANIFEST, {"schema": seed.SCHEMA, "files": seed.hashes(root, skip={seed.MANIFEST})})


def refuses(text, function, *arguments):
    try:
        function(*arguments)
    except seed.Refusal as refusal:
        assert text in str(refusal), f"refused for another reason: {refusal}"
        return
    raise AssertionError(f"accepted; expected a refusal naming {text!r}")


@case("an intact package is accepted under its own identity")
def _(folder):
    root = package(folder)
    identity, _ = seed.check(root)
    seed.check(root, identity)


@case("a missing package is refused")
def _(folder):
    refuses("no seed package", seed.check, folder / "absent")


@case("changed, missing and unlisted files are refused by name")
def _(folder):
    root = package(folder)
    (root / "mist.dll").write_text("another compiler")
    (root / "Standard/List.mist").unlink()
    (root / "Extra.dll").write_text("extra")
    for problem in ("changed mist.dll", "missing Standard/List.mist", "unlisted Extra.dll"):
        refuses(problem, seed.check, root)


@case("a symbolic link is refused by name, whatever it points to and whether or not it is listed")
def _(folder):
    (folder / "elsewhere").mkdir()
    for name, target in (("linked", folder / "elsewhere"), ("dangling", folder / "absent"), ("inner.dll", Path("mist.dll"))):
        root = package(folder / name)
        (root / name).symlink_to(target)
        refuses(f"symbolic link {name}", seed.check, root)
    root = package(folder / "dependency")
    (root / "Dep.dll").rename(folder / "elsewhere/Dep.dll")
    (root / "Dep.dll").symlink_to(folder / "elsewhere/Dep.dll")
    refuses("symbolic link Dep.dll", seed.check, root)
    relist(root)
    refuses("symbolic link Dep.dll", seed.check, root)


@case("a package whose files and manifest were both rewritten is refused by its identity")
def _(folder):
    root = package(folder)
    identity, _ = seed.check(root)
    (root / "mist.dll").write_text("another compiler")
    relist(root)
    seed.check(root)
    refuses("expected " + identity, seed.check, root, identity)


@case("a manifest that omits a required input or a declared dependency is refused")
def _(folder):
    root = package(folder)
    (root / "mist.runtimeconfig.json").unlink()
    relist(root)
    refuses("manifest omits mist.runtimeconfig.json", seed.check, root)
    (root / "mist.runtimeconfig.json").write_text("{}")
    (root / "Dep.dll").unlink()
    relist(root)
    refuses("missing dependency Dep.dll", seed.check, root)


@case("an unreadable manifest is refused")
def _(folder):
    root = package(folder)
    (root / seed.MANIFEST).write_text("{")
    refuses("not a seed manifest", seed.check, root)


@case("output that is not new is refused and kept")
def _(folder):
    owned = folder / "owned"
    owned.mkdir()
    (owned / "work.txt").write_text("keep")
    refuses("not a new or empty folder", seed.new_folder, owned)
    refuses("not a new or empty folder", seed.new_folder, owned / "work.txt")
    assert (owned / "work.txt").read_text() == "keep"


@case("output inside a checkout, under ambient build files or at an unusable path is refused and not created")
def _(folder):
    (folder / "checkout").mkdir()
    (folder / "checkout/.git").write_text("gitdir: elsewhere")
    refuses("inside the Git checkout", seed.new_folder, folder / "checkout/scratch")
    assert not (folder / "checkout/scratch").exists()
    refuses("MSBuild properties", seed.new_folder, folder / "with space")
    (folder / "Directory.Build.props").write_text("<Project />")
    refuses("would change the build", seed.new_folder, folder / "below" / "output")
    assert not (folder / "below").exists()


@case("a .NET root without the named SDK and an unknown revision are refused")
def _(folder):
    (folder / "dotnet").write_text("")
    refuses("missing from the .NET root", seed.Sdk, folder, "10.0.999")
    refuses("rev-parse", seed.pins, "no-such-revision")


@case("an input from outside the declared roots fails")
def _(folder):
    roots = seed.Roots(source=folder / "source", packages=folder / "source/packages")
    assert roots.name(folder / "source/packages/a.dll") == "packages/a.dll"
    try:
        roots.name(folder / "sources/a.dll")
    except seed.Failure:
        return
    raise AssertionError("accepted an undeclared input")


@case("the host trace names each launched application")
def _(folder):
    trace = "x\nLaunch host: /n/dotnet, app: /s/mist.dll, argc: 2, args: run,a,\nApp path: [/n/dotnet.dll]\n"
    assert seed.applications(trace) == ["/s/mist.dll"]


@case("a comparison names every differing entry")
def _(folder):
    found = seed.differences({"a": 1, "b": {"c": 1, "d": 1}}, {"a": 1, "b": {"c": 2}, "e": 1})
    assert found == ["differs: b > c", "only in the first: b > d", "only in the second: e"], found


def run():
    failed = 0
    for name, function in CASES:
        with tempfile.TemporaryDirectory() as folder:
            try:
                function(Path(folder).resolve())
                print(f"pass  {name}")
            except AssertionError as error:
                failed += 1
                print(f"FAIL  {name}: {error}")
    print(f"{len(CASES) - failed} of {len(CASES)} passed")
    return 1 if failed else 0
