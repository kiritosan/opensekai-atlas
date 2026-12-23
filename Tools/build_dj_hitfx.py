"""Build the optional MIX effects extension from a Live 2.3 pack and HitFX-Params.zip."""
import argparse
import hashlib
import io
import json
import struct
import zipfile

# Order is part of the binary format read by DjParticleRecipe.
LAYERS = (8, 12, 16, 20, 50, 83, 108, 133, 2, 3, 30, 32, 34, 41, 79)
TEXTURES = ("starflare_001", "flare_01", "shockwave_001", "glow_001",
            "slash_01", "aura_001_ca040", "slash_dis_01", "star_flare_001")


def compile_layers(systems):
    stream = io.BytesIO()

    def floats(*values):
        stream.write(struct.pack("<" + "f" * len(values), *values))

    def curve(data):
        keys = data["maxCurve"]["m_Curve"]
        stream.write(bytes([len(keys)]))
        floats(data["scalar"])
        for key in keys:
            floats(*(key[k] for k in ("time", "value", "inSlope", "outSlope", "inWeight", "outWeight")))
            stream.write(bytes([key["weightedMode"]]))

    def bounds(value):
        return value["minScalar"] if value["minMaxState"] == 3 else value["scalar"], value["scalar"]

    for i in LAYERS:
        tree = systems[i]["typetree"]
        initial = tree["InitialModule"]
        emission = tree["EmissionModule"]
        burst = next(iter(emission["m_Bursts"]), None)
        shape = tree["ShapeModule"]
        clamp = tree["ClampVelocityModule"]
        floats(initial["startLifetime"]["scalar"] / tree["simulationSpeed"],
               *(bounds(initial["startSize"])), *(bounds(initial["startSizeY"])),
               *(bounds(initial["startSpeed"])), *(bounds(initial["startRotation"])),
               shape["radius"]["value"] if shape["enabled"] else 0,
               clamp["dampen"] if clamp["enabled"] else 0,
               burst["time"] if burst else 0,
               burst["countCurve"]["scalar"] if burst else 1,
               emission["rateOverTime"]["scalar"], tree["lengthInSec"])
        size = tree["SizeModule"]
        curve(size["curve"])
        curve(size["y"] if size["separateAxes"] else size["curve"])
        gradient = tree["ColorModule"]["gradient"]["maxGradient"]
        for channel, name in (("c", "Color"), ("a", "Alpha")):
            count = gradient["m_Num" + name + "Keys"]
            stream.write(bytes([count]))
            for j in range(count):
                value = gradient["key" + str(j)]
                floats(gradient[channel + "time" + str(j)] / 65535,
                       *(value[k] for k in ("rgb" if channel == "c" else "a")))
    return stream.getvalue()


def main():
    args = argparse.ArgumentParser(description=__doc__)
    for name in ("base", "effects", "output"):
        args.add_argument(name)
    opts = args.parse_args()
    with zipfile.ZipFile(opts.base) as base, zipfile.ZipFile(opts.effects) as fx:
        recipe = compile_layers(json.loads(fx.read("particles/particlesystems.json")))
        print(len(recipe), hashlib.sha256(recipe).hexdigest())
        with zipfile.ZipFile(opts.output, "x", zipfile.ZIP_DEFLATED) as out:
            for name in base.namelist():
                data = base.read(name)
                if name == "pack.json":
                    data = json.dumps(dict(json.loads(data), version="2.4"), indent=2).encode()
                out.writestr(name, data)
            out.writestr("dj-rig/fx/layers.bin", recipe)
            for i, name in enumerate(TEXTURES):
                out.writestr(f"dj-rig/fx/{i}.png", fx.read(f"particles/textures/TX_{name}.png"))


if __name__ == "__main__":
    main()
