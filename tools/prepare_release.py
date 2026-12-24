"""Prepare Plappy's release assets and Dalamud repository entry on GitHub Actions."""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from urllib.parse import quote
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def cleanup(branch):
    # Only tags from this workflow, never legacy v* tags or unrelated releases.
    suffix = "" if branch == "main" else "-" + branch
    pattern = re.compile(r"\d+\.\d+\.\d+\.\d+" + re.escape(suffix))
    releases = [r["tagName"] for r in json.load(sys.stdin)
                if r["isPrerelease"] == bool(suffix) and pattern.fullmatch(r["tagName"])]
    for tag in releases[5:]:
        subprocess.run(["gh", "release", "delete", tag, "--yes", "--cleanup-tag"], check=True)


def prepare(branch, is_tag):
    version = ET.parse("Plappy/Plappy.csproj").findtext("PropertyGroup/Version")
    preview = not is_tag and branch != "main"
    if is_tag:
        tag = branch
        if tag != "v" + version and not (version.endswith(".0") and tag == "v" + version[:-2]):
            raise ValueError(f"Tag {tag} does not match Plappy {version}")
    else:
        tag = f"{version}-{branch}" if preview else version
        # Refuse to republish another commit's version.
        if subprocess.run(["git", "show-ref", "--verify", "--quiet", f"refs/tags/{tag}"]).returncode == 0:
            existing = subprocess.check_output(["git", "rev-list", "-1", f"refs/tags/{tag}"], text=True)
            if existing.strip() != os.environ["GITHUB_SHA"]:
                raise ValueError(f"Tag {tag} already exists. Bump the plugin version first.")

    packages = list(Path("Plappy/bin").glob("**/Release/Plappy/latest.zip"))
    if len(packages) != 1:
        raise ValueError(f"Expected one Plappy package, found {packages}")
    package = packages[0]
    with ZipFile(package) as archive:
        plugin = json.loads(archive.read("Plappy.json"))
        if plugin["InternalName"] != "Plappy" or plugin["AssemblyVersion"] != version:
            raise ValueError("Unexpected plugin or package version")
        for dll in ("Plappy.dll", "LinkUi.dll", "Penumbra.Api.dll"):
            archive.getinfo(dll)

    assets = Path("release-assets")
    assets.mkdir(exist_ok=True)
    for name in ("Plappy.zip", "latest.zip"):
        shutil.copyfile(package, assets / name)

    if not is_tag:
        update_manifest(plugin, tag, preview)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"tag={tag}", file=output)
        print(f"prerelease={str(preview).lower()}", file=output)


def update_manifest(plugin, tag, preview):
    path = Path("plogonmaster.json")
    entries = json.loads(path.read_text(encoding="utf-8-sig")) if path.exists() else []
    if isinstance(entries, dict):
        entries = [entries]
    entry = next((item for item in entries if item["InternalName"] == "Plappy"), None)
    if entry is None:
        entry = {}
        entries.append(entry)
    repo = f'https://github.com/{os.environ["GITHUB_REPOSITORY"]}'
    url = f"{repo}/releases/download/{quote(tag, safe='')}/Plappy.zip"
    if preview:
        if not entry:
            entry.update(plugin, RepoUrl=repo, IsTestingExclusive=True)
        entry.update(TestingAssemblyVersion=plugin["AssemblyVersion"],
                     TestingDalamudApiLevel=plugin["DalamudApiLevel"], DownloadLinkTesting=url)
    else:
        entry.pop("IsTestingExclusive", None)
        entry.update(plugin, RepoUrl=repo, DownloadLinkInstall=url, DownloadLinkUpdate=url)
    path.write_text(json.dumps(entries, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    ref = os.environ["GITHUB_REF_NAME"]
    if sys.argv[1:] == ["--cleanup"]:
        cleanup(ref)
    else:
        prepare(ref, os.environ["GITHUB_REF_TYPE"] == "tag")
