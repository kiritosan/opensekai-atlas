"""Generate the original Tide built-in textures and the Solar DJ sample pack with stdlib."""
import io
import json
import math
from pathlib import Path
import random
import struct
import wave
import zipfile
import zlib

ROOT = Path(__file__).resolve().parents[2]
ART = ROOT / 'Assets/Game/Resources/Dj'
SAMPLE = ROOT / 'Tools/fixtures/Atlas-DJ-Solar.zip'
SIZES = dict(background=(768, 384), lane=(384, 512), tap=(256, 32),
             scratch=(256, 32), impact=(192, 192), record=(384, 384))


def pixel(kind, x, y, solar):
    accent, secondary = ((255, 150, 46), (187, 111, 255)) if solar else ((44, 245, 213), (255, 96, 167))
    base = (29, 11, 52) if solar else (9, 20, 49)
    r = math.hypot(x, y)
    a = math.atan2(y, x)
    opacity = 1
    white = 0
    if kind == 'record':
        grove = .07 * math.cos(r * 314)
        glint = abs(math.cos(a * 2 + .3)) ** 18
        value = .06 + grove + .25 * glint + .23 * r ** 6
        if .54 < r < .56 or .91 < r < .93:
            value = .72
        if .61 < r < .67 and (a * 6 / math.pi) % 1 < .64:
            value = .85
        if solar:
            value += .21 * (1 + math.sin(6 * a + r * 17))
    elif kind == 'background':
        h = y + .12
        bands = math.cos(21 * h + 4 * math.cos(x * 5)) ** 32
        value = .055 + .19 * bands + .23 * (1 - abs(y)) * abs(x)
        if solar:
            value += .45 * max(0, 1 - abs(h) * 2) + .17 * math.cos(x * 24 + y * 3) ** 16
        else:
            value += .17 * max(0, math.cos(10 * x + 2 * y)) ** 4
    elif kind == 'lane':
        value = .06 + .09 * y + .13 * abs(x) ** 5
        if abs((x * 2) % 1 - .5) > .493:
            value += .32
        if (y * 8) % 1 > .974:
            value += .08
    elif kind == 'impact':
        value = .9
        white = .55
        opacity = max(0, 1 - r) ** 2 + .62 * math.exp(-((r - .64) * 29) ** 2)
        opacity += abs(math.cos(10 * a + r * 3)) ** 20 * max(0, 1 - r)
    else:
        if kind == 'scratch':
            accent = secondary
        d = 1 - max(abs(y), abs(x) + .08 * abs(y))
        opacity = max(0, min(1, d * 16))
        value = .9 - .24 * y
        if d < .16 or abs(y + .36) < .09:
            white = .7
        if kind == 'scratch' and abs((abs(x) + abs(y) * .09) % .24 - .12) < .034:
            white = .92
        if kind == 'tap' and abs(x) > .83:
            white = .45
    rgb = (round(min(255, max(0, (c + t * value) * (1 - white) + 255 * white))) for c, t in zip(base, accent))
    return bytes((*rgb, round(255 * min(1, opacity))))


def png(name, solar):
    w, h = SIZES[name]
    def chunk(tag, data):
        return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data))
    rows = bytearray()
    for j in range(h):
        rows.append(0)
        for i in range(w):
            rows.extend(pixel(name, 2 * (i + .5) / w - 1, 2 * (j + .5) / h - 1, solar))
    return (bytes.fromhex('89504e470d0a1a0a') + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) +
            chunk(b'IDAT', zlib.compress(rows, 9)) + chunk(b'IEND', b''))


def clip(direction):
    out = io.BytesIO()
    rng = random.Random(41 + direction)
    with wave.open(out, 'wb') as wav:
        wav.setparams((1, 2, 48000, 0, 'NONE', ''))
        count = 8400 if direction else 3600
        phase = 0
        pcm = bytearray()
        for i in range(count):
            t = i / (count - 1)
            if direction:
                freq = 240 + 1200 * (t if direction > 0 else 1 - t) ** 2
                phase += math.tau * freq / 48000
                amp = (math.sin(phase + .64 * math.sin(phase * 3)) + .21 * rng.uniform(-1, 1)) * math.sin(math.pi * t)
            else:
                phase += math.tau * (330 + 1660 * math.exp(-22 * t)) / 48000
                amp = math.sin(phase) * math.exp(-6 * t)
            pcm.extend(struct.pack('<h', int(23200 * amp * min(1, i / 36, (count - i - 1) / 40))))
        wav.writeframes(pcm)
    return out.getvalue()


def build():
    ART.mkdir(exist_ok=True)
    sounds = {'djTap': 0, 'djForward': 1, 'djReverse': -1}
    groups = [dict(id='solar', category='dj', displayName='Solar', slots={'dj.' + k: dict(file=k + '.png') for k in SIZES}),
              dict(id='pulse', category='audio', displayName='Pulse', slots={'audio.' + k: dict(file=k + '.wav') for k in sounds})]
    extensions = {'opensekai.metadata': dict(displayName='Atlas DJ · Solar', icon='record.png'),
                  'opensekai.preset': dict(name='Solar', categories=dict(dj=dict(groups=['solar']), audio=dict(groups=['pulse'])))}
    manifest = dict(schemaVersion=1, packId='atlas.dj.solar', version='1.0', groups=groups, extensions=extensions)
    with zipfile.ZipFile(SAMPLE, 'w') as archive:
        def add(name, data):
            archive.writestr(zipfile.ZipInfo(name), data, compress_type=zipfile.ZIP_DEFLATED)
        add('pack.json', json.dumps(manifest, indent=2).encode())
        for name in SIZES:
            (ART / (name + '.png')).write_bytes(png(name, False))
            add(name + '.png', png(name, True))
        for name, direction in sounds.items():
            add(name + '.wav', clip(direction))


if __name__ == '__main__':
    build()
