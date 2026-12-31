"""Extract or replace one member of the UT v6 .NET single-file bundle."""
import argparse
import hashlib
from pathlib import Path
import struct
import zlib

SIGNATURE = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")


def varint(b, pos):
    n = 0
    for shift in range(0, 35, 7):
        c = b[pos]
        n |= (c & 127) << shift
        pos += 1
        if c < 128:
            return n, pos
    raise ValueError("bad bundle string length")


def manifest(b):
    tag = b.index(SIGNATURE)
    start, = struct.unpack_from("<Q", b, tag - 8)
    version, minor, count = struct.unpack_from("<III", b, start)
    if (version, minor) != (6, 0):
        raise ValueError("not a v6 bundle")
    n, pos = varint(b, start + 12)
    pos += n + 40
    members = {}
    for _ in range(count):
        entry = pos
        off, size, compressed, kind = struct.unpack_from("<qqqB", b, pos)
        n, pos = varint(b, pos + 25)
        name = b[pos:pos+n].decode()
        pos += n
        if name in members or min(off, size, compressed) < 0 or off + (compressed or size) > start:
            raise ValueError("invalid member: " + name)
        members[name] = (entry, off, size, compressed, kind)
    if pos != len(b):
        raise ValueError("unexpected bundle trailer")
    return tag, start, members


def unpack(b, member):
    _, off, size, csize, _ = member
    blob = b[off:off+(csize or size)]
    raw = zlib.decompress(blob, -15) if csize else blob
    if len(raw) != size:
        raise ValueError("invalid member size")
    return raw


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("exe", type=Path)
    ap.add_argument("output", type=Path)
    ap.add_argument("--replace", type=Path, help="replace assembly with the same filename")
    args = ap.parse_args()
    data = args.exe.read_bytes()
    tag, start, members = manifest(data)
    if args.replace is None:
        for name, member in members.items():
            dest = (args.output / name).resolve()
            if not dest.is_relative_to(args.output.resolve()):
                raise ValueError("invalid bundle path")
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(unpack(data, member))
        print(f"extracted {len(members)} members to {args.output}")
        return
    name = args.replace.name
    entry, _, _, _, kind = members[name]
    if kind != 1 or args.exe.resolve() == args.output.resolve():
        raise ValueError("only replace an assembly in a separate candidate")
    raw = args.replace.read_bytes()
    compressed = zlib.compressobj(6, wbits=-15)
    blob = compressed.compress(raw) + compressed.flush()
    out = bytearray(data[:start] + blob + data[start:])
    struct.pack_into("<Q", out, tag-8, start+len(blob))
    struct.pack_into("<qqq", out, entry+len(blob), start, len(raw), len(blob))
    _, _, after = manifest(out)
    if set(after) != set(members) or unpack(out, after[name]) != raw:
        raise ValueError("replacement failed verification")
    for other in members.keys() - {name}:
        if members[other][1:] != after[other][1:]:
            raise ValueError("unrelated member changed: " + other)
    if args.output.exists():
        args.output.unlink()
    with args.output.open("xb") as f:
        f.write(out)
    print(name, hashlib.sha256(raw).hexdigest(), "exe", hashlib.sha256(out).hexdigest())


if __name__ == "__main__":
    main()
