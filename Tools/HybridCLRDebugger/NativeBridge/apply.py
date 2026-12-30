"""Apply the 2022.3.62f3 debugger bridge to a local development export."""
import argparse
import hashlib
import json
import subprocess
from pathlib import Path

here = Path(__file__).resolve().parent
payload = here.parent / "com.hybridclr.native-debugger/Native~/2022.3.62f3"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("player", type=Path, help="SamplePlayer solution, Android Gradle export or HybridDebug-iOS Xcode export")
platform = parser.add_mutually_exclusive_group()
platform.add_argument("--ios", action="store_true", help="isolated Unity-iPhone debug export")
platform.add_argument("--android", action="store_true", help="target the isolated AndroidDemo development package")
parser.add_argument("--check", action="store_true", help="validate without writing")
args = parser.parse_args()
player = args.player.resolve(strict=True)
if args.ios:
    if player.name != "HybridDebug-iOS":
        raise SystemExit("Use a separate HybridDebug-iOS export")
    project = (player / "Unity-iPhone.xcodeproj/project.pbxproj").read_text("utf8")
    if "UnityFramework" not in project or "--external-lib-il2-cpp" in project:
        raise SystemExit("Expected UnityFramework with HybridCLR source compilation")
    boot = (player / "Data/boot.config").read_text("utf8").splitlines()
    if not {"player-connection-debug=1", "wait-for-managed-debugger=1"}.issubset(boot):
        raise SystemExit("Enable Script Debugging and Wait For Managed Debugger")
    root = (player / "Il2CppOutputProject/IL2CPP").resolve(strict=True)
    backup = player / "NativeBridge.original"
elif args.android:
    expected = here.parents[2] / "UnityProject/Build/AndroidGradle/Development"
    if player != expected.resolve(strict=True):
        raise SystemExit("Expected the local Android development export")
    launcher = (player / "launcher/build.gradle").read_text("utf8")
    if "applicationId 'com.example.sampleproject.development'" not in {line.strip() for line in launcher.splitlines()}:
        raise SystemExit("Not the isolated AndroidDemo package")
    root = (player / "unityLibrary/src/main/Il2CppOutputProject/IL2CPP").resolve(strict=True)
    # Unity preserves patched sources across exports. Keep originals outside both
    # Gradle's output tree and individual build sessions.
    backup = (here.parent / "out/Android-Development/NativeBridge.original").resolve()
else:
    root = (player / "Il2CppOutputProject/IL2CPP").resolve(strict=True)
    if not (player / "SamplePlayer.sln").is_file():
        raise SystemExit("Expected the standalone SamplePlayer export")
    backup = player / "NativeBridge.original"
if player not in root.parents:
    raise SystemExit("Invalid export root")
pending = []


def plan(name, spec=None):
    target = (root / name).resolve()
    saved = (backup / name).resolve()
    if root not in target.parents or backup not in saved.parents:
        raise SystemExit("Invalid export path: " + name)
    current = target.read_bytes() if target.exists() else None
    original = None
    if spec is None:
        patched = (payload / Path(name).name).read_bytes()
    else:
        digest, edits = spec
        original = saved.read_bytes() if saved.exists() else current
        if original is None:
            raise SystemExit("Missing native source: " + name)
        candidates = [original]
        if args.ios:
            # The pinned files may come from a checkout with different line endings.
            lf = original.replace(b"\r\n", b"\n")
            candidates.extend((lf, lf.replace(b"\n", b"\r\n")))
        if not any(hashlib.sha256(data).hexdigest() == digest for data in candidates):
            raise SystemExit("Unknown source version or backup: " + name)
        lines = original.decode("utf8").replace("\r\n", "\n").splitlines(True)
        for start, end, replacement in reversed(edits):
            lines[start:end] = [replacement]
        patched = "".join(lines).encode("utf8")
        if b"\r\n" in original:
            patched = patched.replace(b"\n", b"\r\n")
    if current == patched:
        return
    if current != original:
        raise SystemExit("Local edits detected: " + name)
    pending.append((target, saved, original, patched))


for relative, changes in json.loads((payload / "edits.json").read_text("utf8")).items():
    if args.ios and relative.endswith("/AppDomain.cpp"):
        edits = changes[1]
        edits[0][2] += '#include "IosSymbols.inl"\n'
        edits.insert(1, [188, 188, """
        std::vector<char> hybridSymbols;
        if (!rawSymbolStore && hybridIosSymbols(
                il2cpp::vm::Array::GetFirstElementAddress(rawAssembly),
                il2cpp::vm::Array::GetByteLength(rawAssembly), hybridSymbols))
        {
            rawSymbolStoreBytes = hybridSymbols.data();
            rawSymbolStoreLength = hybridSymbols.size();
        }
"""])
        plan("libil2cpp/icalls/mscorlib/System/IosSymbols.inl")
    plan(relative, changes)
plan("libil2cpp/vm-utils/HybridSymbols.inl")
symbols = []
if args.ios:
    unityProject = here.parents[2] / "UnityProject"
    raw = unityProject / "HybridCLRData/HotUpdateDlls/SampleOutput/iOS"
    report = subprocess.check_output(["dotnet", "run", "--file", str(here.parent / "Symbols.cs"),
                                      "--", str(raw), str(unityProject)], text=True)
    folder = player / "Data/Raw/HybridDebug"
    if folder.resolve() != folder:
        raise SystemExit("Unexpected symbol directory symlink")
    for item in json.loads(report):
        name = item["name"]
        staged = unityProject / "Assets/SampleData/DLL" / (name + ".dll.bytes")
        if hashlib.sha256(staged.read_bytes()).hexdigest() != item["dllSha256"]:
            raise SystemExit("Staged iOS DLL mismatch: " + name)
        data = (raw / (name + ".pdb")).read_bytes()
        if hashlib.sha256(data).hexdigest() != item["pdbSha256"]:
            raise SystemExit("PDB changed: " + name)
        path = folder / (item["dllSha256"] + ".pdb")
        if path.is_symlink() or (path.exists() and path.read_bytes() != data):
            raise SystemExit("Unexpected symbol file: " + str(path))
        symbols.append((path, data))
        print(name, item["mvid"], path.name)
    if folder.exists() and set(folder.iterdir()) - {path for path, _ in symbols}:
        raise SystemExit("Stale symbols: use a clean debug export")
print("Pending files:", len(pending) + sum(not path.exists() for path, _ in symbols))
if not args.check:
    for target, saved, original, patched in pending:
        if original is not None and not saved.exists():
            saved.parent.mkdir(parents=True, exist_ok=True)
            with saved.open("xb") as stream:
                stream.write(original)
    for target, saved, original, patched in pending:
        if (target.read_bytes() if target.exists() else None) != original:
            raise SystemExit("File changed during patch: " + str(target))
        target.write_bytes(patched)

    for path, data in symbols:
        if not path.exists():
            path.parent.mkdir(parents=True, exist_ok=True)
            with path.open("xb") as stream:
                stream.write(data)
