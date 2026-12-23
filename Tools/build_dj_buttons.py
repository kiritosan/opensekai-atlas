"""Extend a local Live 2.4 pack with the three button layers from OneMoreMix.zip."""
import argparse
import json
import zipfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("base", "source", "output"):
        parser.add_argument(name)
    args = parser.parse_args()
    with zipfile.ZipFile(args.base) as base, zipfile.ZipFile(args.source) as source:
        manifest = json.loads(base.read("pack.json"))
        if manifest["version"] != "2.4" or "dj-rig/fx/layers.bin" not in base.namelist():
            parser.error("Expected a Live 2.4 base pack")
        buttons = [source.read("gameplay/Buttons/sprites/Button_" + name + ".png")
                   for name in ("Base", "SelectingFrame", "Selecting_Fill")]
        manifest["version"] = "2.7"
        with zipfile.ZipFile(args.output, "x", zipfile.ZIP_DEFLATED) as output:
            for name in base.namelist():
                output.writestr(name, json.dumps(manifest, indent=2) if name == "pack.json" else base.read(name))
            for i, data in enumerate(buttons):
                output.writestr(f"dj-rig/buttons/{i}.png", data)


if __name__ == "__main__":
    main()
