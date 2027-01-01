"""Test published Mac binaries with isolated settings and a headless UI."""
import argparse
import json
import os
from pathlib import Path
import subprocess
from build_release import digest, inventory


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--dotnet", type=Path, required=True)
    p.add_argument("--live", action="store_true")
    args = p.parse_args()
    out = args.out.resolve()
    assert out.is_relative_to(Path("/Volumes/External/ChatGPT").resolve()) and out.is_dir()
    sdk = args.dotnet.resolve()
    receipt = json.loads((out / "build-receipt.json").read_text())
    rid, version = receipt["rid"], receipt["version"]
    assert receipt["passed"] and rid in ("osx-arm64", "osx-x64")
    app = out / "HamsterWeazle.app"
    binaries = app / "Contents/MacOS"
    tests = Path(__file__).resolve().parents[1] / "tests/MacReleaseSmoke"
    profile = out / "test-profile"
    for path in ("config", "data", "Library/Application Support"):
        (profile / path).mkdir(parents=True, exist_ok=True)
    env = {**os.environ, "DOTNET_ROOT": str(sdk.parent), "DOTNET_ROOT_" + rid[4:].upper(): str(sdk.parent),
           "DOTNET_CLI_HOME": str(out/"dotnet-home"), "NUGET_PACKAGES": str(out/"nuget"),
           "TEMP": str(out/"tmp"), "TMP": str(out/"tmp"), "TMPDIR": str(out/"tmp") + "/",
           "HOME": str(profile), "CFFIXED_USER_HOME": str(profile), "XDG_CONFIG_HOME": str(profile/"config"),
           "XDG_DATA_HOME": str(profile/"data"), "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_NOLOGO": "1"}
    for key in ("HAMSTERWEAZLE_GW_STABLE", "HAMSTERWEAZLE_GW_PREVIEW"):
        env.pop(key, None)

    def run(argv, log):
        with (out/log).open("w") as f:
            proc = subprocess.run(list(map(str, argv)), env=env, cwd=out, stdout=f, stderr=subprocess.STDOUT)
        assert proc.returncode == 0, (out/log).read_text()[-2500:]
        return (out/log).read_text()

    if args.live:
        final = json.loads((out/"release-qualification.json").read_text())
        artifact = final["artifact"]
        archive = Path(artifact["path"])
        assert final["passed"] and final["notarized"] and digest(archive) == artifact["sha256"]
        url = "https://s3.amazonaws.com/updates.meanhamster.com/hamsterweazle/" + version + "/" + archive.name
        print(run([out/"ui-bin/NativeChecks", version, "--live", binaries/"HamsterWeazle.dll",
                   url, out/"hosted.zip", artifact["sha256"], artifact["bytes"]], "live-updater.json"))
        return

    assert inventory(app) == receipt["bundleFiles"]
    for project, directory, exe in (("Core/CoreChecks.csproj", "core-bin", "CoreChecks"),
                                    ("NativeChecks.csproj", "ui-bin", "NativeChecks")):
        run([sdk, "publish", tests/project, "-c", "Release", "-r", rid, "--self-contained", "false",
             "--artifacts-path", out/"test-artifacts", "-p:UseSharedCompilation=false",
             "-p:AppDir=" + str(binaries), "-o", out/directory], directory+"-build.log")
        assert digest(out/directory/"HamsterWeazle.Core.dll") == digest(binaries/"HamsterWeazle.Core.dll")
        if exe == "CoreChecks":
            result = run([out/directory/exe], "core-checks.log")
            assert "PASS:" in result
            print(result)
        else:
            result = run([out/directory/exe, version, "--native", binaries/"HamsterWeazle.dll",
                          profile, out/"ui-checks.json"], "ui-checks.log")
            check = json.loads((out/"ui-checks.json").read_text())
            assert check["passed"] and check["rid"] == rid and check["version"] == version
            assert check["appAssemblySha256"] == digest(binaries/"HamsterWeazle.dll")
            assert inventory(app) == receipt["bundleFiles"]
            check["coreChecks"] = (out/"core-checks.log").read_text().splitlines()[0]
            (out/"native-checks.json").write_text(json.dumps(check, indent=2) + "\n")
            print(result)


if __name__ == "__main__":
    main()
